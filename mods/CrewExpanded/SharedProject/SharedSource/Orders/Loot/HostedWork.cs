using Barotrauma;

namespace CrewExpanded.Orders.Loot;

/// <summary>
/// Priorities of Sort Storage and Clean Stains as parts of <see cref="AIObjectiveCleanupAll"/>, next to the loop's own
/// sub-objectives for loose items (0 to 58, AIObjectiveCleanupItem.GetPriority).
/// </summary>
public static class HostedWork
{
    /// <summary>Started: finished before anything else, so nothing stays in the bot's hands.</summary>
    private const float UnderWay = AIObjectiveManager.LowestOrderPriority - 1;

    /// <param name="order">Which of the waiting parts goes first; lower is earlier.</param>
    public static float Priority(AIObjectiveCleanupAll host, bool underWay, bool hasWork, int order)
    {
        if (underWay) { return UnderWay; }
        return hasWork && !host.HasLooseItems ? 10.0f - order : NoWork(order);
    }

    /// <summary>Below 0: a loose item far away has priority 0 and must still go first.</summary>
    public static float NoWork(int order) => -1.0f - order;
}
