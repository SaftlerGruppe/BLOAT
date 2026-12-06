using Barotrauma;
using CrewExpanded.Core;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Mine;

/// <summary>
/// The Mine Nearby order (docs/MINE_NEARBY.md, 4.4): unload inside, trip outside, return, repeated.
/// </summary>
/// <remarks>
/// <list type="number">
/// <item><b>Inside:</b> unload what the last trip collected into storage. Then, while the sub is stopped, the bot is fit
/// to go (<see cref="MiningSafety.MayStartTrip"/>) and something is in range, start a trip; otherwise wait and say why.</item>
/// <item><b>Trip:</b> collect the nearest unclaimed resource (<see cref="AIObjectiveHarvest"/>), one after another. Turn
/// back when the inventory is full, nothing is left in range, the time limit is up, the sub moves or the bot isn't safe
/// (<see cref="MiningSafety.IsSafeOutside"/>). These are checked every update, also halfway to a plant.</item>
/// <item><b>Return:</b> swim back into the sub (<see cref="AIObjectiveGoTo"/> with <c>AllowGoingOutside</c>, MQ11). If
/// that fails twice, FindSafety is let through to bring the bot in (the MQ11 fallback).</item>
/// </list>
/// <para>
/// M6 collects plants only; minerals (and the plasma cutter) follow in M7.
/// </para>
/// </remarks>
public sealed class AIObjectiveMineNearby : AIObjective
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

    /// <summary>Keeps the suit on for the whole trip, including the way back.</summary>
    public override bool KeepDivingGearOn => State != MiningState.Inside;

    /// <summary>Above this speed (m/s) the sub counts as moving (MQ9).</summary>
    public const float MaxSubSpeed = 0.5f;

    /// <summary>How long an unreachable resource is left alone the first time; doubles with each further failure.</summary>
    private const double IgnoreSeconds = 60.0;
    private const int MaxIgnoreDoublings = 4;
    private const double SearchIntervalSeconds = 5.0;
    /// <summary>How long the bot waits inside after a trip it had to cut short for its own safety.</summary>
    private const double UnsafeTripCooldownSeconds = 30.0;
    private const double ReturnRetrySeconds = 3.0;
    /// <summary>After this many failed swims back, FindSafety takes over (MQ11).</summary>
    private const int MaxReturnFailures = 2;
    private const double SpeechIntervalSeconds = 60.0;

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
    private readonly List<Item> haul = new();
    private readonly Dictionary<Item, double> ignoredUntil = new();
    private readonly Dictionary<Item, int> failedHarvests = new();
    private readonly HashSet<Hull> failedHulls = new();
    private readonly Dictionary<string, double> lastSpoken = new();

    private AIObjectiveHarvest? harvest;
    private AIObjectiveGoTo? returnTrip;
    private AIObjectiveDeliver? unload;
    /// <summary>When the bot left the sub on the current trip; null until it's outside.</summary>
    private double? outsideSince;
    private double nextSearchTime;
    private double nextTripTime;
    private double nextReturnTime;
    private int returnFailures;
    private Resource? lastFound;

    public AIObjectiveMineNearby(Character character, AIObjectiveManager objectiveManager, Identifier option, float priorityModifier)
        // No option (e.g. an order from an old save) means everything.
        : base(character, objectiveManager, priorityModifier, option == Identifier.Empty ? MineOrder.Options.All : option)
    {
        ObjectiveTracker.Track(objectiveManager, character);
        // Failed steps are handled in their callbacks; the order itself never gives up.
        AbandonWhenCannotCompleteSubObjectives = false;
        // Given (or reloaded) while outside: get back in first.
        State = character.CurrentHull == null ? MiningState.Return : MiningState.Inside;
    }

    /// <summary>Like vanilla's looping orders it never completes on its own; it stays until dismissed.</summary>
    public override bool CanBeCompleted => !Abandon;

    protected override bool CheckObjectiveState() => false;

    protected override void Act(float deltaTime)
    {
        if (character.AIController is not HumanAIController ai || MiningTargets.HomeSub(character) is not Submarine home)
        {
            return;
        }
        // A step that left the list without its callback (e.g. removed by vanilla) counts as over.
        if (harvest != null && !SubObjectives.Contains(harvest)) { ReleaseHarvest(); }
        if (returnTrip != null && !SubObjectives.Contains(returnTrip)) { returnTrip = null; }
        if (unload != null && !SubObjectives.Contains(unload)) { unload = null; }
        haul.RemoveAll(item => item.Removed || !character.HasItem(item));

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
        if (unload != null) { return; }
        if (haul.FirstOrDefault() is Item item)
        {
            Unload(ai, item);
            return;
        }
        if (Timing.TotalTime < nextTripTime) { return; }
        if (!IsSubStopped(home))
        {
            Say("bloat_crewexpanded_mine_waitingforstop");
            return;
        }
        if (!MiningSafety.MayStartTrip(character))
        {
            Say("bloat_crewexpanded_mine_notfit");
            return;
        }
        if (FindNextTarget(home) is null)
        {
            Say("bloat_crewexpanded_mine_nothingnearby", ("[range]", $"{ModSettings.MiningRangeMeters:0}"));
            return;
        }
        if (!HasRoomForMore())
        {
            Say("bloat_crewexpanded_mine_inventoryfull");
            return;
        }
        State = MiningState.Trip;
        outsideSince = null;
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
        bool outside = IsOutside();
        if (outside) { outsideSince ??= Timing.TotalTime; }

        // Checked before anything else, so a long swim to a plant still turns back in time.
        if (TurnBackReason(home, outside) is TurnBack reason)
        {
            StartReturn(reason);
            return;
        }
        if (harvest != null) { return; }
        if (FindNextTarget(home) is not Resource next)
        {
            MiningTrace.Log(character, "turning back: nothing left in range");
            StartReturn(TurnBack.Done);
            return;
        }
        TryAddSubObjective(ref harvest,
            constructor: () => new AIObjectiveHarvest(character, objectiveManager, PriorityModifier, next.Item, next.Kind),
            onCompleted: () => FinishHarvest(next.Item, collected: true),
            onAbandon: () => FinishHarvest(next.Item, collected: false));
    }

    private void FinishHarvest(Item target, bool collected)
    {
        if (collected)
        {
            if (!haul.Contains(target)) { haul.Add(target); }
            failedHarvests.Remove(target);
        }
        else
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

    private TurnBack? TurnBackReason(Submarine home, bool outside)
    {
        if (outside && !MiningSafety.IsSafeOutside(character)) { return Trace(TurnBack.Unsafe, "not safe outside"); }
        if (!IsSubStopped(home)) { return Trace(TurnBack.Done, "the sub is moving"); }
        if (!HasRoomForMore()) { return Trace(TurnBack.Done, "inventory full"); }
        if (outsideSince is double since && Timing.TotalTime - since > ModSettings.MiningMaxTripTime) { return Trace(TurnBack.Done, "time limit"); }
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
        if (reason == TurnBack.Unsafe) { nextTripTime = Timing.TotalTime + UnsafeTripCooldownSeconds; }
        State = MiningState.Return;
        returnFailures = 0;
        failedHulls.Clear();
    }

    // ---- Return ----

    private void ActReturn(Submarine home)
    {
        if (IsInside(home))
        {
            RemoveSubObjective(ref returnTrip);
            State = MiningState.Inside;
            outsideSince = null;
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
    private Hull? ReturnHull(Submarine home)
    {
        return WayPoint.WayPointList
            .Where(waypoint => waypoint.Submarine == home && waypoint.CurrentHull is Hull hull && !failedHulls.Contains(hull))
            .MinBy(waypoint => Vector2.DistanceSquared(waypoint.WorldPosition, character.WorldPosition))
            ?.CurrentHull;
    }

    // ---- Helpers ----

    /// <summary>The nearest resource the bot may collect, within range of the sub (rule 6). Searched every few seconds.</summary>
    private Resource? FindNextTarget(Submarine home)
    {
        // Between searches the last answer stands; a found target is re-checked, since the bot may have just picked it.
        if (Timing.TotalTime < nextSearchTime && (lastFound is not Resource last || IsStillAvailable(last))) { return lastFound; }
        nextSearchTime = Timing.TotalTime + SearchIntervalSeconds;

        foreach (var expired in ignoredUntil.Where(entry => entry.Value < Timing.TotalTime || entry.Key.Removed).Select(entry => entry.Key).ToList())
        {
            ignoredUntil.Remove(expired);
        }
        List<Resource> found = MiningTargets.Find(home.WorldPosition, ModSettings.MiningRangeMeters, Option, character)
            // M6: plants only; minerals need the plasma cutter (M7).
            .Where(resource => resource.Kind == ResourceKind.Plant && !ignoredUntil.ContainsKey(resource.Item))
            .ToList();
        // Nearest to the bot, not to the sub: one cluster after another.
        lastFound = found.Count == 0 ? null
            : found.MinBy(resource => Vector2.DistanceSquared(resource.Item.WorldPosition, character.WorldPosition));
        return lastFound;
    }

    private bool IsStillAvailable(Resource resource)
    {
        return MiningTargets.IsAttachedResource(resource.Item, out _)
            && !ignoredUntil.ContainsKey(resource.Item)
            && !TargetReservations.IsReservedByOther(resource.Item, character);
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
        TargetReservations.Release(harvest.Target, character);
        RemoveSubObjective(ref harvest);
    }

    protected override void OnAbandon()
    {
        base.OnAbandon();
        ReleaseHarvest();
    }

    public override void Reset()
    {
        // Base clears the subobjectives; the reservation has to go with the harvest.
        if (harvest != null) { TargetReservations.Release(harvest.Target, character); }
        base.Reset();
        // The state and the haul stay: a reset mustn't forget a bot outside or the plants in its inventory.
        harvest = null;
        returnTrip = null;
        unload = null;
    }
}
