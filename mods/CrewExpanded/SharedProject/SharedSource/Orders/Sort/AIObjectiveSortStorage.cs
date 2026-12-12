using Barotrauma;
using Barotrauma.Items.Components;
using CrewExpanded.Core;
using CrewExpanded.Orders.Loot;

namespace CrewExpanded.Orders.Sort;

/// <summary>
/// The Sort Storage order (docs/SORT_STORAGE.md 3.4): move items into the containers they belong in, one at a time,
/// until every item is in the best container that has room for it.
/// </summary>
/// <remarks>
/// <list type="number">
/// <item>Look for the next move every second while working (<see cref="MisplacedItems.FindNext"/>): the bot's own
/// pockets first (T8), then the stored item with the biggest rank gain, nearest first.</item>
/// <item>Claim the item and a slot of its destination, carry it there (<see cref="AIObjectiveDeliver"/>). If the
/// destination fills up on the way, another strictly better one is picked, else the item goes back where it came
/// from; it is never handed to vanilla's put-away, which might drop it.</item>
/// <item>With nothing misplaced, say so once and idle (priority 0), checking again every 30 s.</item>
/// </list>
/// Also every job's idle entry when the idle mode is on (off by default; <see cref="SortOrder.Idle"/>, docs/SETTINGS.md):
/// then it stays silent, leaves the bot's own pockets alone, and only works while the idle mode allows it, though a move
/// under way is always finished. When the order is dismissed (or vanilla drops the idle entry), <see cref="OrderWatcher"/>
/// calls <see cref="OnDismissed"/> and has what the bot carries put away by <see cref="AIObjectivePutAway"/>.
/// </remarks>
public sealed class AIObjectiveSortStorage : AIObjective, IWatchedOrder
{
    public override Identifier Identifier { get; set; } = SortOrder.ObjectiveIdentifier;
    protected override bool RequireOneHandAvailable => true;

    /// <summary>Like vanilla's looping orders it never completes on its own; it stays until dismissed.</summary>
    public override bool CanBeCompleted => !Abandon;

    private const double ScanIntervalSeconds = 1.0;
    /// <summary>How often a sorted storage is checked again (new purchases, other orders' work).</summary>
    private static double SortedScanIntervalSeconds => ModSettings.Sort.RescanInterval.Value;
    /// <summary>How long an item that couldn't be moved is left alone.</summary>
    private static double IgnoreSeconds => ModSettings.Sort.RetryDelay.Value;
    private static float SpeechIntervalSeconds => ModSettings.Sort.SpeechInterval.Value;

    private const string SortedText = "bloat_crewexpanded_sort_done";

    private readonly Dictionary<Item, double> ignoredUntil = new();
    /// <summary>
    /// Items this objective took out of storage and hasn't delivered yet. Idle sorting leaves the bot's pockets alone,
    /// except for these: a move interrupted by vanilla (an order, a fire) resets the objective, and the item stays in the
    /// bot's pockets until it is delivered.
    /// </summary>
    private readonly HashSet<Item> taken = new();
    /// <summary>Found by the last scan, started on the next <see cref="Act"/>.</summary>
    private SortMove? planned;
    /// <summary>Under way.</summary>
    private SortMove? move;
    private AIObjectiveDeliver? deliver;
    private double nextScanTime;
    /// <summary>"Storage is sorted" was said (or would have been, see <see cref="Scan"/>) and nothing moved since.</summary>
    private bool saidSorted;
    private readonly AIObjectiveCleanupAll? host;

    /// <summary>The last look found everything in place, and nothing is under way.</summary>
    public bool IsDone => saidSorted && deliver == null && planned == null;

    /// <param name="host">The <i>All</i> order this is a part of, if it isn't an order or idle entry of its own.</param>
    /// <param name="neverRuns">An idle entry on a bot that may never sort, created only to be discarded (see the factory in Plugin).</param>
    public AIObjectiveSortStorage(Character character, AIObjectiveManager objectiveManager, float priorityModifier, bool idle = false, bool neverRuns = false,
        AIObjectiveCleanupAll? host = null)
        : base(character, objectiveManager, priorityModifier)
    {
        this.idle = idle;
        this.host = host;
        // Before any early return: even a discarded order objective may sit in the bot's orders until cleanup.
        ObjectiveTracker.Track(objectiveManager, character);
        if (neverRuns)
        {
            Abandon = true;
            return;
        }
        // A host passes its own dismissal on; nobody else would find this objective among the bot's orders.
        if (host == null) { OrderWatcher.Register(character, this); }
        // Failed steps are handled in their callbacks; the order itself never gives up.
        AbandonWhenCannotCompleteSubObjectives = false;
    }

    protected override bool CheckObjectiveState() => false;

    protected override float GetPriority()
    {
        if (host != null)
        {
            Priority = GetHostedPriority(host);
            return Priority;
        }
        LatchOrder();
        if (!IsAllowed)
        {
            HandleDisallowed();
            return Priority;
        }
        if (IsAutonomous)
        {
            // A move under way is finished whatever the settings say now, so nothing is left in the bot's hands.
            // So is an item it took out of storage and still holds after an interruption.
            if (deliver == null)
            {
                bool mayWork = SortOrder.Idle.MayWork(character);
                if (!mayWork && !HoldsTaken) { planned = null; }
                else if (planned == null && Timing.TotalTime >= nextScanTime) { Scan(storage: mayWork); }
            }
            Priority = IdleWork.Priority(PriorityModifier, deliver != null || planned != null);
            return Priority;
        }
        if (deliver == null && planned == null && Timing.TotalTime >= nextScanTime) { Scan(); }
        Priority = deliver != null || planned != null ? objectiveManager.GetOrderPriority(this) : 0.0f;
        return Priority;
    }

    private float GetHostedPriority(AIObjectiveCleanupAll host)
    {
        // Never abandoned while not allowed: the host would drop it for good.
        if (dismissed || !IsAllowed) { return HostedWork.NoWork(order: 0); }
        if (deliver == null && planned == null && Timing.TotalTime >= nextScanTime) { Scan(); }
        return HostedWork.Priority(host, underWay: deliver != null, hasWork: planned != null, order: 0);
    }

    /// <summary>Running as the job's idle entry, not as an order.</summary>
    private bool IsAutonomous => idle;
    /// <summary>
    /// Built for the job's idle entry (the bot gave itself the order). Only ever turns into an order, never back: a
    /// dismissed order is no longer among the bot's orders, but must not start acting as an idle entry. A player who
    /// orders their own character also gives the order to themselves; that objective becomes an order the first time
    /// it is among the bot's orders (<see cref="LatchOrder"/>).
    /// </summary>
    private bool idle;

    private void LatchOrder()
    {
        if (idle && objectiveManager.IsOrder(this)) { idle = false; }
    }

    /// <summary>The idle entry never takes over a dismissed order's items: the shared put-away stores them.</summary>
    public bool CanAdopt => !IsAutonomous;

    /// <summary>Holds an item this objective took out of storage and hasn't delivered.</summary>
    private bool HoldsTaken => taken.Any(item => !item.Removed && character.HasItem(item));

    /// <param name="storage">Idle only: also look at stored items (the idle mode allows new moves), not just what it took.</param>
    private void Scan(bool storage = true)
    {
        taken.RemoveWhere(item => item.Removed || !character.HasItem(item));
        // What it took and still holds first (also for the order, whose pockets-first rule may be switched off).
        planned = MisplacedItems.FindInPockets(character, item => IsIgnored(item) || !taken.Contains(item)).FirstOrDefault()
            ?? (!IsAutonomous ? MisplacedItems.FindNext(character, IsIgnored)
                : storage ? MisplacedItems.FindNext(character, IsIgnored, pockets: false) : null);
        if (planned != null)
        {
            nextScanTime = Timing.TotalTime + ScanIntervalSeconds;
            return;
        }
        // Idle bots stay silent.
        if (!saidSorted && !IsAutonomous)
        {
            saidSorted = true;
            SortTrace.Log(character, "storage is sorted");
            // The host says it once all its parts are done.
            if (host == null) { character.Speak(TextManager.Get(SortedText).Value, identifier: SortedText.ToIdentifier(), minDurationBetweenSimilar: SpeechIntervalSeconds); }
        }
        nextScanTime = Timing.TotalTime + SortedScanIntervalSeconds;
    }

    private bool IsIgnored(Item item) => host?.IsCleaningTool(item) == true || ignoredUntil.TryGetValue(item, out double until) && Timing.TotalTime < until;

    public override void Update(float deltaTime)
    {
        base.Update(deltaTime);
        // Act doesn't run while the delivery is under way, so the claims are kept alive here, but only while this order
        // is what the bot is doing: claims of a bot pulled away (a fire, another order) must run out.
        if (move == null || deliver == null || !IsInActiveChain()) { return; }
        TargetReservations.TryReserve(move.Item, character);
        if (deliver.Destination is ContainerSlot destination)
        {
            TargetReservations.TryClaimSpace(destination.Item, character, Math.Max(destination.FreeSlotsFor(move.Item), 1));
        }
    }

    /// <summary>Set by <see cref="OnDismissed"/>; the objective is inert from then on.</summary>
    private bool dismissed;

    protected override void Act(float deltaTime)
    {
        // Dismissed, but vanilla keeps running its current objective until it sorts again: do nothing more, or what
        // this objective picked up now would belong to nobody (OrderWatcher already has what it carried).
        if (dismissed) { return; }
        // A delivery that left the list without its callback (e.g. removed by vanilla) counts as over.
        if (deliver != null && !SubObjectives.Contains(deliver)) { Finish(delivered: false); }
        if (deliver != null || planned is not SortMove next) { return; }
        // Vanilla picks the next sub-objective only once a second; a loose item found meanwhile goes first.
        if (host?.HasLooseItems == true) { return; }
        planned = null;
        Start(next);
    }

    private void Start(SortMove next)
    {
        Item item = next.Item;
        bool stillThere = next.Source is ItemContainer source ? item.ParentInventory == source.Inventory : character.HasItem(item);
        if (item.Removed || !stillThere || !TargetReservations.TryReserve(item, character))
        {
            nextScanTime = 0.0;
            return;
        }
        ContainerSlot destination = next.Destination;
        if (!TargetReservations.TryClaimSpace(destination.Item, character, Math.Max(destination.FreeSlotsFor(item), 1)))
        {
            TargetReservations.Release(item, character);
            nextScanTime = 0.0;
            return;
        }

        move = next;
        saidSorted = false;
        if (next.Source != null) { taken.Add(item); }
        SortTrace.Log(character, $"moving {MisplacedItems.Describe(next, character)}");
        TryAddSubObjective(ref deliver,
            constructor: () => new AIObjectiveDeliver(character, objectiveManager, PriorityModifier, item, destination)
            {
                KeepIfUndelivered = true,
                FindNewDestination = (held, failed) => Replan(next, held, failed),
            },
            onCompleted: () => Finish(delivered: true),
            onAbandon: () => Finish(delivered: false));
    }

    /// <summary>
    /// The destination can't take the item anymore: another one that ranks strictly higher than where the item came from
    /// (T1), else back where it came from. Never <c>null</c> for an item from storage while its source has room.
    /// </summary>
    private ContainerSlot? Replan(SortMove next, Item held, IReadOnlyCollection<Item> failed)
    {
        SortTrace.Log(character, $"{MisplacedItems.Describe(held)}: no longer going to {string.Join(", ", failed.Select(f => f.ID))}");
        if (Destinations.FindStorage(held, character, exclude: failed, betterThanRank: next.SourceRank) is ContainerSlot better)
        {
            return better;
        }
        if (next.Source is ItemContainer source && !source.Item.Removed && !failed.Contains(source.Item) && source.Inventory.CanBePut(held))
        {
            SortTrace.Log(character, $"putting {MisplacedItems.Describe(held)} back into {MisplacedItems.Describe(source.Item)}");
            return new ContainerSlot(source, null);
        }
        return null;
    }

    private void Finish(bool delivered)
    {
        if (move is SortMove done)
        {
            Item item = done.Item;
            ContainerSlot? destination = deliver?.Destination;
            if (delivered && deliver is { HandedOff: false } && destination != null && destination.Contains(item))
            {
                taken.Remove(item);
                SortTrace.Log(character, $"moved {MisplacedItems.Describe(item)} into {MisplacedItems.Describe(destination.Item)}");
            }
            else
            {
                // Out of reach, taken by someone else, or no room anywhere: left alone for a while.
                SortTrace.Log(character, $"gave up on {MisplacedItems.Describe(item)} for now");
                ignoredUntil[item] = Timing.TotalTime + IgnoreSeconds;
            }
            TargetReservations.Release(item, character);
            TargetReservations.ReleaseSpace(done.Destination.Item, character);
            if (destination != null) { TargetReservations.ReleaseSpace(destination.Item, character); }
        }
        move = null;
        if (deliver != null) { RemoveSubObjective(ref deliver); }
        deliver = null;
        nextScanTime = 0.0;
        PruneIgnored();
    }

    private void PruneIgnored()
    {
        foreach (Item item in ignoredUntil.Keys.Where(item => item.Removed || !IsIgnored(item)).ToList()) { ignoredUntil.Remove(item); }
    }

    /// <summary>Whether this objective is part of what the bot is doing right now (its current objective chain).</summary>
    private bool IsInActiveChain()
    {
        for (AIObjective? current = objectiveManager.CurrentObjective; current != null; current = current.CurrentSubObjective)
        {
            if (current == this) { return true; }
        }
        return false;
    }

    // ---- Dismissal ----

    public IReadOnlyCollection<Item> OnDismissed()
    {
        dismissed = true;
        var items = new List<Item>();
        // What the bot carries at dismissal goes to the shared put-away (3.5).
        if (move?.Item is Item carried && !carried.Removed && character.HasItem(carried) && move.Source != null) { items.Add(carried); }
        // And what it took before an interruption reset it.
        items.AddRange(taken.Where(item => !item.Removed && character.HasItem(item) && !items.Contains(item)));
        taken.Clear();
        ReleaseClaims();
        foreach (AIObjective step in SubObjectives.ToList())
        {
            AIObjective removed = step;
            RemoveSubObjective(ref removed);
        }
        deliver = null;
        move = null;
        planned = null;
        SortTrace.Log(character, $"{(idle ? "idle entry dropped" : "order dismissed")}: {items.Count} item(s) to put away");
        return items;
    }

    /// <summary>
    /// A dismissed Sort Storage order left items to put away and the bot got the order again: they are in its pockets,
    /// where the next scan finds them anyway (T8).
    /// </summary>
    public void Adopt(IReadOnlyCollection<Item> items)
    {
        SortTrace.Log(character, $"took over {items.Count} item(s) from a dismissed order");
        nextScanTime = 0.0;
    }

    private void ReleaseClaims()
    {
        if (move == null) { return; }
        TargetReservations.Release(move.Item, character);
        TargetReservations.ReleaseSpace(move.Destination.Item, character);
        if (deliver?.Destination is ContainerSlot destination) { TargetReservations.ReleaseSpace(destination.Item, character); }
    }

    protected override void OnAbandon()
    {
        base.OnAbandon();
        ReleaseClaims();
    }

    public override void Reset()
    {
        base.Reset();
        // Reset clears the subobjectives (e.g. when the order is selected again); the claims run out by themselves.
        deliver = null;
        move = null;
        planned = null;
        nextScanTime = 0.0;
    }
}
