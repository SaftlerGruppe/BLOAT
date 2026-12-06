using Barotrauma;
using Barotrauma.Extensions;
using CrewExpanded.Core;

namespace CrewExpanded.Orders.Restock;

/// <summary>
/// Bot objective for the Restock Equipment order: one loop over every container the chosen option covers.
/// </summary>
/// <remarks>
/// <para>
/// M1 (vanilla parity): each container is handled by vanilla's <see cref="AIObjectiveLoadItem"/>, so oxygen,
/// batteries and ammo behave like vanilla's Load Items order. This class mirrors vanilla's
/// <see cref="AIObjectiveLoadItems"/> (target checks, priority, timings) and adds:
/// </para>
/// <list type="bullet">
/// <item>one loop across several categories for the "all" option (vanilla needs one order per category);</item>
/// <item>reservations, so two bots never work on the same container (<see cref="TargetReservations"/>).</item>
/// </list>
/// <para>
/// Like vanilla's loop it never completes on its own; the order stays active until it's dismissed.
/// Known difference to vanilla (plan Q9): vanilla only lets bots fetch diving gear to cross flooded rooms when
/// they have vanilla's own Load Items order.
/// </para>
/// </remarks>
public sealed class AIObjectiveRestock : AIObjectiveLoop<Item>
{
    public override Identifier Identifier { get; set; } = RestockOrder.Identifier;

    // Same values as vanilla's AIObjectiveLoadItems.
    protected override float IgnoreListClearInterval => 20.0f;
    protected override bool ResetWhenClearingIgnoreList => false;
    protected override bool RequireReports => false;
    protected override bool RequireBothHandsAvailable => true;
    private const float ContainerSearchInterval = 10.0f;

    private readonly IReadOnlyList<RestockCategory> categories;
    private readonly Dictionary<Item, RestockCategory> containers = new();
    private double nextContainerSearchTime;

    /// <summary>The container the bot is working on right now, if any.</summary>
    public Item? CurrentTarget { get; private set; }

    public AIObjectiveRestock(Character character, AIObjectiveManager objectiveManager, Identifier option, float priorityModifier)
        : base(character, objectiveManager, priorityModifier, option)
    {
        categories = RestockCategory.ForOption(option);
        if (categories.Count == 0)
        {
            Abandon = true;
            return;
        }
        FindContainers();
    }

    public RestockCategory? GetCategory(Item container) => containers.GetValueOrDefault(container);

    public override void Update(float deltaTime)
    {
        base.Update(deltaTime);
        UpdateReservation();
    }

    /// <summary>
    /// Reserves the container the bot is actually working on. If another bot got there first, this bot gives
    /// the container up; it's retried after the ignore list clears, by which time the other bot is done.
    /// </summary>
    private void UpdateReservation()
    {
        Item? previousTarget = CurrentTarget;
        CurrentTarget = null;

        if (objectiveManager.CurrentObjective == this && CurrentSubObjective is AIObjective current)
        {
            Item? container = Objectives.FirstOrDefault(entry => entry.Value == current).Key;
            if (container != null)
            {
                if (TargetReservations.TryReserve(container, character))
                {
                    CurrentTarget = container;
                }
                else
                {
                    // Abandoning runs the loop's handler right away (it removes the container from Objectives and
                    // ignores it for a while), so this must not happen while enumerating Objectives.
                    current.Abandon = true;
                }
            }
        }

        if (previousTarget != null && previousTarget != CurrentTarget)
        {
            TargetReservations.Release(previousTarget, character);
        }
    }

    private void FindContainers()
    {
        containers.Clear();
        foreach (Item item in Item.ItemList)
        {
            foreach (RestockCategory category in categories)
            {
                if (!category.MatchesContainer(item)) { continue; }
                containers[item] = category;
                break;
            }
        }
    }

    protected override void FindTargets()
    {
        if (Timing.TotalTime > nextContainerSearchTime)
        {
            FindContainers();
            nextContainerSearchTime = Timing.TotalTime + ContainerSearchInterval;
        }
        base.FindTargets();
    }

    protected override IEnumerable<Item> GetList() => containers.Keys;

    protected override bool IsValidTarget(Item target)
    {
        if (!containers.TryGetValue(target, out RestockCategory? category)) { return false; }
        // Vanilla's own checks: own sub only, accessible, powered, not held by someone else, something to swap.
        if (!AIObjectiveLoadItems.IsValidTarget(target, character, targetCondition: category.Condition)) { return false; }
        // Same as vanilla's loop: stay away from fires and enemies.
        if (target.CurrentHull == null || target.CurrentHull.FireSources.Count > 0) { return false; }
        if (Character.CharacterList.Any(c => c.CurrentHull == target.CurrentHull && !HumanAIController.IsFriendly(c) && HumanAIController.IsActive(c))) { return false; }
        if (TargetReservations.IsReservedByOther(target, character)) { return false; }
        return true;
    }

    protected override AIObjective ObjectiveConstructor(Item target)
    {
        RestockCategory category = containers[target];
        return new AIObjectiveLoadItem(target, category.ContainerTags, category.Condition, category.VanillaOption,
            character, objectiveManager, PriorityModifier);
    }

    protected override void OnObjectiveCompleted(AIObjective objective, Item target)
    {
        TargetReservations.Release(target, character);
        HumanAIController.RemoveTargets<AIObjectiveRestock, Item>(character, target);
    }

    /// <summary>Same as vanilla's Load Items.</summary>
    protected override float GetTargetPriority()
    {
        if (Targets.None()) { return 0; }
        if (objectiveManager.IsOrder(this))
        {
            float priority = objectiveManager.GetOrderPriority(this);
            if (subObjectives.All(so => so.SubObjectives.None() || so.Priority <= 0))
            {
                ForceWalkTemporarily = true;
            }
            return priority;
        }
        return AIObjectiveManager.RunPriority - 0.5f;
    }
}
