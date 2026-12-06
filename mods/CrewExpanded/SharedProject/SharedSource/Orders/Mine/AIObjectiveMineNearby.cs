using Barotrauma;
using CrewExpanded.Core;

namespace CrewExpanded.Orders.Mine;

/// <summary>
/// The Mine Nearby order (docs/MINE_NEARBY.md, 4.4): prepare inside, trip outside, return, unload, repeated.
/// </summary>
/// <remarks>
/// M5: the objective exists, is tracked for cleanup and exposes its state to <see cref="FindSafetyPatch"/>, but
/// doesn't act yet. Trips follow in M6 (plants) and M7 (minerals).
/// </remarks>
public sealed class AIObjectiveMineNearby : AIObjective
{
    public enum MiningState
    {
        /// <summary>Inside the sub: preparing, unloading or waiting for something to collect.</summary>
        Inside,
        /// <summary>Outside, collecting.</summary>
        Trip,
        /// <summary>Outside, on the way back.</summary>
        Return,
    }

    public override Identifier Identifier { get; set; } = MineOrder.ObjectiveIdentifier;

    /// <summary>Otherwise vanilla abandons the objective the moment the bot leaves the airlock (AIObjective.IsAllowed).</summary>
    protected override bool AllowOutsideSubmarine => true;

    /// <summary>Keeps the suit on for the whole trip, including the way back.</summary>
    public override bool KeepDivingGearOn => State != MiningState.Inside;

    public MiningState State { get; private set; } = MiningState.Inside;

    /// <summary>The bot is on a trip; <see cref="FindSafetyPatch"/> lets it stay outside while it's safe.</summary>
    public bool KeepsBotOutside => State != MiningState.Inside;

    public AIObjectiveMineNearby(Character character, AIObjectiveManager objectiveManager, Identifier option, float priorityModifier)
        // No option (e.g. an order from an old save) means everything.
        : base(character, objectiveManager, priorityModifier, option == Identifier.Empty ? MineOrder.Options.All : option)
    {
        ObjectiveTracker.Track(objectiveManager, character);
    }

    /// <summary>Like vanilla's looping orders it never completes on its own; it stays until dismissed.</summary>
    public override bool CanBeCompleted => !Abandon;

    protected override bool CheckObjectiveState() => false;

    protected override void Act(float deltaTime)
    {
        // M6/M7: trips outside.
    }
}
