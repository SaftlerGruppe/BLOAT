using Barotrauma;
using CrewExpanded.Core;

namespace CrewExpanded.Orders.Loot;

/// <summary>
/// Vanilla's Cleanup Items order, extended to loot dead enemies in our sub (docs/LOOT_BODIES.md L1, 4.2) and to find a
/// place for loose items vanilla leaves lying (docs/LOOT_BODIES.md 4.6).
/// </summary>
/// <remarks>
/// <para>
/// A subclass, not a wrapper: vanilla checks for this order by type (<c>HasOrder&lt;AIObjectiveCleanupItems&gt;</c>,
/// e.g. to let bots unload crates under the order), and a subclass passes those checks. This class adds the items on
/// dead enemies as more targets, only for bots that may loot (<see cref="LootTargets.MayLoot"/>).
/// </para>
/// <para>
/// For the players' crew, loose items go where vanilla would put them, else into any storage with room
/// (<see cref="AIObjectiveStoreLooseItem"/>); items without a preferred container are cleaned up too
/// (<see cref="LooseItems"/>); and an item the bot gave up on is tried again after a while, which vanilla's loop never
/// does. For anyone else (outpost NPCs, the hidden jobs that tidy up on their own) it behaves exactly like vanilla's
/// objective.
/// </para>
/// <para>
/// When the order is dismissed, the loot the bot carries goes to storage through <see cref="OrderWatcher"/>.
/// </para>
/// </remarks>
public class AIObjectiveCleanupAndLoot : AIObjectiveCleanupItems, IWatchedOrder
{
    private const double RetryCheckSeconds = 1.0;
    private const int MaxRetryDoublings = 3;

    // Assigned in the constructors' bodies: the base constructor runs first, and the overrides below fall back to
    // vanilla while it's null. Stays null when Loot Bodies is switched off.
    private readonly LootWork? loot;
    private readonly List<Item> list = new();
    private readonly HashSet<Item> listed = new();
    /// <summary>When a loose item on the loop's ignore list may be tried again, and how often it failed.</summary>
    private readonly Dictionary<Item, double> retryAt = new();
    private readonly Dictionary<Item, int> failures = new();
    private double nextRetryCheck;
    private readonly StuckWalk stuckWalk;

    /// <summary>Vanilla's paths for no target and for one targeted item.</summary>
    public AIObjectiveCleanupAndLoot(Character character, AIObjectiveManager objectiveManager, Item? prioritizedItem, float priorityModifier, bool extended = true)
        : base(character, objectiveManager, prioritizedItem, priorityModifier)
    {
        stuckWalk = new StuckWalk(character);
        loot = Init(character, objectiveManager, priorityModifier, extended);
    }

    /// <summary>Vanilla's path for a targeted loose crate: its contents are prioritised.</summary>
    public AIObjectiveCleanupAndLoot(Character character, AIObjectiveManager objectiveManager, IEnumerable<Item> prioritizedItems, float priorityModifier)
        : base(character, objectiveManager, prioritizedItems, priorityModifier)
    {
        stuckWalk = new StuckWalk(character);
        loot = Init(character, objectiveManager, priorityModifier, extended: true);
    }

    private LootWork? Init(Character character, AIObjectiveManager objectiveManager, float priorityModifier, bool extended)
    {
        ObjectiveTracker.Track(objectiveManager, character);
        OrderWatcher.Register(character, this);
        return extended ? new LootWork(character, objectiveManager, LootTargets.MayLoot, priorityModifier) : null;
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

    /// <summary>Loot Bodies was switched on when the order was given.</summary>
    protected bool LootsBodies => loot != null;

    /// <summary>Whether loose items get more than vanilla's treatment.</summary>
    private bool StoresAnywhere => loot != null && character.IsOnPlayerTeam && ModSettings.Loot.StoreAnywhere.Value;

    protected override IEnumerable<Item> GetList()
    {
        if (loot == null) { return base.GetList(); }
        IReadOnlyList<Item> lootItems = loot.GetList(Objectives);
        List<Item> unplaced = Objectives.Keys.Where(IsCarriedWithoutPreferences).ToList();
        if (StoresAnywhere) { unplaced.AddRange(LooseItems.WithoutPreferences()); }
        if (lootItems.Count == 0 && unplaced.Count == 0) { return base.GetList(); }
        // Loot first: a body's few items must not be cut off by MaxTargets in a messy sub.
        list.Clear();
        listed.Clear();
        foreach (Item item in lootItems)
        {
            if (listed.Add(item)) { list.Add(item); }
        }
        foreach (Item item in base.GetList().Concat(unplaced))
        {
            if (listed.Add(item)) { list.Add(item); }
        }
        return list;
    }

    /// <summary>
    /// <see cref="LooseItems"/> only knows items on the floor. Vanilla's loop forgets a target that is no longer listed, so
    /// without this the bot would keep such an item in its pockets. (Vanilla's own list keeps items that are carried.)
    /// </summary>
    private bool IsCarriedWithoutPreferences(Item item) =>
        !item.Removed && item.ParentInventory != null && !item.Prefab.PreferredContainers.Any() && character.HasItem(item);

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
        if (StoresAnywhere)
        {
            return new AIObjectiveStoreLooseItem(item, character, objectiveManager, PriorityModifier) { IsPriority = prioritizedItems.Contains(item) };
        }
        return base.ObjectiveConstructor(item);
    }

    public override void Update(float deltaTime)
    {
        base.Update(deltaTime);
        loot?.Update(ignoreList);
        if (StoresAnywhere) { RetryLooseItems(); }
        // Only while this order is what the bot is doing.
        if (character.IsOnPlayerTeam && objectiveManager.CurrentObjective == this) { stuckWalk.Update(GetActiveObjective(), deltaTime); }
    }

    /// <summary>
    /// Takes loose items off the loop's ignore list after a while, later each time one fails again: the storage may have
    /// room by now, or the way be clear. Vanilla only forgets its ignore list when the order is selected again.
    /// </summary>
    private void RetryLooseItems()
    {
        if (Timing.TotalTime < nextRetryCheck) { return; }
        nextRetryCheck = Timing.TotalTime + RetryCheckSeconds;
        foreach (Item item in failures.Keys.Where(static item => item.Removed || IsStored(item)).ToList())
        {
            failures.Remove(item);
            retryAt.Remove(item);
        }
        foreach (Item item in ignoreList.ToList())
        {
            // Loot has its own retries (LootWork.Update).
            if (item.Removed || LootTargets.BodyOf(item) != null) { continue; }
            if (!retryAt.TryGetValue(item, out double time))
            {
                int failed = failures.GetValueOrDefault(item);
                failures[item] = failed + 1;
                retryAt[item] = Timing.TotalTime + LootWork.RetrySeconds * (1 << Math.Min(failed, MaxRetryDoublings));
            }
            else if (Timing.TotalTime >= time)
            {
                retryAt.Remove(item);
                ignoreList.Remove(item);
            }
        }
    }

    /// <summary>In a container, other than a loose crate, which bots unload. An item in the bot's hands isn't stored yet.</summary>
    private static bool IsStored(Item item) => item.Container is Item container && !container.HasTag(Tags.AllowCleanup);

    public virtual IReadOnlyCollection<Item> OnDismissed() => loot?.Carried(Objectives) ?? Array.Empty<Item>();

    public virtual void Adopt(IReadOnlyCollection<Item> items) => loot?.Adopt(items);
}
