using Barotrauma;
using CrewExpanded.Core;
using CrewExpanded.Orders.Loot;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Clean;

/// <summary>
/// The Clean Stains order, and the idle entry every job gets (docs/CLEAN_STAINS.md 4.3): get a sprayer with ethanol,
/// clean the stains of the bot's own sub one by one, put the sprayer back when done.
/// </summary>
/// <remarks>
/// <list type="number">
/// <item><b>Get ready</b> (only when there's something to clean): fetch a sprayer, take out paint or an empty bottle,
/// load ethanol (<see cref="SprayerTools"/>). Idle bots keep the ethanol reserve (rule 7). No sprayer or no ethanol: the
/// order says so once a minute, idle bots stay silent (rule 6); both retry after a minute.</item>
/// <item><b>Clean:</b> the nearest unclaimed stain in a safe room of the own sub (rules 2 to 4), with
/// <see cref="AIObjectiveCleanStain"/>. A stain that couldn't be cleaned is left alone for a while.</item>
/// <item><b>Done:</b> nothing left: the sprayer this objective fetched goes back to storage (rule 5). The order then waits
/// and says so once a minute; the idle entry drops to priority 0.</item>
/// </list>
/// When the order is dismissed (or vanilla drops the idle entry), <see cref="OrderWatcher"/> calls
/// <see cref="OnDismissed"/> and has the sprayer put away by <see cref="AIObjectivePutAway"/>.
/// </remarks>
public sealed class AIObjectiveCleanStains : AIObjective, IWatchedOrder
{
    public override Identifier Identifier { get; set; } = CleanOrder.ObjectiveIdentifier;

    private const double SearchIntervalSeconds = 2.0;
    /// <summary>How long a stain that couldn't be cleaned is left alone the first time; doubles with each further failure.</summary>
    private static double IgnoreSeconds => ModSettings.Clean.RetryDelay.Value;
    private const int MaxIgnoreDoublings = 3;
    /// <summary>How long the bot goes without trying after it couldn't get a sprayer or ethanol.</summary>
    private const double ToolRetrySeconds = 60.0;
    /// <summary>An ordered bot keeps the sprayer this long after the last stain, in case more turn up.</summary>
    private const double OrderKeepSprayerSeconds = 10.0;
    private static double SpeechIntervalSeconds => ModSettings.Clean.SpeechInterval.Value;

    /// <summary>The sprayer this objective fetched from storage (not one the bot already had), to be put back.</summary>
    public Item? FetchedSprayer { get; private set; }

    private readonly Dictionary<Decal, double> ignoredUntil = new();
    private readonly Dictionary<Decal, int> failures = new();
    private readonly Dictionary<string, double> lastSpoken = new();

    private AIObjectiveCleanStain? clean;
    private AIObjectiveGetItem? getSprayer;
    private AIObjectiveGetItem? getEthanol;
    private AIObjectiveDeliver? putAway;
    private Item? fetchedEthanol;
    private Stain? lastFound;
    private double nextSearchTime;
    private double nextToolTime;
    private double lastWorkTime;
    private bool hasWork;
    /// <summary>For the trace: whether the idle entry wanted to run at its last priority check.</summary>
    private bool? wasActive;
    /// <summary>Whether this objective was the bot's order when it last ran; dismissal is only noticed afterwards.</summary>
    private bool wasOrder;

    /// <param name="host">The <i>All</i> order this is a part of, if it isn't an order or idle entry of its own.</param>
    /// <param name="neverRuns">
    /// Created only to be discarded (an autonomous entry on a bot that may never clean, see the factory in Plugin).
    /// </param>
    public AIObjectiveCleanStains(Character character, AIObjectiveManager objectiveManager, float priorityModifier, bool neverRuns = false,
        AIObjectiveCleanupAll? host = null)
        : base(character, objectiveManager, priorityModifier)
    {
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
        // Failed steps are handled in their callbacks; the objective itself never gives up.
        AbandonWhenCannotCompleteSubObjectives = false;
    }

    /// <summary>Like vanilla's looping orders it never completes on its own; it stays until dismissed.</summary>
    public override bool CanBeCompleted => !Abandon;

    protected override bool CheckObjectiveState() => false;

    /// <summary>Running as the job's idle entry, not as an order.</summary>
    private bool IsAutonomous => !objectiveManager.IsOrder(host ?? (AIObjective)this);

    private readonly AIObjectiveCleanupAll? host;
    private bool hasSearched;

    public bool IsTool(Item item) => item == FetchedSprayer || item == fetchedEthanol;

    /// <summary>The last look found nothing to clean, and the tools are back in storage.</summary>
    public bool IsDone => hasSearched && !hasWork && !IsBusy && FetchedSprayer == null;

    private bool MayWork => !IsAutonomous || AutonomousCleaning.MayClean(character);

    /// <summary>The bot is in the middle of something that mustn't be dropped halfway (a bottle or the sprayer in transit).</summary>
    private bool IsBusy => clean != null || getSprayer != null || getEthanol != null || putAway != null;

    /// <summary>Holds a sprayer it fetched and has nothing to clean: it still has to put it back.</summary>
    private bool MustPutAway => FetchedSprayer != null && !hasWork;

    protected override float GetPriority()
    {
        if (host != null)
        {
            Priority = GetHostedPriority(host);
            return Priority;
        }
        if (!IsAllowed)
        {
            HandleDisallowed();
            return Priority;
        }
        if (!IsAutonomous)
        {
            wasOrder = true;
            Priority = objectiveManager.GetOrderPriority(this);
            return Priority;
        }
        wasOrder = false;
        if (character.AIController is HumanAIController && MayWork && Timing.TotalTime >= nextSearchTime && !IsBusy)
        {
            hasWork = FindNextStain() != null;
        }
        bool active = IsBusy || MustPutAway || (hasWork && MayWork && Timing.TotalTime >= nextToolTime);
        if (active != wasActive)
        {
            CleanTrace.Log(character, $"idle cleaning {(active ? "active" : "inactive")} (may clean: {MayWork}, stain found: {hasWork}, "
                + $"tools {(Timing.TotalTime >= nextToolTime ? "available" : "on hold")}, busy: {IsBusy})");
            wasActive = active;
        }
        // Scaled like vanilla's idle loops (AIObjectiveLoop.GetPriority): below every order.
        float value = MathHelper.Clamp((AIObjectiveManager.RunPriority - 0.5f) * PriorityModifier / 100.0f, 0.0f, 1.0f);
        Priority = active ? MathHelper.Lerp(0.0f, AIObjectiveManager.LowestOrderPriority - 1, value) : 0.0f;
        return Priority;
    }

    private float GetHostedPriority(AIObjectiveCleanupAll host)
    {
        // Never abandoned while not allowed: the host would drop it for good.
        if (dismissed || !IsAllowed) { return HostedWork.NoWork(order: 1); }
        wasOrder = true;
        if (!IsBusy)
        {
            hasWork = FindNextStain() != null;
            hasSearched = true;
        }
        return HostedWork.Priority(host, underWay: IsBusy,
            hasWork: FetchedSprayer != null || (hasWork && Timing.TotalTime >= nextToolTime), order: 1);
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
        if (clean != null && !SubObjectives.Contains(clean)) { ReleaseClean(); }
        if (getSprayer != null && !SubObjectives.Contains(getSprayer)) { getSprayer = null; }
        if (getEthanol != null && !SubObjectives.Contains(getEthanol)) { getEthanol = null; }
        if (putAway != null && !SubObjectives.Contains(putAway)) { putAway = null; }
        if (FetchedSprayer != null && (FetchedSprayer.Removed || !character.HasItem(FetchedSprayer))) { FetchedSprayer = null; }
        if (IsBusy) { return; }

        // A bottle fetched for the sprayer has arrived: load it.
        if (fetchedEthanol != null && character.Inventory.Contains(fetchedEthanol) && SprayerTools.FindCarried(character) is Item carried)
        {
            Load(ai, carried, fetchedEthanol);
            return;
        }

        // Vanilla picks the next sub-objective only once a second; a loose item found meanwhile goes before the next stain.
        if (host?.HasLooseItems == true) { return; }

        Stain? next = MayWork ? FindNextStain() : null;
        hasWork = next != null;
        if (next == null)
        {
            Done(ai);
            return;
        }
        if (Timing.TotalTime < nextToolTime)
        {
            Done(ai);
            return;
        }
        if (SprayerTools.FindCarried(character) is not Item sprayer)
        {
            FetchSprayer();
            return;
        }
        if (!SprayerTools.IsReady(sprayer))
        {
            PrepareSprayer(ai, sprayer);
            return;
        }
        StartCleaning(next, sprayer);
    }

    // ---- Getting ready ----

    private void FetchSprayer()
    {
        if (SprayerTools.FindSpareSprayer(character) is not Item spare)
        {
            CleanTrace.Log(character, "no sprayer to be had");
            NoToolsForAWhile("bloat_crewexpanded_clean_nosprayer");
            return;
        }
        // Don't fetch a sprayer that can't be loaded (no ethanol, or only the reserve for idle bots).
        if (!SprayerTools.IsReady(spare) && SprayerTools.FindEthanol(character, keepReserve: IsAutonomous) == null)
        {
            NoEthanol();
            return;
        }
        CleanTrace.Log(character, $"fetching a sprayer{(SprayerTools.IsReady(spare) ? " (loaded)" : "")}");
        TargetReservations.TryReserve(spare, character);
        TryAddSubObjective(ref getSprayer,
            constructor: () => new AIObjectiveGetItem(character, spare, objectiveManager, equip: false) { SpeakIfFails = false },
            onCompleted: () =>
            {
                TargetReservations.Release(spare, character);
                FetchedSprayer = SprayerTools.FindCarried(character);
                CleanTrace.Log(character, "got a sprayer");
                RemoveSubObjective(ref getSprayer);
            },
            onAbandon: () =>
            {
                TargetReservations.Release(spare, character);
                CleanTrace.Log(character, "couldn't get the sprayer");
                RemoveSubObjective(ref getSprayer);
                NoToolsForAWhile("bloat_crewexpanded_clean_nosprayer");
            });
    }

    /// <summary>Takes paint or an empty bottle out (rule 1), then loads ethanol, fetching a bottle first if needed.</summary>
    private void PrepareSprayer(HumanAIController ai, Item sprayer)
    {
        foreach (Item unwanted in SprayerTools.Unwanted(sprayer))
        {
            CleanTrace.Log(character, $"taking {unwanted.Name} out of the sprayer");
            if (!character.Inventory.TryPutItem(unwanted, character, CharacterInventory.AnySlot)) { unwanted.Drop(character); }
            ai.StoreItem(unwanted);
        }
        if (SprayerTools.IsReady(sprayer)) { return; }
        if (SprayerTools.FindEthanol(character, keepReserve: IsAutonomous) is not Item bottle)
        {
            NoEthanol();
            return;
        }
        if (bottle.ParentInventory == character.Inventory)
        {
            Load(ai, sprayer, bottle);
            return;
        }
        CleanTrace.Log(character, $"fetching ethanol ({bottle.ConditionPercentage:0} %)");
        fetchedEthanol = bottle;
        TargetReservations.TryReserve(bottle, character);
        TryAddSubObjective(ref getEthanol,
            constructor: () => new AIObjectiveGetItem(character, bottle, objectiveManager, equip: false) { SpeakIfFails = false },
            // The next update loads it.
            onCompleted: () => RemoveSubObjective(ref getEthanol),
            onAbandon: () =>
            {
                CleanTrace.Log(character, "couldn't get the ethanol");
                RemoveSubObjective(ref getEthanol);
                ReleaseFetchedEthanol();
                NoToolsForAWhile("bloat_crewexpanded_clean_noethanol");
            });
    }

    private void Load(HumanAIController ai, Item sprayer, Item bottle)
    {
        bool loaded = !SprayerTools.Unwanted(sprayer).Any()
            && sprayer.OwnInventory is ItemInventory inventory
            && inventory.TryPutItem(bottle, character);
        CleanTrace.Log(character, loaded ? $"loaded the sprayer with ethanol ({bottle.ConditionPercentage:0} %)" : "couldn't load the sprayer");
        ReleaseFetchedEthanol();
        if (loaded) { return; }
        // Don't keep a bottle in the pockets for nothing.
        ai.StoreItem(bottle);
        nextToolTime = Timing.TotalTime + ToolRetrySeconds / 2;
    }

    private void ReleaseFetchedEthanol()
    {
        if (fetchedEthanol != null) { TargetReservations.Release(fetchedEthanol, character); }
        fetchedEthanol = null;
    }

    private void NoEthanol()
    {
        CleanTrace.Log(character, IsAutonomous
            ? $"no ethanol above the reserve ({SprayerTools.StoredEthanol(character):0.0} bottles, reserve {ModSettings.Clean.EthanolReserve.Value:0})"
            : "no ethanol to be had");
        NoToolsForAWhile("bloat_crewexpanded_clean_noethanol");
    }

    /// <summary>No sprayer or no ethanol: the order says so (once a minute); both retry after a while.</summary>
    private void NoToolsForAWhile(string textTag)
    {
        nextToolTime = Timing.TotalTime + ToolRetrySeconds;
        if (!IsAutonomous) { Say(textTag); }
    }

    // ---- Cleaning ----

    private void StartCleaning(Stain stain, Item sprayer)
    {
        if (!StainRegistry.TryClaim(stain, character))
        {
            nextSearchTime = 0.0;
            return;
        }
        lastWorkTime = Timing.TotalTime;
        TryAddSubObjective(ref clean,
            constructor: () => new AIObjectiveCleanStain(character, objectiveManager, PriorityModifier, stain, sprayer),
            onCompleted: () => FinishClean(stain, cleaned: true),
            onAbandon: () => FinishClean(stain, cleaned: false));
    }

    private void FinishClean(Stain stain, bool cleaned)
    {
        lastWorkTime = Timing.TotalTime;
        if (cleaned)
        {
            failures.Remove(stain.Decal);
        }
        else if (clean?.Blameless != true)
        {
            int failed = failures.GetValueOrDefault(stain.Decal);
            failures[stain.Decal] = failed + 1;
            ignoredUntil[stain.Decal] = Timing.TotalTime + IgnoreSeconds * (1 << Math.Min(failed, MaxIgnoreDoublings));
        }
        StainRegistry.Release(stain, character);
        lastFound = null;
        nextSearchTime = 0.0;
        RemoveSubObjective(ref clean);
    }

    /// <summary>
    /// The nearest stain the bot may clean: in its own sub (<see cref="StainRegistry.InOwnSub"/>), in a safe room (rule 4),
    /// not claimed by another bot, not given up on lately. Searched every few seconds.
    /// </summary>
    private Stain? FindNextStain()
    {
        if (Timing.TotalTime < nextSearchTime && (lastFound == null || IsAvailable(lastFound))) { return lastFound; }
        nextSearchTime = Timing.TotalTime + SearchIntervalSeconds;
        foreach (Decal expired in ignoredUntil.Where(entry => entry.Value < Timing.TotalTime).Select(entry => entry.Key).ToList())
        {
            ignoredUntil.Remove(expired);
        }
        lastFound = StainRegistry.InOwnSub(character)
            .Where(IsAvailable)
            .MinBy(stain => Vector2.DistanceSquared(stain.AimWorldPosition, character.WorldPosition));
        return lastFound;
    }

    private bool IsAvailable(Stain stain)
    {
        return stain.IsAlive
            && !ignoredUntil.ContainsKey(stain.Decal)
            && !StainRegistry.IsClaimedByOther(stain, character)
            && IsSafe(stain.Hull);
    }

    /// <summary>Rule 4: no fire, no flooding, no enemies; vanilla's hull safety plus explicit checks.</summary>
    private bool IsSafe(Hull hull)
    {
        if (hull.FireSources.Count > 0 || hull.WaterPercentage > MaxWaterPercentage) { return false; }
        if (character.AIController is not HumanAIController ai) { return false; }
        return ai.GetHullSafety(hull, character) >= HumanAIController.HULL_SAFETY_THRESHOLD;
    }

    /// <summary>Spraying a wall under water does nothing useful.</summary>
    private static float MaxWaterPercentage => ModSettings.Clean.MaxWater.Value * 100.0f;

    // ---- Done ----

    /// <summary>Nothing to clean (or no tools): put the fetched sprayer back, and the order says so.</summary>
    private void Done(HumanAIController ai)
    {
        // As a part of another order the bot has no time to wait for more stains.
        bool keep = host == null && !IsAutonomous && MayWork && Timing.TotalTime - lastWorkTime < OrderKeepSprayerSeconds;
        if (FetchedSprayer is Item sprayer && !keep)
        {
            PutAway(ai, sprayer);
            return;
        }
        // The host says it once all its parts are done.
        if (host == null && !IsAutonomous && hasWork == false && Timing.TotalTime >= nextToolTime) { Say("bloat_crewexpanded_clean_nothing"); }
    }

    /// <summary>One item into storage, like Mine Nearby's unloading (rule 5).</summary>
    private void PutAway(HumanAIController ai, Item item)
    {
        if (Destinations.FindStorage(item, character) is not ContainerSlot destination)
        {
            // Nowhere with room: vanilla's put-away is still better than keeping it.
            CleanTrace.Log(character, $"no storage with room for {item.Name}, leaving it to vanilla");
            ai.StoreItem(item);
            FetchedSprayer = null;
            return;
        }
        CleanTrace.Log(character, $"putting {item.Name} back into {destination.Container.Item.Name}");
        TryAddSubObjective(ref putAway,
            constructor: () => new AIObjectiveDeliver(character, objectiveManager, PriorityModifier, item, destination)
            {
                FindNewDestination = (carried, failed) => Destinations.FindStorage(carried, character, exclude: failed),
            },
            onCompleted: () => FinishPutAway(item),
            // The delivery hands the item to vanilla's put-away itself if the bot still holds it.
            onAbandon: () => FinishPutAway(item));
    }

    private void FinishPutAway(Item item)
    {
        CleanTrace.Log(character, $"put {item.Name} away");
        if (FetchedSprayer == item) { FetchedSprayer = null; }
        RemoveSubObjective(ref putAway);
    }

    /// <summary>Says a line at most once a minute; checked here first so waiting doesn't look up texts every update.</summary>
    private void Say(string textTag)
    {
        if (lastSpoken.TryGetValue(textTag, out double last) && Timing.TotalTime - last < SpeechIntervalSeconds) { return; }
        lastSpoken[textTag] = Timing.TotalTime;
        CleanTrace.Log(character, $"says {textTag}");
        character.Speak(TextManager.Get(textTag).Value, identifier: textTag.ToIdentifier(), minDurationBetweenSimilar: (float)SpeechIntervalSeconds);
    }

    // ---- Lifecycle ----

    private void ReleaseClean()
    {
        if (clean == null) { return; }
        clean.Stop();
        RemoveSubObjective(ref clean);
    }

    /// <summary>
    /// The order was dismissed, or vanilla dropped the idle entry (<see cref="OrderWatcher"/>): drop every step and claim.
    /// The fetched sprayer is then put away by <see cref="AIObjectivePutAway"/>.
    /// </summary>
    public IReadOnlyCollection<Item> OnDismissed()
    {
        dismissed = true;
        ReleaseClean();
        ReleaseFetchedEthanol();
        foreach (AIObjective step in SubObjectives.ToList())
        {
            AIObjective removed = step;
            RemoveSubObjective(ref removed);
        }
        clean = null;
        getSprayer = null;
        getEthanol = null;
        putAway = null;
        var items = new List<Item>();
        if (FetchedSprayer is Item sprayer && !sprayer.Removed && character.HasItem(sprayer)) { items.Add(sprayer); }
        CleanTrace.Log(character, $"{(wasOrder ? "order dismissed" : "idle cleaning dropped")}: {(items.Count > 0 ? "the sprayer" : "nothing")} to put away");
        return items;
    }

    /// <summary>Takes over the sprayer a dismissed Clean Stains objective fetched, so it's put back when this one is done.</summary>
    public void Adopt(IReadOnlyCollection<Item> items)
    {
        foreach (Item item in items.Where(SprayerTools.IsSprayer))
        {
            FetchedSprayer ??= item;
        }
        CleanTrace.Log(character, $"took over the sprayer from a dismissed {CleanOrder.Identifier}");
    }

    /// <summary>Another objective took over for a moment (an order, an emergency): pocket the sprayer.</summary>
    public override void OnDeselected()
    {
        base.OnDeselected();
        clean?.Pause();
    }

    protected override void OnAbandon()
    {
        base.OnAbandon();
        ReleaseClean();
        ReleaseFetchedEthanol();
    }

    public override void Reset()
    {
        // Base clears the subobjectives; the claim and the sprayer in hand have to go with them.
        clean?.Stop();
        ReleaseFetchedEthanol();
        base.Reset();
        clean = null;
        getSprayer = null;
        getEthanol = null;
        putAway = null;
    }
}
