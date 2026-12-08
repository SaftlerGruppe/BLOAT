using Barotrauma;
using CrewExpanded.Core;

namespace CrewExpanded.Orders.Loot;

/// <summary>
/// Vanilla's Cleanup Items order, extended to loot dead enemies in our sub (docs/LOOT_BODIES.md L1, 4.2).
/// </summary>
/// <remarks>
/// <para>
/// A subclass, not a wrapper: vanilla checks for this order by type (<c>HasOrder&lt;AIObjectiveCleanupItems&gt;</c>,
/// e.g. to let bots unload crates under the order), and a subclass passes those checks. Floor items and crates are
/// handled by vanilla's code unchanged; this class only adds the items on dead enemies as more targets, and only for
/// bots that may loot (<see cref="LootTargets.MayLoot"/>). For anyone else (outpost NPCs, the hidden jobs that tidy up
/// on their own) it behaves exactly like vanilla's objective.
/// </para>
/// <para>
/// When the order is dismissed, the loot the bot carries goes to storage through <see cref="OrderWatcher"/>.
/// </para>
/// </remarks>
public sealed class AIObjectiveCleanupAndLoot : AIObjectiveCleanupItems, IWatchedOrder
{
    // Assigned in the constructors' bodies: the base constructor runs first, and the overrides below fall back to
    // vanilla while it's null.
    private readonly LootWork? loot;
    private readonly List<Item> list = new();
    private readonly HashSet<Item> listed = new();

    /// <summary>Vanilla's paths for no target and for one targeted item.</summary>
    public AIObjectiveCleanupAndLoot(Character character, AIObjectiveManager objectiveManager, Item? prioritizedItem, float priorityModifier)
        : base(character, objectiveManager, prioritizedItem, priorityModifier)
    {
        loot = Init(character, objectiveManager, priorityModifier);
    }

    /// <summary>Vanilla's path for a targeted loose crate: its contents are prioritised.</summary>
    public AIObjectiveCleanupAndLoot(Character character, AIObjectiveManager objectiveManager, IEnumerable<Item> prioritizedItems, float priorityModifier)
        : base(character, objectiveManager, prioritizedItems, priorityModifier)
    {
        loot = Init(character, objectiveManager, priorityModifier);
    }

    private LootWork Init(Character character, AIObjectiveManager objectiveManager, float priorityModifier)
    {
        ObjectiveTracker.Track(objectiveManager, character);
        OrderWatcher.Register(character, this);
        return new LootWork(character, objectiveManager, LootTargets.MayLoot, priorityModifier);
    }

    /// <summary>
    /// Vanilla's three ways to build the objective (AIObjectiveManager.CreateObjective, case "cleanupitems"), unchanged.
    /// </summary>
    public static AIObjectiveCleanupAndLoot Create(AIObjectiveManager objectiveManager, Order order, Character character, float priorityModifier)
    {
        if (order.TargetEntity is Item targetItem)
        {
            if (targetItem.HasTag(Tags.AllowCleanup) && targetItem.ParentInventory == null && targetItem.OwnInventory != null)
            {
                return new AIObjectiveCleanupAndLoot(character, objectiveManager, targetItem.OwnInventory.AllItems, priorityModifier);
            }
            return new AIObjectiveCleanupAndLoot(character, objectiveManager, targetItem, priorityModifier);
        }
        return new AIObjectiveCleanupAndLoot(character, objectiveManager, prioritizedItem: null, priorityModifier);
    }

    protected override IEnumerable<Item> GetList()
    {
        if (loot == null) { return base.GetList(); }
        IReadOnlyList<Item> lootItems = loot.GetList(Objectives);
        if (lootItems.Count == 0) { return base.GetList(); }
        // Loot first: a body's few items must not be cut off by MaxTargets in a messy sub.
        list.Clear();
        listed.Clear();
        foreach (Item item in lootItems)
        {
            if (listed.Add(item)) { list.Add(item); }
        }
        foreach (Item item in base.GetList())
        {
            if (listed.Add(item)) { list.Add(item); }
        }
        return list;
    }

    protected override bool IsValidTarget(Item target)
    {
        return loot?.IsValidTarget(target, Objectives) ?? base.IsValidTarget(target);
    }

    protected override AIObjective ObjectiveConstructor(Item item)
    {
        if (loot != null && loot.IsLootItem(item, Objectives))
        {
            // Null (nowhere to put it) is fine: vanilla's loop skips targets without an objective.
            return loot.Construct(item)!;
        }
        return base.ObjectiveConstructor(item);
    }

    public override void Update(float deltaTime)
    {
        base.Update(deltaTime);
        loot?.Update(ignoreList);
    }

    public IReadOnlyCollection<Item> OnDismissed() => loot?.Carried(Objectives) ?? Array.Empty<Item>();

    public void Adopt(IReadOnlyCollection<Item> items) => loot?.Adopt(items);
}
