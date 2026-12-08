using Barotrauma;
using CrewExpanded.Core;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Loot;

/// <summary>
/// Loots one item off a dead enemy (docs/LOOT_BODIES.md 4.3): claim a destination, walk to the body, take the item,
/// put it away. The item is only ever taken with a claimed destination (rule 3: never the floor).
/// </summary>
/// <remarks>
/// Built by <see cref="LootWork"/> for its loop (the Cleanup Items order or the idle entry) once it has found a
/// destination, so a target with nowhere to go never becomes an objective. Its priority is shaped like vanilla's
/// <c>AIObjectiveCleanupItem</c>, including the bonus while carrying, so the loop doesn't switch away mid-carry.
/// </remarks>
public sealed class AIObjectiveLootItem : AIObjective
{
    public override Identifier Identifier { get; set; } = "bloat_crewexpanded_lootitem".ToIdentifier();
    public override bool KeepDivingGearOn => true;
    public override bool AllowAutomaticItemUnequipping => false;
    public override bool AllowMultipleInstances => true;
    public override bool IsDuplicate<T>(T otherObjective) => otherObjective is AIObjectiveLootItem other && other.Item == Item;

    public Item Item { get; }

    private readonly ContainerSlot destination;
    private AIObjectiveDeliver? deliver;

    /// <summary>The bot holds the item and must not be pulled away before it's stored.</summary>
    public bool IsCarrying => !IsCompleted && !Abandon && !Item.Removed && character.HasItem(Item);

    private readonly LootWork work;

    public AIObjectiveLootItem(Character character, AIObjectiveManager objectiveManager, LootWork work, Item item, ContainerSlot destination, float priorityModifier)
        : base(character, objectiveManager, priorityModifier)
    {
        ObjectiveTracker.Track(objectiveManager, character);
        this.work = work;
        Item = item;
        this.destination = destination;
    }

    protected override bool CheckObjectiveState() => IsCompleted;

    protected override float GetPriority()
    {
        if (!IsAllowed)
        {
            HandleDisallowed();
            return Priority;
        }
        // As vanilla's AIObjectiveCleanupItem: nearer is more urgent, and carrying beats starting something new.
        float distanceFactor = 0.9f;
        if (Item.CurrentHull != character.CurrentHull)
        {
            distanceFactor = GetDistanceFactor(Item.WorldPosition, verticalDistanceMultiplier: 5, maxDistance: 5000,
                factorAtMinDistance: 0.9f, factorAtMaxDistance: 0);
        }
        bool carrying = character.HasItem(Item);
        float carryingBonus = carrying ? 100 - MaxDevotion : 0;
        float devotion = (CumulatedDevotion + carryingBonus) / 100;
        float max = AIObjectiveManager.LowestOrderPriority - (carrying ? 2 : 3);
        Priority = MathHelper.Lerp(0, max, MathHelper.Clamp(devotion + (distanceFactor * PriorityModifier), 0, 1));
        return Priority;
    }

    public override void Update(float deltaTime)
    {
        base.Update(deltaTime);
        // The destination is claimed before the item is taken (L7): while walking to the body too, not only once the
        // bot carries it. Only while this is what the bot actually does, so a distracted bot's claim runs out.
        if (deliver == null || IsCompleted || Abandon || Item.Removed || !IsInActiveChain()) { return; }
        if (!character.HasItem(Item) && deliver.Destination is ContainerSlot target)
        {
            TargetReservations.TryClaimSpace(target.Item, character, Math.Max(target.FreeSlotsFor(Item), 1));
        }
    }

    protected override void Act(float deltaTime)
    {
        if (deliver != null && !SubObjectives.Contains(deliver)) { deliver = null; }
        if (deliver != null) { return; }
        if (Item.Removed)
        {
            Abandon = true;
            return;
        }
        if (!character.HasItem(Item))
        {
            // Reserved before anything is logged or claimed: two bots may have picked the same item in the same
            // moment; the second quietly leaves it (and retries later, by when it's gone).
            if (!LootTargets.IsLootableItem(Item, character)
                || !TargetReservations.TryReserve(Item, character)
                || !TargetReservations.TryClaimSpace(destination.Item, character, Math.Max(destination.FreeSlotsFor(Item), 1)))
            {
                Abandon = true;
                return;
            }
            if (work.Start(Item))
            {
                LootTrace.Log(character, $"looting {Item.Prefab.Identifier} ({Item.ID}) off {LootTargets.BodyOf(Item)?.Name} for {destination.Item.Prefab.Identifier} ({destination.Item.ID})");
            }
        }
        else if (work.Start(Item))
        {
            LootTrace.Log(character, $"storing carried {Item.Prefab.Identifier} ({Item.ID}) in {destination.Item.Prefab.Identifier} ({destination.Item.ID})");
        }
        TryAddSubObjective(ref deliver,
            constructor: () => new AIObjectiveDeliver(character, objectiveManager, PriorityModifier, Item, destination)
            {
                MayTakeFromBody = item => LootTargets.IsLootableItem(item, character),
                MayWearToCarry = ModSettings.Loot.WearToCarry.Value,
                FindNewDestination = (carried, failed) => LootTargets.FindDestination(carried, character, exclude: failed),
            },
            onCompleted: () =>
            {
                work.Finish(Item);
                LootTrace.Log(character, $"stored {Item.Prefab.Identifier} ({Item.ID}) in {Item.Container?.Prefab.Identifier} ({Item.Container?.ID})");
                IsCompleted = true;
            },
            onAbandon: () =>
            {
                work.Finish(Item);
                LootTrace.Log(character, $"gave up on {Item.Prefab.Identifier} ({Item.ID}): {deliver?.AbandonReason}");
                Abandon = true;
            });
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

    protected override void OnAbandon()
    {
        base.OnAbandon();
        work.Finish(Item);
        if (deliver?.Destination is ContainerSlot target) { TargetReservations.ReleaseSpace(target.Item, character); }
        TargetReservations.ReleaseSpace(destination.Item, character);
        TargetReservations.Release(Item, character);
    }

    public override void Reset()
    {
        base.Reset();
        deliver = null;
    }
}
