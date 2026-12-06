using Barotrauma;
using CrewExpanded.Core;

namespace CrewExpanded.Orders.Restock;

/// <summary>
/// Puts a fuller tank or cell into one piece of stored gear (plan G1/G2), then carries the old one to a refiller,
/// charger or storage with room for it.
/// </summary>
/// <remarks>
/// <para>
/// Both steps are the mod's own deliveries (<see cref="AIObjectiveDeliver"/>):
/// </para>
/// <list type="number">
/// <item>The fuller tank or cell goes into the gear's slot; on arrival the bot takes the old one into its inventory.
/// If the gear can't take it anymore (someone picked it up, it was refilled meanwhile), the new one goes to a
/// refiller or storage instead.</item>
/// <item>Each old tank or cell goes to a refiller or charger with a free slot, else to storage.</item>
/// </list>
/// <para>
/// Vanilla's contain and put-away objectives are not used: they dropped old tanks in front of shelves that had filled
/// up meanwhile, and took tanks out of other stored suits.
/// </para>
/// </remarks>
public sealed class AIObjectiveSwapSupply : AIObjective
{
    public override Identifier Identifier { get; set; } = "bloat_crewexpanded_swapsupply".ToIdentifier();
    protected override bool RequireOneHandAvailable => true;
    /// <summary>The restock order may run while the bot stands in a friendly outpost (plan Q10).</summary>
    protected override bool AllowInFriendlySubs => true;

    private readonly GearRestock gear;
    private readonly Item target;
    private readonly bool isOrder;

    /// <summary>Old tanks or cells taken out of the target that still have to be put away.</summary>
    private readonly List<Item> removedItems = new();

    private AIObjectiveDeliver? swapObjective;
    private AIObjectiveDeliver? putAwayObjective;
    private bool swapped;

    public AIObjectiveSwapSupply(Character character, AIObjectiveManager objectiveManager, float priorityModifier,
        GearRestock gear, Item target, bool isOrder)
        : base(character, objectiveManager, priorityModifier)
    {
        this.gear = gear;
        this.target = target;
        this.isOrder = isOrder;
        // A failed delivery is handled in its callbacks (the old items still get put away).
        AbandonWhenCannotCompleteSubObjectives = false;
    }

    /// <summary>
    /// The bot carries something for this target (the new tank or cell, or an old one); the loop must keep this
    /// objective alive even when the target itself no longer needs work.
    /// </summary>
    public bool IsInProgress => !IsCompleted && !Abandon && (swapped || swapObjective is { IsCarrying: true });

    protected override bool CheckObjectiveState() => IsCompleted;

    protected override void Act(float deltaTime)
    {
        if (!swapped)
        {
            Swap();
        }
        else
        {
            PutAway();
        }
    }

    /// <summary>Step 1: the fuller tank or cell goes in, the old one comes out.</summary>
    private void Swap()
    {
        if (swapObjective == null && gear.GetSupplySlot(target) is not ContainerSlot)
        {
            Abandon = true;
            return;
        }
        TryAddSubObjective(ref swapObjective,
            constructor: () => new AIObjectiveDeliver(character, objectiveManager, PriorityModifier,
                chooseItem: () => gear.FindBestSupply(target, character),
                destination: gear.GetSupplySlot(target)!,
                // The loop reserves the gear itself.
                destinationReservedByCaller: true)
            {
                AllowFindDivingGear = isOrder,
                // Only the old tank or cell, never e.g. a welding fuel tank someone put into a suit.
                Replace = old => old.HasTag(gear.SupplyTag) && old.ConditionPercentage < GearRestock.ReplacementPercentage,
                // The gear can't take it anymore: keep the fresh one where it's useful.
                FindNewDestination = (item, failed) => Destinations.FindRefillerOrStorage(item, character, gear.RefillerTag, exclude: failed),
            },
            onCompleted: () =>
            {
                swapped = true;
                if (swapObjective != null)
                {
                    removedItems.AddRange(swapObjective.RemovedItems.Where(item => !item.Removed));
                    RemoveSubObjective(ref swapObjective);
                }
            },
            onAbandon: () =>
            {
                // The delivery stores what it carries itself; old items already taken out still need a place.
                if (swapObjective != null) { removedItems.AddRange(swapObjective.RemovedItems.Where(item => !item.Removed)); }
                swapped = true;
                if (removedItems.Count == 0) { Abandon = true; }
            });
    }

    /// <summary>Step 2: each old tank or cell goes to a refiller or charger with room, else to storage.</summary>
    private void PutAway()
    {
        if (putAwayObjective != null) { return; }

        // Gone, or someone else has it now.
        removedItems.RemoveAll(item => item.Removed || (ItemQueries.IsHeldByCharacter(item) && !character.HasItem(item)));
        Item? item = removedItems.FirstOrDefault();
        if (item == null)
        {
            IsCompleted = true;
            return;
        }

        ContainerSlot? destination = Destinations.FindRefillerOrStorage(item, character, gear.RefillerTag);
        if (destination == null)
        {
            // Nowhere with room: vanilla's put-away is still better than keeping it.
            StoreWithVanilla(item);
            removedItems.Remove(item);
            return;
        }
        TryAddSubObjective(ref putAwayObjective,
            constructor: () => new AIObjectiveDeliver(character, objectiveManager, PriorityModifier, item, destination)
            {
                AllowFindDivingGear = isOrder,
                FindNewDestination = (carried, failed) => Destinations.FindRefillerOrStorage(carried, character, gear.RefillerTag, exclude: failed),
            },
            onCompleted: () => FinishPutAway(item),
            // The delivery has already handed the item to vanilla's put-away if the bot still held it.
            onAbandon: () => FinishPutAway(item));
    }

    private void FinishPutAway(Item item)
    {
        removedItems.Remove(item);
        if (putAwayObjective != null) { RemoveSubObjective(ref putAwayObjective); }
    }

    private void StoreWithVanilla(Item item)
    {
        if (!item.Removed && character.AIController is HumanAIController ai) { ai.StoreItem(item); }
    }

    protected override void OnAbandon()
    {
        base.OnAbandon();
        // Don't leave old tanks or cells in the bot's inventory or on the floor.
        foreach (Item item in removedItems.Where(item => !item.Removed && !(ItemQueries.IsHeldByCharacter(item) && !character.HasItem(item))))
        {
            StoreWithVanilla(item);
        }
        removedItems.Clear();
    }

    public override void Reset()
    {
        base.Reset();
        // Keeps 'swapped' and the removed items: a reset mustn't forget the old tank in the bot's inventory. The
        // deliveries work out their step from the world, so recreating them is harmless.
        swapObjective = null;
        putAwayObjective = null;
    }

    public override string ToString() => $"{base.ToString()} ({target.Name})";
}
