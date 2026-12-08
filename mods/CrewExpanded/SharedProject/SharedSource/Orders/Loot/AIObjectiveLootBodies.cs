using Barotrauma;
using CrewExpanded.Core;

namespace CrewExpanded.Orders.Loot;

/// <summary>
/// Idle looting (docs/LOOT_BODIES.md L9, 4.4): every job's autonomous entry for the hidden order
/// <c>bloat_crewexpanded_lootbodies</c>. Loots dead enemies only; vanilla's idle tidying stays as it is.
/// </summary>
/// <remarks>
/// Below every order and emergency (priority modifier <see cref="AutonomousLooting.PriorityModifier"/>), silent, and
/// idle while the bot has the Cleanup Items order, which loots through the order instead. When vanilla drops it (e.g.
/// the bot gets an order), <see cref="OrderWatcher"/> has what it carried put away.
/// </remarks>
public sealed class AIObjectiveLootBodies : AIObjectiveLoop<Item>, IWatchedOrder
{
    public override Identifier Identifier { get; set; } = LootOrder.IdleIdentifier;
    public override bool KeepDivingGearOn => true;
    public override bool AllowAutomaticItemUnequipping => false;
    protected override bool ForceOrderPriority => false;
    protected override bool RequireReports => false;
    protected override int MaxTargets => 100;

    private readonly LootWork loot;

    /// <param name="neverRuns">
    /// Created only to be discarded (an autonomous entry on a bot that may never loot, see the factory in Plugin).
    /// </param>
    public AIObjectiveLootBodies(Character character, AIObjectiveManager objectiveManager, float priorityModifier, bool neverRuns = false)
        : base(character, objectiveManager, priorityModifier)
    {
        ObjectiveTracker.Track(objectiveManager, character);
        loot = new LootWork(character, objectiveManager, AutonomousLooting.MayLoot, priorityModifier);
        if (neverRuns)
        {
            Abandon = true;
            return;
        }
        OrderWatcher.Register(character, this);
    }

    public override bool CanBeCompleted => !Abandon;

    protected override float GetTargetPriority()
    {
        if (Targets.Count == 0) { return 0; }
        // An ordered bot loots through Cleanup Items; nothing doubles up (4.4).
        if (HasCleanupOrder && !SubObjectives.OfType<AIObjectiveLootItem>().Any(item => item.IsCarrying))
        {
            return 0;
        }
        return AIObjectiveManager.RunPriority - 0.5f;
    }

    /// <summary>The bot has the Cleanup Items order, which loots instead (4.4).</summary>
    private bool HasCleanupOrder => objectiveManager.HasOrder<AIObjectiveCleanupItems>();

    // The base constructor may already update targets; until loot is assigned there is nothing to loot. While the bot
    // has the Cleanup Items order, only what this entry already carries is finished.
    protected override IEnumerable<Item> GetList()
    {
        if (loot == null) { return Enumerable.Empty<Item>(); }
        return HasCleanupOrder ? loot.InFlight(Objectives) : loot.GetList(Objectives);
    }

    protected override bool IsValidTarget(Item target) => loot?.IsValidTarget(target, Objectives) ?? false;

    protected override AIObjective ObjectiveConstructor(Item target) => loot.Construct(target)!;

    protected override void OnObjectiveCompleted(AIObjective objective, Item target) { }

    public override void Update(float deltaTime)
    {
        base.Update(deltaTime);
        loot?.Update(ignoreList);
    }

    public IReadOnlyCollection<Item> OnDismissed() => loot?.Carried(Objectives) ?? Array.Empty<Item>();

    public void Adopt(IReadOnlyCollection<Item> items) => loot?.Adopt(items);
}
