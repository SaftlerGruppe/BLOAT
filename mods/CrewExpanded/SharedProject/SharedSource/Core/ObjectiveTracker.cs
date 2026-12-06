using System.Reflection;
using Barotrauma;

namespace CrewExpanded.Core;

/// <summary>
/// Remembers every objective manager that got one of this mod's objectives, so they can all be cleaned up when a
/// round ends and when the plugin unloads (plan section 6).
/// </summary>
/// <remarks>
/// <see cref="Character.CharacterList"/> alone isn't enough: characters removed at the end of a round can still be
/// referenced by vanilla (for example by static per-character timers), and with them their objective managers and
/// our objectives, which would keep this assembly from unloading.
/// </remarks>
public static class ObjectiveTracker
{
    private static readonly HashSet<AIObjectiveManager> managers = new();
    private static readonly Assembly ourAssembly = typeof(ObjectiveTracker).Assembly;

    public static void Track(AIObjectiveManager manager) => managers.Add(manager);

    /// <summary>
    /// Takes our objectives away from every known bot, including scheduled (delayed) ones. Vanilla objectives are
    /// left alone.
    /// </summary>
    /// <param name="removeOrders">
    /// Also remove every order with <paramref name="orderIdentifier"/> (the order the mod takes over) from the bots
    /// and their characters. Only when unloading: at the end of a round the orders must stay, the campaign saves them.
    /// </param>
    public static void RemoveAll(Identifier orderIdentifier, bool removeOrders)
    {
        foreach (Character character in Character.CharacterList)
        {
            if (character.AIController is HumanAIController ai) { managers.Add(ai.ObjectiveManager); }
        }

        foreach (AIObjectiveManager manager in managers)
        {
            // Scheduled objectives: stop the coroutine first, its closure references the objective.
            foreach (var (objective, coroutine) in manager.DelayedObjectives.Where(entry => IsOurs(entry.Key)).ToList())
            {
                CoroutineManager.StopCoroutines(coroutine);
                manager.DelayedObjectives.Remove(objective);
            }
            manager.Objectives.RemoveAll(IsOurs);
            manager.CurrentOrders.RemoveAll(order => IsOurs(order.Objective) || (removeOrders && order.Identifier == orderIdentifier));
            try
            {
                manager.SortObjectives();
            }
            catch (Exception e)
            {
                // The manager may belong to a character removed with its round; ours are gone either way, and the
                // rest of the cleanup (and of unloading) must still run.
                Services.DebugConsole.NewMessage($"[CrewExpanded] Couldn't re-sort a bot's objectives after cleanup: {e.Message}", Microsoft.Xna.Framework.Color.Orange);
            }
        }

        if (removeOrders)
        {
            // Without the mod the "all" option doesn't exist, and vanilla wouldn't rebuild the objective anyway.
            foreach (Character character in Character.CharacterList)
            {
                character.Info?.CurrentOrders.RemoveAll(order => order.Identifier == orderIdentifier);
            }
        }

        managers.Clear();
    }

    private static bool IsOurs(AIObjective? objective) => objective != null && objective.GetType().Assembly == ourAssembly;
}
