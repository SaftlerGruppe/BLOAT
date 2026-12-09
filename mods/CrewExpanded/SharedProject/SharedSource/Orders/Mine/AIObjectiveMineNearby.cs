using Barotrauma;
using CrewExpanded.Core;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Mine;

/// <summary>
/// The Mine Nearby order (docs/MINE_NEARBY.md, 4.4): unload inside, trip outside, return, repeated.
/// </summary>
/// <remarks>
/// <list type="number">
/// <item><b>Inside:</b> unload what the last trip collected into storage. If minerals are wanted and in range, get a
/// plasma cutter with a safe tank (<see cref="PlasmaCutter"/>); without one the bot collects plants only. Then, while the
/// sub is stopped, the bot is fit (<see cref="MiningSafety.IsFit"/>), no enemy is at the sub and something is in reach,
/// put on a suit, top up its tank if the trip needs more, and go; otherwise wait and say why.</item>
/// <item><b>Trip:</b> collect the best unclaimed resource (<see cref="AIObjectiveHarvest"/>), one after another: the
/// nearest that isn't too deep for the suit and that the tank covers there and back (<see cref="MiningSafety"/>),
/// preferring ones away from other bots' claims. Turn back when the inventory is full, nothing is left, the time limit
/// is up, the sub moves or the bot isn't safe (<see cref="MiningSafety.UnsafeReason"/>). Checked every update.</item>
/// <item><b>Return:</b> swim back into the sub (<see cref="AIObjectiveGoTo"/> with <c>AllowGoingOutside</c>, MQ11). If
/// that fails twice, FindSafety is let through to bring the bot in (the MQ11 fallback).</item>
/// </list>
/// When the order is dismissed, <see cref="OrderWatcher"/> calls <see cref="OnDismissed"/> and has the haul and the
/// cutter put away by <see cref="AIObjectivePutAway"/>.
/// <para>
/// Also every job's idle entry when the idle mode is on (off by default; <see cref="MineOrder.Idle"/>, docs/SETTINGS.md).
/// Idle, the bot is silent and only sets out while the idle mode allows it and the same checks as the order pass; it
/// rests a while after anything stopped it. A trip under way outranks the other idle entries, so it isn't broken off
/// for restocking or cleaning, and turns back when the idle mode no longer allows it. The haul is always unloaded,
/// and a cutter the idle trip fetched goes back to storage.
/// </para>
/// </remarks>
public sealed class AIObjectiveMineNearby : AIObjective, IWatchedOrder
{
    public enum MiningState
    {
        /// <summary>Inside the sub: unloading or waiting for something to collect.</summary>
        Inside,
        /// <summary>Heading out or outside, collecting.</summary>
        Trip,
        /// <summary>On the way back.</summary>
        Return,
    }

    public override Identifier Identifier { get; set; } = MineOrder.ObjectiveIdentifier;

    /// <summary>Otherwise vanilla abandons the objective the moment the bot leaves the airlock (AIObjective.IsAllowed).</summary>
    protected override bool AllowOutsideSubmarine => true;

    /// <summary>
    /// Keeps the suit on for the whole trip, and inside while the bot is getting ready for the next one, so it isn't
    /// taken off and put back on between trips.
    /// </summary>
    public override bool KeepDivingGearOn => State != MiningState.Inside || preparing;

    /// <summary>Above this speed (m/s) the sub counts as moving (MQ9).</summary>
    public static float MaxSubSpeed => ModSettings.Mine.MaxSubSpeed.Value;

    /// <summary>How long an unreachable resource is left alone the first time; doubles with each further failure.</summary>
    private static double IgnoreSeconds => ModSettings.Mine.RetryDelay.Value;
    private const int MaxIgnoreDoublings = 4;
    private const double SearchIntervalSeconds = 5.0;
    /// <summary>How long the bot waits inside after a trip it had to cut short for its own safety, or couldn't start.</summary>
    private const double UnsafeTripCooldownSeconds = 30.0;
    private const double ReturnRetrySeconds = 3.0;
    /// <summary>After this many failed swims back, FindSafety takes over (MQ11).</summary>
    private const int MaxReturnFailures = 2;
    private static double SpeechIntervalSeconds => ModSettings.Mine.SpeechInterval.Value;
    /// <summary>How long the bot goes without minerals after it couldn't get a cutter or a tank.</summary>
    private const double CutterRetrySeconds = 60.0;
    /// <summary>Bots of one sub leave at least this far apart, so they don't crowd the airlock.</summary>
    private const double AirlockStaggerSeconds = 4.0;
    /// <summary>Resources this close to another bot's claim (world units, 5 m) count as <see cref="ClusterPenalty"/> farther away.</summary>
    private const float ClusterRadius = 500.0f;
    private const float ClusterPenalty = 1500.0f;
    /// <summary>A spare tank must be this many percentage points fuller than the suit's to be worth the swap.</summary>
    private const float MinTopUpGain = 20.0f;
    /// <summary>
    /// How long the bot waits after finding everything too deep or beyond its tank. Those checks need the suit on, and
    /// vanilla takes it off while waiting, so checking sooner would only put it on and off again.
    /// </summary>
    private const double BlockedRetrySeconds = 60.0;
    /// <summary>Drain is only measured over trips at least this long (seconds); short ones are mostly noise.</summary>
    private const double MinDrainSampleSeconds = 20.0;
    /// <summary>How long an idle bot rests after something kept it from setting out (it is checked again then).</summary>
    private const double IdleRestSeconds = 60.0;
    /// <summary>
    /// The priority modifier of an idle trip once under way: above idle restocking (0.3), cleaning and looting, so a bot
    /// outside isn't called in for them. Still far below orders, emergencies and repairs.
    /// </summary>
    private const float IdleTripPriorityModifier = 0.35f;

    /// <summary>When the last bot of each sub set out; shared by all orders (<see cref="ClearShared"/>).</summary>
    private static readonly Dictionary<Submarine, double> lastTripStart = new();

    public MiningState State
    {
        get => state;
        private set
        {
            if (state != value) { MiningTrace.Log(character, $"{state} -> {value}"); }
            state = value;
        }
    }
    private MiningState state;

    /// <summary>
    /// The bot is on a trip and wants to stay outside; <see cref="FindSafetyPatch"/> lets it while it's safe. Off once
    /// the swim back failed too often, so vanilla brings the bot in.
    /// </summary>
    public bool KeepsBotOutside => State == MiningState.Trip || (State == MiningState.Return && returnFailures < MaxReturnFailures);

    /// <summary>What this order collected and still has to unload.</summary>
    public IReadOnlyList<Item> Haul => haul;
    /// <summary>The cutter this order fetched from storage (not one the bot already had), to be put back when dismissed.</summary>
    public Item? FetchedCutter { get; private set; }

    private readonly List<Item> haul = new();
    private readonly Dictionary<Item, double> ignoredUntil = new();
    private readonly Dictionary<Item, int> failedHarvests = new();
    private readonly HashSet<Hull> failedHulls = new();
    private readonly Dictionary<string, double> lastSpoken = new();

    private AIObjectiveHarvest? harvest;
    private AIObjectiveGoTo? returnTrip;
    private AIObjectiveDeliver? unload;
    private AIObjectiveGetItem? getCutter;
    private AIObjectiveGetItem? getTank;
    private AIObjectiveFindDivingGear? suitUp;
    /// <summary>A tank on its way to the bot's pockets, and the cutter or suit it is meant for.</summary>
    private Item? fetchedTank;
    private Item? fetchedTankFor;
    /// <summary>The bot is getting ready for a trip (or just back from one): keep the suit on.</summary>
    private bool preparing;
    /// <summary>Until then, minerals are left alone (no cutter or tank to be had).</summary>
    private double nextCutterTime;
    private double nextMineralCheckTime;
    private bool mineralsInRange;
    /// <summary>When the bot left the sub on the current trip; null until it's outside.</summary>
    private double? outsideSince;
    private float? outsideTank;
    private double harvestStartTime;
    private float? harvestStartTank;
    private double nextSearchTime;
    private double nextTripTime;
    private double nextReturnTime;
    private int returnFailures;
    private Resource? lastFound;
    /// <summary>Why the last search found nothing although resources were in range, for what the bot says.</summary>
    private SearchBlock lastBlock;

    private enum SearchBlock { None, TooDeep, Oxygen }

    /// <summary>Idle: until then the bot doesn't set out (something kept it in).</summary>
    private double idleRestUntil;
    /// <summary>Idle: whether the last check found everything ready for a trip.</summary>
    private bool idleReady;
    private double nextIdleCheckTime;

    /// <param name="neverRuns">An idle entry on a bot that may never mine, created only to be discarded (see the factory in Plugin).</param>
    public AIObjectiveMineNearby(Character character, AIObjectiveManager objectiveManager, Identifier option, float priorityModifier, bool idle = false, bool neverRuns = false)
        // No option (e.g. an order from an old save) means everything.
        : base(character, objectiveManager, priorityModifier, option == Identifier.Empty ? MineOrder.Options.All : option)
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
        // Given (or reloaded) while outside: get back in first. Not an idle entry vanilla rebuilt while the bot was outside
        // (e.g. a Mine Nearby order dismissed mid-trip) unless idle mining may run: otherwise it would claim a trip and
        // keep FindSafety from bringing the bot in.
        State = character.CurrentHull == null && (!idle || MineOrder.Idle.MayWork(character)) ? MiningState.Return : MiningState.Inside;
    }

    /// <summary>Like vanilla's looping orders it never completes on its own; it stays until dismissed.</summary>
    public override bool CanBeCompleted => !Abandon;

    /// <summary>Lets <see cref="Act"/> check the trip's turn-back rules while a harvest runs (see the top of Act).</summary>
    protected override bool ConcurrentObjectives => true;

    protected override bool CheckObjectiveState() => false;

    // ---- Idle ----

    /// <summary>Running as the job's idle entry, not as an order.</summary>
    public bool IsAutonomous => idle;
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

    /// <summary>
    /// Idle: the bot may set out now (settings, rest). Never while it has an order, even one with nothing to do right now
    /// (vanilla would let idle work run then): a bot the players gave an order doesn't swim off on its own.
    /// </summary>
    private bool IdleMayStart => IdleMayGoOut && Timing.TotalTime >= idleRestUntil;

    /// <summary>Idle: the settings allow mining and the bot has no order.</summary>
    private bool IdleMayGoOut => MineOrder.Idle.MayWork(character) && !objectiveManager.HasOrders();

    /// <summary>Holds the cutter it fetched itself, which goes back to storage unless another trip follows.</summary>
    private bool HoldsFetchedCutter => FetchedCutter is Item cutter && !cutter.Removed && character.HasItem(cutter);

    /// <summary>A trip, the unloading or the getting ready is under way, or a fetched cutter is still to be put back.</summary>
    private bool IsUnderWay => State != MiningState.Inside || haul.Count > 0 || SubObjectives.Any() || preparing || HoldsFetchedCutter;

    protected override float GetPriority()
    {
        LatchOrder();
        if (!IsAllowed)
        {
            HandleDisallowed();
            return Priority;
        }
        if (!IsAutonomous)
        {
            Priority = objectiveManager.GetOrderPriority(this);
            return Priority;
        }
        bool underWay = IsUnderWay;
        if (!underWay && Timing.TotalTime >= nextIdleCheckTime)
        {
            nextIdleCheckTime = Timing.TotalTime + SearchIntervalSeconds;
            bool ready = IdleMayStart && IsReadyToSetOut();
            if (ready != idleReady) { MiningTrace.Log(character, $"idle mining {(ready ? "ready" : "not ready")}"); }
            idleReady = ready;
        }
        float modifier = State != MiningState.Inside ? IdleTripPriorityModifier : PriorityModifier;
        Priority = IdleWork.Priority(modifier, underWay || (idleReady && IdleMayStart));
        return Priority;
    }

    /// <summary>
    /// The quick checks before an idle bot gets ready: the sub is stopped, the bot is fit and has room, no enemy is at
    /// the sub and something is in range. The rest (cutter, suit, depth, oxygen) is found out on the way, as for the order.
    /// </summary>
    private bool IsReadyToSetOut()
    {
        if (ItemQueries.HomeSub(character) is not Submarine home || Timing.TotalTime < nextTripTime) { return false; }
        if (!IsSubStopped(home) || !MiningSafety.IsFit(character) || !HasRoomForMore()) { return false; }
        if (MiningSafety.FindEnemy(character, nearSubOf: character) != null) { return false; }
        return MiningTargets.Find(home.WorldPosition, ModSettings.Mine.RangeMeters.Value, Option, character)
            .Any(resource => !ignoredUntil.TryGetValue(resource.Item, out double until) || until < Timing.TotalTime);
    }

    /// <summary>Set by <see cref="OnDismissed"/>; the objective is inert from then on.</summary>
    private bool dismissed;

    protected override void Act(float deltaTime)
    {
        // Dismissed, but vanilla keeps running its current objective until it sorts again: do nothing more, or what
        // this objective picked up now would belong to nobody (OrderWatcher already has what it carried).
        if (dismissed) { return; }
        if (character.AIController is not HumanAIController ai || ItemQueries.HomeSub(character) is not Submarine home)
        {
            return;
        }
        // A step that left the list without its callback (e.g. removed by vanilla) counts as over.
        if (harvest != null && !SubObjectives.Contains(harvest)) { ReleaseHarvest(); }
        if (returnTrip != null && !SubObjectives.Contains(returnTrip)) { returnTrip = null; }
        if (unload != null && !SubObjectives.Contains(unload)) { unload = null; }
        if (getCutter != null && !SubObjectives.Contains(getCutter)) { getCutter = null; }
        if (getTank != null && !SubObjectives.Contains(getTank)) { getTank = null; }
        if (suitUp != null && !SubObjectives.Contains(suitUp)) { suitUp = null; }
        haul.RemoveAll(item => item.Removed || !character.HasItem(item));
        if (FetchedCutter is { Removed: true }) { FetchedCutter = null; }

        // Vanilla only calls Act while no step runs, unless ConcurrentObjectives is set (AIObjective.TryComplete). It is
        // set so that a trip can turn back in the middle of a harvest (a long swim, a 45 s cut). Nothing else runs
        // alongside a step: everything below still assumes the bot has nothing else to do, so at most one step ever
        // runs and vanilla's concurrent handling of sub-objectives changes nothing else.
        if (SubObjectives.Any())
        {
            if (State == MiningState.Trip && TurnBackReason(home, TrackOutside()) is TurnBack reason) { StartReturn(reason); }
            return;
        }

        switch (State)
        {
            case MiningState.Inside:
                ActInside(ai, home);
                break;
            case MiningState.Trip:
                ActTrip(home);
                break;
            case MiningState.Return:
                ActReturn(home);
                break;
        }
    }

    // ---- Inside ----

    private void ActInside(HumanAIController ai, Submarine home)
    {
        if (unload != null || getCutter != null || getTank != null || suitUp != null) { return; }
        if (haul.FirstOrDefault() is Item item)
        {
            Unload(ai, item);
            return;
        }
        if (IsAutonomous && !IdleMayStart)
        {
            // Idle and not (or no longer) allowed to set out: put back a cutter fetched for it, then rest.
            preparing = false;
            if (HoldsFetchedCutter && FetchedCutter is Item cutter)
            {
                MiningTrace.Log(character, "idle: putting the cutter back");
                FetchedCutter = null;
                haul.Add(cutter);
            }
            return;
        }
        // A tank fetched for the cutter or the suit has arrived: put it in.
        if (fetchedTank != null && fetchedTankFor != null && character.Inventory.Contains(fetchedTank))
        {
            LoadTank(ai, fetchedTankFor, fetchedTank);
            return;
        }
        if (Timing.TotalTime < nextTripTime) { return; }
        if (!PrepareCutter(home)) { return; }
        if (!IsSubStopped(home))
        {
            Wait("bloat_crewexpanded_mine_waitingforstop");
            return;
        }
        if (!MiningSafety.IsFit(character))
        {
            Wait("bloat_crewexpanded_mine_notfit");
            return;
        }
        if (MiningSafety.FindEnemy(character, nearSubOf: character) is Character enemy)
        {
            MiningTrace.Log(character, $"staying in: {enemy.Name} near the sub");
            Wait("bloat_crewexpanded_mine_enemy");
            return;
        }
        if (FindNextTarget(home) is not Resource next)
        {
            // Nothing the suit's tank covers: a fuller tank may change that (the suit stays on meanwhile).
            if (lastBlock == SearchBlock.Oxygen)
            {
                preparing = true;
                if (TryTopUpSuit(ai, MiningSafety.SuitTankPercentage(character) + MinTopUpGain)) { return; }
            }
            if (lastBlock == SearchBlock.TooDeep) { WaitBlocked("bloat_crewexpanded_mine_toodeep"); }
            else if (lastBlock == SearchBlock.Oxygen) { WaitBlocked("bloat_crewexpanded_mine_lowoxygen"); }
            else if (WantsMinerals(home)) { Wait("bloat_crewexpanded_mine_nocutter"); }
            else { Wait("bloat_crewexpanded_mine_nothingnearby", ("[range]", $"{ModSettings.Mine.RangeMeters.Value:0}")); }
            return;
        }
        if (!HasRoomForMore())
        {
            Wait("bloat_crewexpanded_mine_inventoryfull");
            return;
        }

        // Something to do: suit up first, so the search can weigh depth and oxygen against the real suit.
        preparing = true;
        if (MiningSafety.WornSuit(character) == null)
        {
            SuitUp();
            return;
        }
        float workSeconds = AIObjectiveHarvest.WorkSeconds(next.Kind);
        float needed = MiningSafety.StartOxygenNeeded(character, next.Item.WorldPosition, workSeconds);
        if (MiningSafety.SuitTankPercentage(character) is float tank && tank < needed)
        {
            if (TryTopUpSuit(ai, needed)) { return; }
            MiningTrace.Log(character, $"staying in: tank {tank:0} % < {needed:0} % needed for {next.Item.Name}");
            WaitBlocked("bloat_crewexpanded_mine_lowoxygen");
            return;
        }
        // One bot through the airlock at a time.
        if (lastTripStart.TryGetValue(home, out double last) && Timing.TotalTime - last < AirlockStaggerSeconds) { return; }
        lastTripStart[home] = Timing.TotalTime;

        State = MiningState.Trip;
        outsideSince = null;
        outsideTank = null;
    }

    /// <summary>
    /// Says why the bot isn't going out and lets the suit come off; checked again on the next update. An idle bot says
    /// nothing and rests a while instead.
    /// </summary>
    private void Wait(string textTag, params (string Variable, string Value)[] variables)
    {
        preparing = false;
        if (IsAutonomous)
        {
            MiningTrace.Log(character, $"idle: not setting out ({textTag}), resting");
            idleRestUntil = Timing.TotalTime + IdleRestSeconds;
            idleReady = false;
            return;
        }
        Say(textTag, variables);
    }

    /// <summary>Like <see cref="Wait"/>, for blocks only seen with the suit on: checked again after <see cref="BlockedRetrySeconds"/>.</summary>
    private void WaitBlocked(string textTag)
    {
        nextTripTime = Timing.TotalTime + BlockedRetrySeconds;
        lastFound = null;
        nextSearchTime = 0.0;
        Wait(textTag);
    }

    private void SuitUp()
    {
        MiningTrace.Log(character, "putting on a diving suit");
        TryAddSubObjective(ref suitUp,
            constructor: () => new AIObjectiveFindDivingGear(character, needsDivingSuit: true, objectiveManager),
            onCompleted: () => RemoveSubObjective(ref suitUp),
            onAbandon: () =>
            {
                MiningTrace.Log(character, "no diving suit to be had");
                RemoveSubObjective(ref suitUp);
                nextTripTime = Timing.TotalTime + UnsafeTripCooldownSeconds;
                Wait("bloat_crewexpanded_mine_nosuit");
            });
    }

    /// <summary>
    /// Swaps the suit's tank for a fuller spare one, if one at least <paramref name="needed"/> % full (and clearly fuller
    /// than the current one) is to be had. Returns true while that's under way.
    /// </summary>
    private bool TryTopUpSuit(HumanAIController ai, float? needed)
    {
        if (MiningSafety.WornSuit(character) is not Item suit || MiningSafety.SuitTankPercentage(character) is not float current) { return false; }
        float wanted = Math.Max(needed ?? 0.0f, current + MinTopUpGain);
        if (PlasmaCutter.FindSpareTank(character, minPercentage: wanted) is not Item spare) { return false; }
        MiningTrace.Log(character, $"topping up the suit: {current:0} % -> {spare.ConditionPercentage:0} %");
        FetchTank(ai, suit, spare);
        return true;
    }

    // ---- The cutter (minerals) ----

    /// <summary>Minerals are wanted and in range, but the bot has no cutter ready for a trip.</summary>
    private bool WantsMinerals(Submarine home)
    {
        if (!MiningTargets.OptionIncludes(Option, ResourceKind.Mineral)) { return false; }
        if (PlasmaCutter.IsReadyForTrip(PlasmaCutter.FindCarried(character))) { return false; }
        // The level search is the expensive part: at most once per search interval.
        if (Timing.TotalTime >= nextMineralCheckTime)
        {
            nextMineralCheckTime = Timing.TotalTime + SearchIntervalSeconds;
            mineralsInRange = MiningTargets.Find(home.WorldPosition, ModSettings.Mine.RangeMeters.Value, MineOrder.Options.Minerals, character)
                .Any(resource => !ignoredUntil.ContainsKey(resource.Item));
        }
        return mineralsInRange;
    }

    /// <summary>
    /// Gets a plasma cutter with a safe, full enough tank before a trip, if minerals are wanted and in range. Returns
    /// false while that's in progress. If no cutter or tank can be had, minerals are left alone for a while and the trip
    /// goes ahead with plants (FindNextTarget only offers minerals while the cutter can fire).
    /// </summary>
    private bool PrepareCutter(Submarine home)
    {
        if (Timing.TotalTime < nextCutterTime || !WantsMinerals(home)) { return true; }

        if (PlasmaCutter.FindCarried(character) is not Item cutter)
        {
            MiningTrace.Log(character, "fetching a plasma cutter");
            TryAddSubObjective(ref getCutter,
                constructor: () => new AIObjectiveGetItem(character, PlasmaCutter.Tag, objectiveManager, equip: false),
                onCompleted: () =>
                {
                    MiningTrace.Log(character, "got a plasma cutter");
                    FetchedCutter = PlasmaCutter.FindCarried(character);
                    RemoveSubObjective(ref getCutter);
                },
                onAbandon: () =>
                {
                    MiningTrace.Log(character, "no plasma cutter to be had");
                    RemoveSubObjective(ref getCutter);
                    NoCutterForAWhile();
                });
            return false;
        }
        if (PlasmaCutter.FindSpareTank(character) is not Item tank)
        {
            MiningTrace.Log(character, "no spare oxygen tank for the cutter");
            NoCutterForAWhile();
            return true;
        }
        MiningTrace.Log(character, $"getting an oxygen tank for the cutter ({tank.ConditionPercentage:0} %)");
        FetchTank((HumanAIController)character.AIController, cutter, tank);
        return false;
    }

    /// <summary>Puts <paramref name="tank"/> into <paramref name="container"/> (cutter or suit), fetching it first if needed.</summary>
    private void FetchTank(HumanAIController ai, Item container, Item tank)
    {
        if (tank.ParentInventory == character.Inventory)
        {
            LoadTank(ai, container, tank);
            return;
        }
        fetchedTank = tank;
        fetchedTankFor = container;
        TargetReservations.TryReserve(tank, character);
        TryAddSubObjective(ref getTank,
            constructor: () => new AIObjectiveGetItem(character, tank, objectiveManager, equip: false),
            // The next update loads it (ActInside).
            onCompleted: () => RemoveSubObjective(ref getTank),
            onAbandon: () =>
            {
                MiningTrace.Log(character, "couldn't get the oxygen tank");
                RemoveSubObjective(ref getTank);
                bool forCutter = fetchedTankFor != null && PlasmaCutter.IsCutter(fetchedTankFor);
                ReleaseFetchedTank();
                if (forCutter) { nextCutterTime = Timing.TotalTime + CutterRetrySeconds / 2; }
                else { nextTripTime = Timing.TotalTime + UnsafeTripCooldownSeconds; }
            });
    }

    /// <summary>
    /// Puts the tank into the cutter or the suit, taking out what was in its place first: everything from a cutter
    /// (welding fuel must never stay in: it explodes, rule 5), the oxygen tanks from a suit. What comes out goes to
    /// vanilla's put-away.
    /// </summary>
    private void LoadTank(HumanAIController ai, Item container, Item tank)
    {
        bool isCutter = PlasmaCutter.IsCutter(container);
        bool loaded = false;
        if (container.OwnInventory is ItemInventory inventory && !container.Removed && character.HasItem(container))
        {
            foreach (Item old in inventory.AllItems.Where(old => isCutter || old.HasTag(PlasmaCutter.OxygenSourceTag)).ToList())
            {
                if (!character.Inventory.TryPutItem(old, character, CharacterInventory.AnySlot)) { old.Drop(character); }
                ai.StoreItem(old);
            }
            loaded = inventory.TryPutItem(tank, character);
        }
        string what = isCutter ? "the cutter" : "the suit";
        MiningTrace.Log(character, loaded ? $"loaded {what} ({tank.ConditionPercentage:0} %)" : $"couldn't load {what}");
        ReleaseFetchedTank();
        if (loaded) { return; }
        // Don't keep a spare tank in the pockets for nothing.
        ai.StoreItem(tank);
        if (isCutter) { NoCutterForAWhile(); }
        else { nextTripTime = Timing.TotalTime + UnsafeTripCooldownSeconds; }
    }

    private void NoCutterForAWhile()
    {
        nextCutterTime = Timing.TotalTime + CutterRetrySeconds;
        // The next search must see that minerals are off.
        lastFound = null;
        nextSearchTime = 0.0;
    }

    private void ReleaseFetchedTank()
    {
        if (fetchedTank != null) { TargetReservations.Release(fetchedTank, character); }
        fetchedTank = null;
        fetchedTankFor = null;
    }

    /// <summary>One collected item at a time into storage, like Restock's put-away (rule 8).</summary>
    private void Unload(HumanAIController ai, Item item)
    {
        if (Destinations.FindStorage(item, character) is not ContainerSlot destination)
        {
            // Nowhere with room: vanilla's put-away is still better than keeping it.
            ai.StoreItem(item);
            haul.Remove(item);
            return;
        }
        TryAddSubObjective(ref unload,
            constructor: () => new AIObjectiveDeliver(character, objectiveManager, PriorityModifier, item, destination)
            {
                FindNewDestination = (carried, failed) => Destinations.FindStorage(carried, character, exclude: failed),
            },
            onCompleted: () => FinishUnload(item),
            // The delivery hands the item to vanilla's put-away itself if the bot still holds it.
            onAbandon: () => FinishUnload(item));
    }

    private void FinishUnload(Item item)
    {
        haul.Remove(item);
        RemoveSubObjective(ref unload);
    }

    // ---- Trip ----

    private void ActTrip(Submarine home)
    {
        bool outside = TrackOutside();

        // Checked before anything else, so a long swim to a plant still turns back in time.
        if (TurnBackReason(home, outside) is TurnBack reason)
        {
            StartReturn(reason);
            return;
        }
        if (harvest != null) { return; }
        if (FindNextTarget(home) is not Resource next)
        {
            string why = lastBlock switch
            {
                SearchBlock.TooDeep => "the rest is too deep for the suit",
                SearchBlock.Oxygen => "the tank doesn't cover anything else",
                _ => "nothing left in range",
            };
            MiningTrace.Log(character, $"turning back: {why}");
            StartReturn(TurnBack.Done);
            return;
        }
        harvestStartTime = Timing.TotalTime;
        harvestStartTank = MiningSafety.SuitTankPercentage(character);
        MiningTrace.Log(character, $"budget for {next.Item.Name}: " +
            $"{MiningTargets.ToMeters(Vector2.Distance(character.WorldPosition, next.Item.WorldPosition)):0.0} m away, " +
            $"{MiningSafety.DistanceToSubMeters(character, next.Item.WorldPosition):0.0} m from the sub, " +
            $"needs {MiningSafety.OxygenForTarget(character, character.WorldPosition, next.Item.WorldPosition, AIObjectiveHarvest.WorkSeconds(next.Kind)):0} %, " +
            $"tank {harvestStartTank:0} %");
        TryAddSubObjective(ref harvest,
            constructor: () => new AIObjectiveHarvest(character, objectiveManager, PriorityModifier, next.Item, next.Kind,
                next.Kind == ResourceKind.Mineral ? PlasmaCutter.FindCarried(character) : null),
            onCompleted: () => FinishHarvest(next.Item, collected: true),
            onAbandon: () => FinishHarvest(next.Item, collected: false));
    }

    private void FinishHarvest(Item target, bool collected)
    {
        if (harvestStartTank is float startTank && MiningSafety.SuitTankPercentage(character) is float tank)
        {
            MiningTrace.Log(character, $"{target.Name} {(collected ? "collected" : "given up")}: " +
                $"{Timing.TotalTime - harvestStartTime:0} s, tank used {startTank - tank:0.0} %");
        }
        if (!collected && harvest?.ToolFault == true)
        {
            // The cutter's fault, not the mineral's: leave minerals alone until the bot is back in to sort the cutter out.
            NoCutterForAWhile();
        }
        else if (collected)
        {
            if (!haul.Contains(target)) { haul.Add(target); }
            failedHarvests.Remove(target);
        }
        else if (harvest?.Blameless != true)
        {
            int failures = failedHarvests.GetValueOrDefault(target);
            failedHarvests[target] = failures + 1;
            ignoredUntil[target] = Timing.TotalTime + IgnoreSeconds * (1 << Math.Min(failures, MaxIgnoreDoublings));
        }
        // Search again right away: the cached answer was this target, and the throttle would otherwise report "nothing"
        // until the next search is due, ending the trip early.
        lastFound = null;
        nextSearchTime = 0.0;
        RemoveSubObjective(ref harvest);
    }

    private enum TurnBack { Done, Unsafe }

    /// <summary>
    /// Whether the bot is outside; notes when it left the sub on this trip, for the time limit and the drain measure.
    /// Called every update of a trip, also during the harvest that swims out (the first one starts inside), so the
    /// time limit counts from leaving the sub, not from the end of the first harvest.
    /// </summary>
    private bool TrackOutside()
    {
        bool outside = IsOutside();
        if (outside && outsideSince == null)
        {
            outsideSince = Timing.TotalTime;
            outsideTank = MiningSafety.SuitTankPercentage(character);
        }
        return outside;
    }

    private TurnBack? TurnBackReason(Submarine home, bool outside)
    {
        if (outside && MiningSafety.UnsafeReason(character) is string unsafeReason) { return Trace(TurnBack.Unsafe, unsafeReason); }
        if (!IsSubStopped(home)) { return Trace(TurnBack.Done, "the sub is moving"); }
        if (!HasRoomForMore()) { return Trace(TurnBack.Done, "inventory full"); }
        if (outsideSince is double since && Timing.TotalTime - since > ModSettings.Mine.MaxTripTime.Value) { return Trace(TurnBack.Done, "time limit"); }
        if (IsAutonomous && !MineOrder.Idle.MayWork(character)) { return Trace(TurnBack.Done, "idle mining no longer allowed"); }
        if (IsAutonomous && objectiveManager.HasOrders()) { return Trace(TurnBack.Done, "the bot got an order"); }
        return null;
    }

    private TurnBack Trace(TurnBack reason, string why)
    {
        MiningTrace.Log(character, $"turning back: {why}");
        return reason;
    }

    private void StartReturn(TurnBack reason)
    {
        ReleaseHarvest();
        MeasureDrain();
        if (reason == TurnBack.Unsafe) { nextTripTime = Timing.TotalTime + UnsafeTripCooldownSeconds; }
        // Back from a normal trip, the bot likely heads out again: keep the suit on.
        preparing = reason == TurnBack.Done;
        State = MiningState.Return;
        returnFailures = 0;
        failedHulls.Clear();
    }

    /// <summary>Reports how fast the suit's tank drained outside, so the oxygen budget uses the real number.</summary>
    private void MeasureDrain()
    {
        if (outsideSince is not double since || outsideTank is not float start || MiningSafety.SuitTankPercentage(character) is not float now) { return; }
        double seconds = Timing.TotalTime - since;
        // A rising tank means it was swapped; nothing to learn from that.
        if (seconds < MinDrainSampleSeconds || now > start) { return; }
        float drain = (float)((start - now) / seconds);
        MiningSafety.ReportDrain(character, drain);
        MiningTrace.Log(character, $"trip: {seconds:0} s outside, tank {start:0} -> {now:0} %, drain {drain:0.00} %/s");
    }

    // ---- Return ----

    private void ActReturn(Submarine home)
    {
        if (IsInside(home))
        {
            RemoveSubObjective(ref returnTrip);
            State = MiningState.Inside;
            outsideSince = null;
            outsideTank = null;
            return;
        }
        // Gave up swimming back: FindSafety (no longer held off) brings the bot in; just wait for it.
        if (returnFailures >= MaxReturnFailures || returnTrip != null || Timing.TotalTime < nextReturnTime) { return; }
        if (ReturnHull(home) is not Hull hull)
        {
            returnFailures = MaxReturnFailures;
            return;
        }
        TryAddSubObjective(ref returnTrip,
            constructor: () => new AIObjectiveGoTo(hull, character, objectiveManager, repeat: false, getDivingGearIfNeeded: true)
            {
                AllowGoingOutside = true,
                SpeakIfFails = false,
            },
            // Reached the hull: the next update checks whether the bot is really inside.
            onCompleted: () => FinishReturnTrip(hull, failed: false),
            onAbandon: () => FinishReturnTrip(hull, failed: true));
    }

    private void FinishReturnTrip(Hull hull, bool failed)
    {
        RemoveSubObjective(ref returnTrip);
        nextReturnTime = Timing.TotalTime + ReturnRetrySeconds;
        if (failed)
        {
            failedHulls.Add(hull);
            returnFailures++;
        }
    }

    /// <summary>
    /// The hull of the home sub's nearest waypoint: a hull with a waypoint is one the bots can walk in (ballast tanks and
    /// other closed-off rooms usually have none).
    /// </summary>
    public static Hull? ReturnHull(Character character, Submarine home, ICollection<Hull>? exclude = null)
    {
        return WayPoint.WayPointList
            .Where(waypoint => waypoint.Submarine == home && waypoint.CurrentHull is Hull hull && exclude?.Contains(hull) != true)
            .MinBy(waypoint => Vector2.DistanceSquared(waypoint.WorldPosition, character.WorldPosition))
            ?.CurrentHull;
    }

    private Hull? ReturnHull(Submarine home) => ReturnHull(character, home, failedHulls);

    // ---- Helpers ----

    /// <summary>
    /// The best resource the bot may collect, within range of the sub (rule 6): not too deep for the suit, covered by
    /// the tank, and the nearest to the bot, with those near another bot's claim counted farther away so bots spread
    /// over different clusters. Searched every few seconds.
    /// </summary>
    private Resource? FindNextTarget(Submarine home)
    {
        // Between searches the last answer stands; a found target is re-checked, since the bot may have just picked it.
        if (Timing.TotalTime < nextSearchTime && (lastFound is not Resource last || IsStillAvailable(last))) { return lastFound; }
        nextSearchTime = Timing.TotalTime + SearchIntervalSeconds;

        foreach (var expired in ignoredUntil.Where(entry => entry.Value < Timing.TotalTime || entry.Key.Removed).Select(entry => entry.Key).ToList())
        {
            ignoredUntil.Remove(expired);
        }
        List<Resource> candidates = MiningTargets.Find(home.WorldPosition, ModSettings.Mine.RangeMeters.Value, Option, character)
            // Minerals only while the cutter can fire.
            .Where(resource => !ignoredUntil.ContainsKey(resource.Item) && CanCollect(resource.Kind))
            .ToList();
        List<Resource> shallow = candidates.Where(resource => !MiningSafety.IsTooDeep(character, resource.Item)).ToList();
        List<Resource> found = shallow.Where(IsAffordable).ToList();
        lastBlock = found.Count > 0 || candidates.Count == 0 ? SearchBlock.None
            : shallow.Count == 0 ? SearchBlock.TooDeep
            : SearchBlock.Oxygen;
        if (lastBlock != SearchBlock.None)
        {
            MiningTrace.Log(character, $"{candidates.Count} in range, {candidates.Count - shallow.Count} too deep, {shallow.Count - found.Count} beyond the tank");
        }
        lastFound = found.Count == 0 ? null : found.MinBy(Score);
        return lastFound;
    }

    /// <summary>Distance to the bot (one cluster after another), plus a penalty near other bots' claims.</summary>
    private float Score(Resource resource)
    {
        float distance = Vector2.Distance(resource.Item.WorldPosition, character.WorldPosition);
        return TargetReservations.IsNearOtherClaim(resource.Item, character, ClusterRadius) ? distance + ClusterPenalty : distance;
    }

    private bool IsAffordable(Resource resource)
    {
        return MiningSafety.CanAffordTarget(character, character.WorldPosition, resource.Item.WorldPosition, AIObjectiveHarvest.WorkSeconds(resource.Kind));
    }

    private bool IsStillAvailable(Resource resource)
    {
        return MiningTargets.IsAttachedResource(resource.Item, out _)
            && !ignoredUntil.ContainsKey(resource.Item)
            && CanCollect(resource.Kind)
            && !TargetReservations.IsReservedByOther(resource.Item, character)
            && !MiningSafety.IsTooDeep(character, resource.Item)
            && IsAffordable(resource);
    }

    /// <summary>Plants always; minerals only with a cutter that can fire, and not while the cutter is on a time-out.</summary>
    private bool CanCollect(ResourceKind kind)
    {
        return kind == ResourceKind.Plant
            || (Timing.TotalTime >= nextCutterTime && PlasmaCutter.IsReady(PlasmaCutter.FindCarried(character)));
    }

    private bool HasRoomForMore()
    {
        // Any free general slot; plants are small items.
        for (int i = 0; i < character.Inventory.Capacity; i++)
        {
            if (character.Inventory.SlotTypes[i] == InvSlotType.Any && character.Inventory.GetItemAt(i) == null) { return true; }
        }
        return false;
    }

    public static bool IsSubStopped(Submarine home) => home.Velocity.Length() <= MaxSubSpeed;

    private bool IsOutside() => character.CurrentHull == null;

    private bool IsInside(Submarine home)
    {
        return character.CurrentHull != null && character.Submarine is Submarine sub && (sub == home || sub.IsConnectedTo(home));
    }

    /// <summary>Says a line at most once a minute; checked here first so waiting doesn't look up texts every update.</summary>
    private void Say(string textTag, params (string Variable, string Value)[] variables)
    {
        // Idle bots stay silent.
        if (IsAutonomous) { return; }
        if (lastSpoken.TryGetValue(textTag, out double last) && Timing.TotalTime - last < SpeechIntervalSeconds) { return; }
        lastSpoken[textTag] = Timing.TotalTime;
        string text = TextManager.Get(textTag).Value;
        foreach (var (variable, value) in variables) { text = text.Replace(variable, value); }
        character.Speak(text, identifier: textTag.ToIdentifier(), minDurationBetweenSimilar: (float)SpeechIntervalSeconds);
    }

    /// <summary>Stops the current harvest and frees its target for other bots.</summary>
    private void ReleaseHarvest()
    {
        if (harvest == null) { return; }
        harvest.Stop();
        RemoveSubObjective(ref harvest);
    }

    /// <summary>
    /// Another objective took over for a moment (a fight, FindSafety, a rescue): put the cutter away and stop steering.
    /// The claim stays, so the bot carries on with the same resource.
    /// </summary>
    public override void OnDeselected()
    {
        base.OnDeselected();
        harvest?.Pause();
    }

    /// <summary>
    /// The order was dismissed (<see cref="OrderWatcher"/>): drop every step and claim, keep the cutter in a pocket.
    /// The haul and the cutter are then put away by <see cref="AIObjectivePutAway"/>.
    /// </summary>
    public IReadOnlyCollection<Item> OnDismissed()
    {
        dismissed = true;
        // The harvest's target may be in the bot's hands already without being booked as haul (that happens when the
        // harvest step completes, an update later), or vanilla's timed pick may still be running and deliver it after
        // this: either way it is this order's haul, and without this the bot would keep it in a pocket for good.
        if (harvest?.Target is Item target && !target.Removed)
        {
            if (character.HasItem(target))
            {
                if (!haul.Contains(target)) { haul.Add(target); }
            }
            else if (character.PickingItem == target)
            {
                OrderWatcher.ExpectLate(character, target, GetType());
            }
        }
        ReleaseHarvest();
        ReleaseFetchedTank();
        foreach (AIObjective step in SubObjectives.ToList())
        {
            AIObjective removed = step;
            RemoveSubObjective(ref removed);
        }
        harvest = null;
        returnTrip = null;
        unload = null;
        getCutter = null;
        getTank = null;
        suitUp = null;
        preparing = false;
        haul.RemoveAll(item => item.Removed || !character.HasItem(item));

        var items = new List<Item>(haul);
        if (FetchedCutter is Item cutter && !cutter.Removed && character.HasItem(cutter)) { items.Add(cutter); }
        MiningTrace.Log(character, $"{(idle ? "idle entry dropped" : "order dismissed")}: {haul.Count} item(s) to put away{(items.Count > haul.Count ? " and the cutter" : "")}");
        return items;
    }

    /// <summary>
    /// Takes over what a dismissed Mine Nearby order left: its cutter is used (and put back when this order ends),
    /// the rest is unloaded as haul.
    /// </summary>
    public void Adopt(IReadOnlyCollection<Item> items)
    {
        MiningTrace.Log(character, $"took over {items.Count} item(s) from a dismissed order");
        foreach (Item cutter in items.Where(PlasmaCutter.IsCutter)) { AdoptCutter(cutter); }
        AdoptHaul(items.Where(item => !PlasmaCutter.IsCutter(item)));
    }

    /// <summary>Takes over another (dismissed) order's haul, so this one unloads it.</summary>
    private void AdoptHaul(IEnumerable<Item> items)
    {
        foreach (Item item in items)
        {
            if (!item.Removed && character.HasItem(item) && !haul.Contains(item)) { haul.Add(item); }
        }
    }

    /// <summary>Takes over the cutter a dismissed order fetched, so it is put back when this one ends.</summary>
    private void AdoptCutter(Item cutter) => FetchedCutter ??= cutter;

    protected override void OnAbandon()
    {
        base.OnAbandon();
        ReleaseHarvest();
        ReleaseFetchedTank();
    }

    public override void Reset()
    {
        // Base clears the subobjectives; the harvest's claim and the cutter in hand have to go with it.
        harvest?.Stop();
        ReleaseFetchedTank();
        base.Reset();
        // The state and the haul stay: a reset mustn't forget a bot outside or what's in its inventory.
        harvest = null;
        returnTrip = null;
        unload = null;
        getCutter = null;
        getTank = null;
        suitUp = null;
    }

    /// <summary>Forgets what all orders share (round end, unload).</summary>
    public static void ClearShared() => lastTripStart.Clear();
}
