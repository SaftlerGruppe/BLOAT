using Barotrauma;
using Barotrauma.Items.Components;
using CrewExpanded.Core;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Deconstruct;

/// <summary>
/// The Deconstruct order, taken over from vanilla (docs/DECONSTRUCT.md 4.2): feed marked items into deconstructors as
/// vanilla does, and carry the output into storage in the players' sub.
/// </summary>
/// <remarks>
/// <para>Like <see cref="AIObjectiveDeliver"/>, it works out its next step from the world whenever it has none:</para>
/// <list type="number">
/// <item><b>Load</b>: finish gathering a load of marked items, carry it to its deconstructor, put it all in and start
/// it (X6).</item>
/// <item><b>Store</b> what the bot took out of an output, one item after another (<see cref="AIObjectiveDeliver"/> to
/// <see cref="Destinations.FindStorage"/>).</item>
/// <item><b>Collect</b> the output of a deconstructor once it's done (or about to spill): everything, or for one linked
/// to a fabricator only the stacks needed to keep it from spilling (rule 5). The bot walks there and takes as much as
/// its free pockets and hands hold (X6).</item>
/// <item><b>Plan a load</b>: the nearest marked item, the nearest deconstructor whose input has room and whose output
/// can take the result (rule 3), and more marked items nearby, as many as the input and output take (X6).</item>
/// <item><b>Wait</b> next to a deconstructor this bot started while it runs.</item>
/// </list>
/// With nothing left the priority drops to zero, so the bot idles until there's work again, as with vanilla's order.
/// When the order is dismissed, <see cref="OrderWatcher"/> calls <see cref="OnDismissed"/> and has what the bot carries
/// put away by <see cref="AIObjectivePutAway"/>.
/// </remarks>
public sealed class AIObjectiveDeconstruct : AIObjective, IWatchedOrder
{
    public override Identifier Identifier { get; set; } = DeconstructOrder.ObjectiveIdentifier;
    /// <summary>Outpost deconstructors may be used (X1), like vanilla's order.</summary>
    protected override bool AllowInFriendlySubs => true;
    protected override bool RequireOneHandAvailable => true;

    /// <summary>Like vanilla's looping orders it never completes on its own; it stays until dismissed.</summary>
    public override bool CanBeCompleted => !Abandon;

    private const double PlanIntervalSeconds = 0.5;
    private const double WorkCheckIntervalSeconds = 1.0;
    /// <summary>How long a marked item that couldn't be fed is left alone (vanilla clears its ignore list as often).</summary>
    private static double IgnoreSeconds => ModSettings.Deconstruct.RetryDelay.Value;
    private static float SpeechIntervalSeconds => ModSettings.Deconstruct.SpeechInterval.Value;
    /// <summary>Only this many of the nearest marked items are checked per plan, as vanilla's loop targets at most 10.</summary>
    private const int MaxFeedCandidates = 10;
    /// <summary>A load is picked from at most this many marked items near the first one.</summary>
    private const int MaxLoadCandidates = 20;

    private static readonly Identifier NoDeconstructorText = "orderdialogself.deconstructitem.nodeconstructor".ToIdentifier();
    private const string DoneText = "bloat_crewexpanded_deconstruct_done";
    private const string NoStorageText = "bloat_crewexpanded_deconstruct_nostorage";

    /// <summary>Output the bot took and still has to store.</summary>
    private readonly List<Item> carried = new();
    /// <summary>Deconstructors this bot started and waits at while they run.</summary>
    private readonly HashSet<Item> started = new();
    private readonly Dictionary<Item, double> ignoredUntil = new();

    private AIObjectiveDeliver? store;
    private AIObjectiveMoveItem? feed;
    private AIObjectiveGoTo? walk;
    private ISpatialEntity? walkTarget;
    private Item? feedItem;
    private Deconstructor? feedTarget;
    /// <summary>Output the bot is on its way to collect, reserved for it.</summary>
    private readonly List<Item> collecting = new();
    private Deconstructor? collectFrom;
    /// <summary>The deconstructor the bot gathers a load for (X6); only one bot loads a deconstructor at a time.</summary>
    private Deconstructor? loadTarget;
    /// <summary>The marked items of the load, reserved for the bot, picked up or not yet.</summary>
    private readonly List<Item> load = new();
    /// <summary>Marked items the bot picked up and still holds, to put into a deconstructor.</summary>
    private readonly List<Item> gathered = new();

    private double nextPlanTime;
    private double nextWorkCheckTime;
    private bool hasWork;
    private bool checkedDeconstructorExists;

    /// <param name="neverRuns">An idle entry on a bot that may never deconstruct, created only to be discarded (see the factory in Plugin).</param>
    public AIObjectiveDeconstruct(Character character, AIObjectiveManager objectiveManager, float priorityModifier, bool idle = false, bool neverRuns = false)
        : base(character, objectiveManager, priorityModifier)
    {
        this.idle = idle;
        // Before any early return: even a discarded order objective may sit in the bot's orders until cleanup.
        ObjectiveTracker.Track(objectiveManager, character);
        if (neverRuns)
        {
            Abandon = true;
            return;
        }
        OrderWatcher.Register(character, this);
        // Failed steps are handled in their callbacks; the order itself never gives up.
        AbandonWhenCannotCompleteSubObjectives = false;
    }

    protected override bool CheckObjectiveState() => false;

    protected override float GetPriority()
    {
        LatchOrder();
        if (!IsAllowed)
        {
            HandleDisallowed();
            return Priority;
        }
        if (IsAutonomous)
        {
            // A load or a storage trip under way is finished whatever the settings say now. New work starts only while
            // the idle mode allows it; idle bots stay silent.
            if (Timing.TotalTime >= nextWorkCheckTime)
            {
                nextWorkCheckTime = Timing.TotalTime + WorkCheckIntervalSeconds;
                hasWork = IsBusy || (DeconstructOrder.Idle.MayWork(character) && HasWork());
            }
            Priority = IdleWork.Priority(PriorityModifier, hasWork || IsBusy);
            return Priority;
        }
        if (Timing.TotalTime >= nextWorkCheckTime)
        {
            nextWorkCheckTime = Timing.TotalTime + WorkCheckIntervalSeconds;
            bool had = hasWork;
            hasWork = HasWork();
            // Says so when the work runs out, and once at the start if there's no deconstructor at all (as vanilla).
            // Not when the order starts with nothing to do: the marked items may not be reachable yet. Nor while a
            // marked item is only skipped for now (it couldn't be fed, e.g. out of reach): it isn't done.
            if (had && !hasWork && !HasSkippedItems()) { SayNothingLeft(); }
            else if (!hasWork && !checkedDeconstructorExists)
            {
                if (DeconstructorQueries.FindUsable(character).Count == 0) { SayNoDeconstructor(); }
            }
            checkedDeconstructorExists = true;
        }
        Priority = hasWork ? objectiveManager.GetOrderPriority(this) : 0.0f;
        return Priority;
    }

    /// <summary>
    /// Running as the job's idle entry (off by default; <see cref="DeconstructOrder.Idle"/>, docs/SETTINGS.md), not as an
    /// order. Vanilla has no idle deconstructing (X4): this is the mod's own idle mode, only for the items the players
    /// marked, and never at an outpost.
    /// </summary>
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

    /// <summary>The bot carries output or marked items, or a load, a collection or a storage trip is under way.</summary>
    private bool IsBusy => store != null || feed != null || collectFrom != null || loadTarget != null
        || carried.Any(item => !item.Removed && character.HasItem(item))
        || gathered.Any(item => !item.Removed && character.HasItem(item));

    public override void Update(float deltaTime)
    {
        base.Update(deltaTime);
        // Act doesn't run while a step is under way, so the claims are kept alive here, but only while this order is
        // what the bot is doing: claims of a bot pulled away (a fire, another order) must run out.
        if (!IsInActiveChain()) { return; }
        if (feedItem != null && feedTarget != null)
        {
            TargetReservations.TryReserve(feedItem, character);
            TargetReservations.TryClaimSpace(feedTarget.Item, character, Math.Max(FreeInputSlots(feedTarget, feedItem), 1));
        }
        foreach (Item item in collecting) { TargetReservations.TryReserve(item, character); }
        if (loadTarget != null)
        {
            foreach (Item item in load) { TargetReservations.TryReserve(item, character); }
            TargetReservations.TryClaimSpace(loadTarget.Item, character, 1);
        }
    }

    /// <summary>Set by <see cref="OnDismissed"/>; the objective is inert from then on.</summary>
    private bool dismissed;

    protected override void Act(float deltaTime)
    {
        // Dismissed, but vanilla keeps running its current objective until it sorts again: do nothing more, or what
        // this objective picked up now would belong to nobody (OrderWatcher already has what it carried).
        if (dismissed) { return; }
        if (character.AIController is not HumanAIController ai) { return; }
        // A step that left the list without its callback (e.g. removed by vanilla) counts as over.
        if (store != null && !SubObjectives.Contains(store)) { store = null; }
        if (feed != null && !SubObjectives.Contains(feed)) { EndFeed(); }
        if (walk != null && !SubObjectives.Contains(walk)) { StopWalking(); }
        carried.RemoveAll(item => item.Removed || !character.HasItem(item));
        gathered.RemoveAll(item => item.Removed || !character.HasItem(item));
        // A gathered item the players unmarked meanwhile isn't fed: it's put away like output.
        foreach (Item unmarked in gathered.Where(item => !Item.DeconstructItems.Contains(item)).ToList())
        {
            gathered.Remove(unmarked);
            if (!carried.Contains(unmarked)) { carried.Add(unmarked); }
        }

        // A load under way is finished first: its items are reserved and partly in the bot's hands.
        if (loadTarget != null)
        {
            ContinueLoad(ai, loadTarget);
            return;
        }
        // Carried output next: the storage trip is due anyway, and the pockets are needed for the next load.
        if (carried.FirstOrDefault() is Item held)
        {
            Store(ai, held);
            return;
        }
        // Walking to a deconstructor to collect: take the output once there.
        if (collectFrom != null)
        {
            Collect(ai, collectFrom, collecting.ToList());
            return;
        }
        if (Timing.TotalTime < nextPlanTime) { return; }
        nextPlanTime = Timing.TotalTime + PlanIntervalSeconds;
        // Nothing under way: an idle bot only starts something new while the idle mode allows it.
        if (IsAutonomous && !DeconstructOrder.Idle.MayWork(character))
        {
            StopWalking();
            return;
        }

        List<Deconstructor> usable = DeconstructorQueries.FindUsable(character);
        if (FindOutputToCollect(usable) is (Deconstructor source, List<Item> output))
        {
            Collect(ai, source, output);
            return;
        }
        if (FindFeed(usable) is (Item item, Deconstructor target, List<Item> makeRoom))
        {
            if (makeRoom.Count > 0)
            {
                DeconstructTrace.Log(character, $"making room in {Describe(target)} for {item.Name}: {makeRoom.Count} item(s)");
                Collect(ai, target, makeRoom);
            }
            else
            {
                StartLoad(ai, item, target);
            }
            return;
        }
        if (RunningDeconstructor() is Deconstructor running)
        {
            StayNear(running.Item);
            return;
        }
        StopWalking();
    }

    // ---- Planning ----

    /// <summary>Marked items skipped for a while after they couldn't be fed, and still waiting.</summary>
    private bool HasSkippedItems()
    {
        return ignoredUntil.Any(entry => Timing.TotalTime < entry.Value && !entry.Key.Removed
            && Item.DeconstructItems.Contains(entry.Key));
    }

    /// <summary>Whether the order has anything to do now (decides the priority).</summary>
    private bool HasWork()
    {
        if (carried.Any(item => !item.Removed && character.HasItem(item))) { return true; }
        if (store != null || feed != null || collectFrom != null || loadTarget != null) { return true; }
        if (RunningDeconstructor() != null) { return true; }
        List<Deconstructor> usable = DeconstructorQueries.FindUsable(character);
        return FindOutputToCollect(usable) != null || FindFeed(usable) != null;
    }

    /// <summary>
    /// The nearest deconstructor with output to carry off, and which items: all of it, or for one linked to a
    /// fabricator, only what keeps the input it holds from spilling (rule 5). Only output that has a storage to go to.
    /// A running deconstructor is emptied only when it would spill otherwise: the rest waits until it's done, so the
    /// whole output goes in one trip (X6).
    /// </summary>
    private (Deconstructor, List<Item>)? FindOutputToCollect(List<Deconstructor> usable)
    {
        foreach (Deconstructor deconstructor in usable.OrderBy(d => Vector2.DistanceSquared(d.Item.WorldPosition, character.WorldPosition)))
        {
            int missing = DeconstructorQueries.MissingOutputSlots(deconstructor, extra: null);
            if (deconstructor.IsActive && missing <= 0) { continue; }
            List<Item> items = DeconstructorQueries.IsLinkedToFabricator(deconstructor)
                ? StacksToFree(deconstructor, missing)
                : Storable(DeconstructorQueries.OutputStacks(deconstructor).SelectMany(stack => stack));
            if (items.Count > 0) { return (deconstructor, items); }
        }
        return null;
    }

    /// <summary>
    /// Which output to take out of a deconstructor linked to a fabricator to free <paramref name="slots"/> slots: whole
    /// stacks, of what the output holds most of first (the fabricator has plenty of it), smaller stacks first on a tie
    /// (fewer items to carry).
    /// </summary>
    private List<Item> StacksToFree(Deconstructor deconstructor, int slots)
    {
        if (slots <= 0) { return new List<Item>(); }
        List<List<Item>> stacks = DeconstructorQueries.OutputStacks(deconstructor);
        var totals = stacks.SelectMany(stack => stack).GroupBy(item => item.Prefab.Identifier).ToDictionary(group => group.Key, group => group.Count());
        return stacks
            .Where(stack => Storable(stack).Count == stack.Count)
            .OrderByDescending(stack => totals[stack[0].Prefab.Identifier])
            .ThenBy(stack => stack.Count)
            .Take(slots)
            .SelectMany(stack => stack)
            .ToList();
    }

    /// <summary>The items this bot may carry off that have somewhere to go (checked once per kind).</summary>
    private List<Item> Storable(IEnumerable<Item> items)
    {
        var storable = new List<Item>();
        var hasStorage = new Dictionary<Identifier, bool>();
        foreach (Item item in items)
        {
            if (!DeconstructorQueries.IsCollectable(item, character)) { continue; }
            if (!hasStorage.TryGetValue(item.Prefab.Identifier, out bool ok))
            {
                ok = Destinations.FindStorage(item, character) != null;
                hasStorage[item.Prefab.Identifier] = ok;
            }
            if (ok) { storable.Add(item); }
        }
        if (storable.Count == 0 && hasStorage.Count > 0) { Say(NoStorageText); }
        return storable;
    }

    /// <summary>
    /// The nearest marked item and the deconstructor to feed it into: one that can deconstruct it, has an empty input
    /// slot, no other bot loading it, and whose output can take the result (rule 3). A deconstructor linked to a
    /// fabricator may be chosen when room can be made; the third value is then what to take out first. Marked items the
    /// bot already holds come first.
    /// </summary>
    private (Item, Deconstructor, List<Item>)? FindFeed(List<Deconstructor> usable)
    {
        if (usable.Count == 0) { return null; }
        foreach (Item item in MarkedCandidates(character.WorldPosition, MaxFeedCandidates))
        {
            (Deconstructor, List<Item>)? best = null;
            float bestDistance = float.MaxValue;
            foreach (Deconstructor deconstructor in usable)
            {
                if (!DeconstructorQueries.CanDeconstruct(deconstructor, item)) { continue; }
                // One bot loads a deconstructor at a time: its load may take the whole input (X6).
                if (FreeInputSlots(deconstructor, item) <= 0 || TargetReservations.OtherSpaceClaims(deconstructor.Item, character) > 0) { continue; }

                var makeRoom = new List<Item>();
                int missing = DeconstructorQueries.MissingOutputSlots(deconstructor, [item]);
                if (missing > 0)
                {
                    // An unlinked output is emptied before anything is fed (FindOutputToCollect), so what's left there
                    // has nowhere to go: don't feed it.
                    if (!DeconstructorQueries.IsLinkedToFabricator(deconstructor)) { continue; }
                    makeRoom = StacksToFree(deconstructor, missing);
                    if (makeRoom.Count == 0) { continue; }
                }
                float distance = Vector2.DistanceSquared(deconstructor.Item.WorldPosition, item.WorldPosition);
                // A deconstructor that needs no emptying wins over a nearer one that does.
                if (makeRoom.Count == 0) { distance *= 0.25f; }
                if (distance < bestDistance)
                {
                    best = (deconstructor, makeRoom);
                    bestDistance = distance;
                }
            }
            if (best is (Deconstructor target, List<Item> room)) { return (item, target, room); }
        }
        return null;
    }

    /// <summary>
    /// Marked items the bot may feed, not skipped for now: those it holds first, then the nearest to
    /// <paramref name="from"/>.
    /// </summary>
    private IEnumerable<Item> MarkedCandidates(Vector2 from, int count)
    {
        return Item.DeconstructItems
            .Where(item => !(ignoredUntil.TryGetValue(item, out double until) && Timing.TotalTime < until))
            .Where(item => DeconstructorQueries.IsValidTarget(item, character))
            .OrderBy(item => character.HasItem(item) ? 0 : 1)
            .ThenBy(item => Vector2.DistanceSquared(item.WorldPosition, from))
            .Take(count)
            .ToList();
    }

    /// <summary>
    /// The load for <paramref name="target"/>, starting with <paramref name="first"/> (X6): more marked items, those
    /// the bot holds first, then each time the nearest to the last one, as long as the input has the slots (a stack
    /// takes one) and the output can take what they yield (rule 3). How much the bot can carry is found out while
    /// picking them up.
    /// </summary>
    private List<Item> PlanLoad(Item first, Deconstructor target)
    {
        var planned = new List<Item> { first };
        int slots = DeconstructorQueries.EmptySlots(target.InputContainer.Inventory);
        var remaining = MarkedCandidates(first.WorldPosition, MaxLoadCandidates)
            .Where(item => item != first && DeconstructorQueries.CanDeconstruct(target, item) && FreeInputSlots(target, item) > 0)
            .ToList();
        Vector2 from = first.WorldPosition;
        // The players' limit per trip (1 is vanilla's one item at a time).
        int maxLoad = Math.Max((int)MathF.Round(ModSettings.Deconstruct.MaxLoad.Value), 1);
        while (remaining.Count > 0 && planned.Count < maxLoad)
        {
            Item next = remaining
                .OrderBy(item => character.HasItem(item) ? 0 : 1)
                .ThenBy(item => Vector2.DistanceSquared(item.WorldPosition, from))
                .First();
            remaining.Remove(next);
            var trial = planned.Append(next).ToList();
            if (InputSlotsNeeded(target, trial) > slots) { continue; }
            if (DeconstructorQueries.MissingOutputSlots(target, trial) > 0) { continue; }
            planned = trial;
            if (!character.HasItem(next)) { from = next.WorldPosition; }
        }
        return planned;
    }

    /// <summary>Input slots a load takes: items of one kind share slots up to their stack size.</summary>
    private static int InputSlotsNeeded(Deconstructor target, IEnumerable<Item> items)
    {
        ItemInventory input = target.InputContainer.Inventory;
        return items.GroupBy(item => item.Prefab)
            .Sum(group => (int)Math.Ceiling(group.Count() / (double)Math.Max(group.Key.GetMaxStackSize(input), 1)));
    }

    private static int FreeInputSlots(Deconstructor deconstructor, Item item)
    {
        ItemInventory input = deconstructor.InputContainer.Inventory;
        int free = 0;
        for (int i = 0; i < input.Capacity; i++)
        {
            if (input.GetItemAt(i) == null && input.CanBePutInSlot(item, i)) { free++; }
        }
        return free;
    }

    /// <summary>A deconstructor this bot started that is still at work.</summary>
    private Deconstructor? RunningDeconstructor()
    {
        started.RemoveWhere(item => item.Removed || item.GetComponent<Deconstructor>() is not { IsActive: true });
        return started.Select(item => item.GetComponent<Deconstructor>()).FirstOrDefault();
    }

    // ---- Steps ----

    private void Store(HumanAIController ai, Item item)
    {
        if (store != null) { return; }
        StopWalking();
        if (Destinations.FindStorage(item, character) is not ContainerSlot destination)
        {
            // Nowhere with room anymore: vanilla's put-away is still better than keeping it.
            DeconstructTrace.Log(character, $"no storage left for {item.Name}, handing it to vanilla's put-away");
            ai.StoreItem(item);
            carried.Remove(item);
            return;
        }
        DeconstructTrace.Log(character, $"storing {item.Name} in {destination.Item.Name} ({destination.Item.ID})");
        TryAddSubObjective(ref store,
            constructor: () => new AIObjectiveDeliver(character, objectiveManager, PriorityModifier, item, destination)
            {
                FindNewDestination = (held, failed) =>
                {
                    DeconstructTrace.Log(character, $"{held.Name}: no longer going to {string.Join(", ", failed.Select(f => f.ID))}");
                    return Destinations.FindStorage(held, character, exclude: failed);
                },
            },
            onCompleted: () => FinishStore(item),
            // The delivery hands the item to vanilla's put-away itself if the bot still holds it.
            onAbandon: () => FinishStore(item));
    }

    private void FinishStore(Item item)
    {
        if (store?.Destination is ContainerSlot destination && store.IsCompleted && !store.HandedOff)
        {
            DeconstructTrace.Log(character, $"stored {item.Name} in {destination.Item.Name} ({destination.Item.ID})");
        }
        carried.Remove(item);
        RemoveSubObjective(ref store);
    }

    /// <summary>Walks to the deconstructor, then takes <paramref name="items"/> out of its output, as many as fit.</summary>
    private void Collect(HumanAIController ai, Deconstructor source, List<Item> items)
    {
        items.RemoveAll(item => item.Removed || item.ParentInventory != source.OutputContainer.Inventory
            || !TargetReservations.TryReserve(item, character));
        if (items.Count == 0 || source.Item.Removed)
        {
            EndCollect();
            return;
        }
        collectFrom = source;
        if (!ReferenceEquals(collecting, items))
        {
            collecting.Clear();
            collecting.AddRange(items);
        }
        if (!character.CanInteractWith(source.Item, checkLinked: false))
        {
            WalkTo(source.Item, onFail: () =>
            {
                DeconstructTrace.Log(character, $"can't reach {Describe(source)}");
                EndCollect();
                nextPlanTime = Timing.TotalTime + IgnoreSeconds / 6;
            });
            return;
        }
        StopWalking();

        int taken = 0;
        foreach (Item item in items)
        {
            if (!TryCarry(ai, item)) { continue; }
            TargetReservations.Release(item, character);
            if (!carried.Contains(item)) { carried.Add(item); }
            taken++;
        }
        DeconstructTrace.Log(character, $"took {taken} of {items.Count} item(s) from {Describe(source)}");
        if (taken == 0 && items.FirstOrDefault() is Item first)
        {
            // Pockets and hands full of the bot's own things: carry one item at a time, as vanilla (the delivery
            // takes it into the hands and puts away what's there).
            if (Destinations.FindStorage(first, character) is ContainerSlot destination)
            {
                EndCollect();
                TryAddSubObjective(ref store,
                    constructor: () => new AIObjectiveDeliver(character, objectiveManager, PriorityModifier, first, destination)
                    {
                        FindNewDestination = (held, failed) => Destinations.FindStorage(held, character, exclude: failed),
                    },
                    onCompleted: () => FinishStore(first),
                    onAbandon: () => FinishStore(first));
                return;
            }
        }
        EndCollect();
    }

    private void EndCollect()
    {
        foreach (Item item in collecting) { TargetReservations.Release(item, character); }
        collecting.Clear();
        collectFrom = null;
    }

    /// <summary>
    /// Takes the item into a free pocket, or else a free hand. Never puts down or moves what the bot already holds (X6).
    /// </summary>
    private bool TryCarry(HumanAIController ai, Item item)
    {
        if (ai.TakeItem(item, character.Inventory, equip: false, wear: false, dropOtherIfCannotMove: false)) { return true; }
        if (item.ParentInventory is ItemInventory parent && !parent.Container.HasRequiredItems(character, addMessage: false)) { return false; }
        if (item.GetComponent<Pickable>() is not Pickable pickable) { return false; }
        foreach (InvSlotType slots in pickable.AllowedSlots)
        {
            if (!IsHandsOnly(slots) || !AreSlotsEmpty(slots)) { continue; }
            if (character.Inventory.TryPutItem(item, character, [slots])) { return true; }
        }
        return false;
    }

    private static bool IsHandsOnly(InvSlotType slots)
    {
        const InvSlotType hands = InvSlotType.RightHand | InvSlotType.LeftHand;
        return slots != InvSlotType.None && (slots & ~hands) == 0;
    }

    private bool AreSlotsEmpty(InvSlotType slots)
    {
        CharacterInventory inventory = character.Inventory;
        for (int i = 0; i < inventory.Capacity; i++)
        {
            if (slots.HasFlag(inventory.SlotTypes[i]) && inventory.GetItemAt(i) != null) { return false; }
        }
        return true;
    }

    /// <summary>Plans a load for <paramref name="target"/> starting with <paramref name="first"/> and sets off (X6).</summary>
    private void StartLoad(HumanAIController ai, Item first, Deconstructor target)
    {
        if (!TargetReservations.TryClaimSpace(target.Item, character, 1)) { return; }
        List<Item> planned = PlanLoad(first, target).Where(item => TargetReservations.TryReserve(item, character)).ToList();
        if (planned.Count == 0)
        {
            TargetReservations.ReleaseSpace(target.Item, character);
            return;
        }
        loadTarget = target;
        load.Clear();
        load.AddRange(planned);
        DeconstructTrace.Log(character, $"load for {Describe(target)}: {load.Count} item(s): {string.Join(", ", load.Select(item => $"{item.Name} ({item.ID})"))}");
        ContinueLoad(ai, target);
    }

    /// <summary>Picks up the next item of the load; with all of it in hand, takes it to the deconstructor.</summary>
    private void ContinueLoad(HumanAIController ai, Deconstructor target)
    {
        if (target.Item.Removed)
        {
            EndLoad();
            return;
        }
        // Gone, unmarked, taken by someone else, or no room left to carry it (vanilla's check counts the bot's
        // inventory): no longer part of the load.
        foreach (Item item in load.Where(item => !character.HasItem(item)
            && (item.Removed || !Item.DeconstructItems.Contains(item) || !DeconstructorQueries.IsValidTarget(item, character))).ToList())
        {
            DeconstructTrace.Log(character, $"{item.Name} ({item.ID}) left the load");
            DropFromLoad(item);
        }
        foreach (Item item in load.Where(item => character.HasItem(item) && !gathered.Contains(item))) { gathered.Add(item); }

        if (load.Where(item => !character.HasItem(item))
            .OrderBy(item => Vector2.DistanceSquared(item.WorldPosition, character.WorldPosition))
            .FirstOrDefault() is Item next)
        {
            Gather(ai, next, target);
            return;
        }
        if (gathered.Count == 0)
        {
            EndLoad();
            return;
        }
        if (!character.CanInteractWith(target.Item, checkLinked: false))
        {
            WalkTo(target.Item, onFail: () =>
            {
                DeconstructTrace.Log(character, $"can't reach {Describe(target)} with the load");
                EndLoad();
                nextPlanTime = Timing.TotalTime + IgnoreSeconds / 6;
            });
            return;
        }
        StopWalking();
        FeedLoad(target);
        EndLoad();
    }

    /// <summary>Walks to a marked item of the load and picks it up.</summary>
    private void Gather(HumanAIController ai, Item item, Deconstructor target)
    {
        if (!character.CanInteractWith(item))
        {
            ISpatialEntity walkTo = item.GetRootInventoryOwner() as ISpatialEntity ?? item;
            WalkTo(walkTo, onFail: () =>
            {
                DeconstructTrace.Log(character, $"can't reach {item.Name} ({item.ID})");
                ignoredUntil[item] = Timing.TotalTime + IgnoreSeconds;
                DropFromLoad(item);
            });
            return;
        }
        StopWalking();
        if (TryCarry(ai, item))
        {
            gathered.Add(item);
            DeconstructTrace.Log(character, $"picked up {item.Name} ({item.ID}) for the load ({gathered.Count(load.Contains)} of {load.Count})");
            return;
        }
        // Pockets and hands full: go with what the bot has.
        DeconstructTrace.Log(character, $"no room for {item.Name} ({item.ID}): loading with {gathered.Count} item(s)");
        foreach (Item rest in load.Where(other => !character.HasItem(other)).ToList()) { DropFromLoad(rest); }
        if (gathered.Count == 0)
        {
            // Not even one free pocket or hand: one item at a time, as vanilla.
            EndLoad();
            Feed(item, target);
        }
    }

    private void DropFromLoad(Item item)
    {
        load.Remove(item);
        TargetReservations.Release(item, character);
    }

    /// <summary>Puts everything gathered into the input, as much as fits, and starts the deconstructor.</summary>
    private void FeedLoad(Deconstructor target)
    {
        var fed = new List<Item>();
        foreach (Item item in gathered.ToList())
        {
            if (!target.InputContainer.Inventory.TryPutItem(item, character)) { continue; }
            gathered.Remove(item);
            fed.Add(item);
        }
        // What didn't fit (e.g. a player filled a slot meanwhile) stays in hand for the next load.
        DeconstructTrace.Log(character, $"fed {fed.Count} item(s) into {Describe(target)}"
            + (gathered.Count > 0 ? $", {gathered.Count} didn't fit" : ""));
        if (fed.Count > 0) { Start(target, fed); }
    }

    private void EndLoad()
    {
        foreach (Item item in load) { TargetReservations.Release(item, character); }
        if (loadTarget != null) { TargetReservations.ReleaseSpace(loadTarget.Item, character); }
        load.Clear();
        loadTarget = null;
        StopWalking();
    }

    /// <summary>Puts the item into the deconstructor's input and starts it, as vanilla's AIObjectiveDeconstructItem does.</summary>
    private void Feed(Item item, Deconstructor target)
    {
        StopWalking();
        int free = FreeInputSlots(target, item);
        if (!TargetReservations.TryReserve(item, character) || !TargetReservations.TryClaimSpace(target.Item, character, free))
        {
            return;
        }
        feedItem = item;
        feedTarget = target;
        DeconstructTrace.Log(character, $"feeding {item.Name} ({item.ID}) into {Describe(target)}");
        TryAddSubObjective(ref feed,
            constructor: () => new AIObjectiveMoveItem(character, item, objectiveManager,
                sourceContainer: item.Container?.GetComponent<ItemContainer>(), targetContainer: target.InputContainer, priorityModifier: PriorityModifier)
            {
                Equip = true,
                // Never take out what another bot or a player has queued (rule 2): the slot is claimed instead.
                RemoveExistingWhenNecessary = false,
            },
            onCompleted: () =>
            {
                RemoveSubObjective(ref feed);
                if (character.CanInteractWith(target.Item))
                {
                    Start(target, [item]);
                    EndFeed();
                }
                else
                {
                    WalkTo(target.Item, onFail: EndFeed, onArrived: () =>
                    {
                        Start(target, [item]);
                        EndFeed();
                    });
                }
            },
            onAbandon: () =>
            {
                DeconstructTrace.Log(character, $"couldn't feed {item.Name}");
                ignoredUntil[item] = Timing.TotalTime + IgnoreSeconds;
                RemoveSubObjective(ref feed);
                EndFeed();
            });
    }

    private void EndFeed()
    {
        if (feedItem != null) { TargetReservations.Release(feedItem, character); }
        if (feedTarget != null) { TargetReservations.ReleaseSpace(feedTarget.Item, character); }
        feedItem = null;
        feedTarget = null;
        feed = null;
    }

    private void Start(Deconstructor target, IReadOnlyCollection<Item> items)
    {
        List<Item> inside = items.Where(item => item.ParentInventory == target.InputContainer.Inventory).ToList();
        if (target.Item.Removed || inside.Count == 0) { return; }
        target.SetActive(active: true, user: character, createNetworkEvent: true);
        started.Add(target.Item);
        // As vanilla: what's left at the outpost when the crew leaves is moved to the main sub. SetActive clears the
        // flag, so it's set afterwards.
        if (DeconstructorQueries.IsInOutpost(target) && character.AIController is HumanAIController ai)
        {
            foreach (Item item in inside) { ai.HandleRelocation(item); }
            target.RelocateOutputToMainSub = true;
        }
        DeconstructTrace.Log(character, $"started {Describe(target)}");
    }

    private void StayNear(Item deconstructor)
    {
        if (character.CanInteractWith(deconstructor, checkLinked: false))
        {
            StopWalking();
            return;
        }
        WalkTo(deconstructor, onFail: () => started.Remove(deconstructor));
    }

    private void WalkTo(ISpatialEntity target, Action onFail, Action? onArrived = null)
    {
        if (walk != null && walkTarget != target) { StopWalking(); }
        walkTarget = target;
        TryAddSubObjective(ref walk,
            constructor: () => new AIObjectiveGoTo(target, character, objectiveManager, repeat: false,
                minimumCloseEnoughDistance: AIObjectiveGetItem.DefaultReach)
            {
                SpeakIfFails = false,
                endNodeFilter = AIObjectiveGetItem.CreateEndNodeFilter(target),
            },
            onCompleted: () =>
            {
                StopWalking();
                onArrived?.Invoke();
            },
            onAbandon: () =>
            {
                StopWalking();
                onFail();
            });
    }

    private void StopWalking()
    {
        if (walk != null) { RemoveSubObjective(ref walk); }
        walk = null;
        walkTarget = null;
    }

    // ---- Talking ----

    private void SayNothingLeft() => Say(DoneText);

    private void SayNoDeconstructor()
    {
        if (IsAutonomous) { return; }
        character.Speak(TextManager.Get(NoDeconstructorText).Value, identifier: NoDeconstructorText, minDurationBetweenSimilar: SpeechIntervalSeconds);
    }

    private void Say(string textTag)
    {
        // Idle bots stay silent.
        if (IsAutonomous) { return; }
        character.Speak(TextManager.Get(textTag).Value, identifier: textTag.ToIdentifier(), minDurationBetweenSimilar: SpeechIntervalSeconds);
    }

    private static string Describe(Deconstructor deconstructor) => $"{deconstructor.Item.Name} ({deconstructor.Item.ID})";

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
        var items = new List<Item>(carried);
        // The marked items gathered for a load: put away too, they stay marked for the next order.
        items.AddRange(gathered.Where(item => !item.Removed && character.HasItem(item) && !items.Contains(item)));
        // The marked item on its way into a deconstructor: stored rather than dropped (vanilla drops it).
        if (feedItem != null && character.HasItem(feedItem)) { items.Add(feedItem); }
        // The delivery's item, if it was taken in the hands rather than into the pockets.
        if (store?.Item is Item delivering && character.HasItem(delivering)) { items.Add(delivering); }

        EndCollect();
        EndFeed();
        EndLoad();
        gathered.Clear();
        foreach (AIObjective step in SubObjectives.ToList())
        {
            AIObjective removed = step;
            RemoveSubObjective(ref removed);
        }
        store = null;
        walk = null;
        walkTarget = null;
        carried.Clear();
        started.Clear();
        DeconstructTrace.Log(character, $"{(idle ? "idle entry dropped" : "order dismissed")}: {items.Count} item(s) to put away");
        return items;
    }

    public void Adopt(IReadOnlyCollection<Item> items)
    {
        DeconstructTrace.Log(character, $"took over {items.Count} item(s) from a dismissed order");
        foreach (Item item in items)
        {
            if (item.Removed || !character.HasItem(item) || carried.Contains(item) || gathered.Contains(item)) { continue; }
            // Marked items are fed with the next load rather than stored.
            if (Item.DeconstructItems.Contains(item)) { gathered.Add(item); }
            else { carried.Add(item); }
        }
    }

    protected override void OnAbandon()
    {
        base.OnAbandon();
        EndCollect();
        EndFeed();
        EndLoad();
    }

    public override void Reset()
    {
        base.Reset();
        // Reset clears the subobjectives (e.g. when the order is selected again); the claims run out by themselves.
        store = null;
        feed = null;
        walk = null;
        walkTarget = null;
        feedItem = null;
        feedTarget = null;
        collecting.Clear();
        collectFrom = null;
        load.Clear();
        loadTarget = null;
    }
}
