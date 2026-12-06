using Barotrauma;

namespace CrewExpanded.Orders.Restock;

/// <summary>
/// Bot objective for the Restock Equipment order.
/// </summary>
/// <remarks>
/// M0 stub: the bot accepts the order and does nothing. It never completes on its own, like vanilla's Load Items,
/// so the order stays active until it's dismissed. M1 turns this into an <c>AIObjectiveLoop&lt;Item&gt;</c>
/// (see docs/PLAN.md, section 4.3).
/// </remarks>
public sealed class AIObjectiveRestock : AIObjective
{
    public override Identifier Identifier { get; set; } = RestockOrder.Identifier;

    public AIObjectiveRestock(Character character, AIObjectiveManager objectiveManager, Identifier option, float priorityModifier)
        : base(character, objectiveManager, priorityModifier, option)
    {
    }

    protected override void Act(float deltaTime)
    {
    }

    protected override bool CheckObjectiveState() => false;
}
