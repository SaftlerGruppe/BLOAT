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
    /// <summary>Every objective manager that got one of our objectives, with the character it belongs to.</summary>
    private static readonly Dictionary<AIObjectiveManager, Character> managers = new();
    private static readonly Assembly ourAssembly = typeof(ObjectiveTracker).Assembly;

    public static void Track(AIObjectiveManager manager, Character character) => managers[manager] = character;

    /// <summary>
    /// Takes our objectives away from every known bot, including scheduled (delayed) ones. Vanilla objectives are
    /// left alone.
    /// </summary>
    /// <param name="removeOrders">
    /// Also remove every order in <paramref name="orderIdentifiers"/> (the mod's orders, including the one it takes
    /// over) from the bots and their characters. Only when unloading: at the end of a round the orders must stay, the
    /// campaign saves them.
    /// </param>
    public static void RemoveAll(IReadOnlyCollection<Identifier> orderIdentifiers, bool removeOrders)
    {
        foreach (Character character in Character.CharacterList)
        {
            if (character.AIController is HumanAIController ai) { managers[ai.ObjectiveManager] = character; }
        }

        foreach (var (manager, character) in managers)
        {
            // Scheduled objectives: stop the coroutine first, its closure references the objective.
            foreach (var (objective, coroutine) in manager.DelayedObjectives.Where(entry => IsOurs(entry.Key)).ToList())
            {
                CoroutineManager.StopCoroutines(coroutine);
                manager.DelayedObjectives.Remove(objective);
            }
            manager.Objectives.RemoveAll(IsOurs);
            manager.CurrentOrders.RemoveAll(order => IsOurs(order.Objective) || (removeOrders && orderIdentifiers.Contains(order.Identifier)));
            Resort(manager, character);
        }

        if (removeOrders)
        {
            // Without the mod our orders and the "all" option don't exist, and vanilla wouldn't rebuild the objectives anyway.
            foreach (Character character in Character.CharacterList)
            {
                character.Info?.CurrentOrders.RemoveAll(order => orderIdentifiers.Contains(order.Identifier));
            }
        }

        managers.Clear();
    }

    /// <summary>
    /// Re-sorts the bot's objectives, so its current order and current objective no longer point at one of ours:
    /// either reference alone would keep this assembly loaded.
    /// </summary>
    /// <remarks>
    /// Sorting recalculates the priority of every remaining (vanilla) objective, and some of those throw for a
    /// character whose round is ending or that has been removed. Such a bot will never act again, so its objectives
    /// and orders are simply cleared; sorting empty lists recalculates nothing and resets both references.
    /// </remarks>
    private static void Resort(AIObjectiveManager manager, Character character)
    {
        if (!character.Removed)
        {
            try
            {
                manager.SortObjectives();
                return;
            }
            catch (Exception)
            {
                // Falls through to clearing: this bot's world is going away (e.g. the round is ending).
            }
        }

        manager.Objectives.Clear();
        manager.CurrentOrders.Clear();
        try
        {
            manager.SortObjectives();
        }
        catch (Exception e)
        {
            // Only a vanilla forced order is left to recalculate here; the rest of the cleanup must still run.
            Services.DebugConsole.NewMessage($"[CrewExpanded] Couldn't reset a bot's objectives after cleanup: {e.Message}", Microsoft.Xna.Framework.Color.Orange);
        }
    }

    private static bool IsOurs(AIObjective? objective) => objective != null && objective.GetType().Assembly == ourAssembly;
}
