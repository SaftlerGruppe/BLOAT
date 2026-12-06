using Barotrauma;
using CrewExpanded.Core;

namespace CrewExpanded.Orders.Mine;

/// <summary>
/// After a Mine Nearby order is dismissed: puts what the bot collected, and the cutter the order fetched, into storage,
/// one item at a time (<see cref="MiningWatcher"/> keeps the list).
/// </summary>
/// <remarks>
/// Waits while the bot is outside or in another sub: vanilla's FindSafety brings a bot outside back in once the order is
/// gone, and nothing is dropped outside. Inside the home sub it ranks below orders and emergencies, above idling.
/// </remarks>
public sealed class AIObjectiveMinePutAway : AIObjective
{
    public override Identifier Identifier { get; set; } = "bloat_crewexpanded_mineputaway".ToIdentifier();

    /// <summary>Kept while the bot is still outside; it only acts once back in.</summary>
    protected override bool AllowOutsideSubmarine => true;

    /// <summary>Below orders and emergencies, above vanilla's idle chores.</summary>
    private const float ActivePriority = AIObjectiveManager.RunPriority - 5.0f;

    private AIObjectiveDeliver? deliver;

    public AIObjectiveMinePutAway(Character character, AIObjectiveManager objectiveManager)
        : base(character, objectiveManager, priorityModifier: 1.0f)
    {
        ObjectiveTracker.Track(objectiveManager, character);
        // A failed delivery is handled in its callback (the item goes to vanilla's put-away); carry on with the rest.
        AbandonWhenCannotCompleteSubObjectives = false;
    }

    protected override bool CheckObjectiveState() => MiningWatcher.PendingItems(character).Count == 0;

    protected override float GetPriority()
    {
        bool inHome = character.CurrentHull != null && MiningTargets.HomeSub(character) is Submarine home
            && character.Submarine is Submarine sub && (sub == home || sub.IsConnectedTo(home));
        Priority = inHome ? ActivePriority : 0.0f;
        return Priority;
    }

    protected override void Act(float deltaTime)
    {
        if (deliver != null && !SubObjectives.Contains(deliver)) { deliver = null; }
        if (deliver != null || character.AIController is not HumanAIController ai) { return; }
        if (MiningWatcher.PendingItems(character).FirstOrDefault() is not Item item)
        {
            IsCompleted = true;
            return;
        }
        if (Destinations.FindStorage(item, character) is not ContainerSlot destination)
        {
            // Nowhere with room: vanilla's put-away is still better than keeping it.
            ai.StoreItem(item);
            MiningWatcher.Done(character, item);
            return;
        }
        TryAddSubObjective(ref deliver,
            constructor: () => new AIObjectiveDeliver(character, objectiveManager, PriorityModifier, item, destination)
            {
                FindNewDestination = (carried, failed) => Destinations.FindStorage(carried, character, exclude: failed),
            },
            onCompleted: () => Finish(item),
            // The delivery hands the item to vanilla's put-away itself if the bot still holds it.
            onAbandon: () => Finish(item));
    }

    private void Finish(Item item)
    {
        MiningWatcher.Done(character, item);
        RemoveSubObjective(ref deliver);
    }

    public override void Reset()
    {
        base.Reset();
        deliver = null;
    }
}
