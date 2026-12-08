using Barotrauma;
using CrewExpanded.Core;

namespace CrewExpanded.Orders.Loot;

/// <summary>
/// Idle bots loot dead enemies on their own (docs/LOOT_BODIES.md L9): which bots may, decided whenever the objective
/// looks for work. Same rules as idle cleaning (<see cref="Clean.AutonomousCleaning"/>), with its own settings.
/// </summary>
public static class AutonomousLooting
{
    /// <summary>
    /// Same priority modifier for every job; below idle cleaning (0.25) and idle restocking (0.3). Above idling, far
    /// below orders, emergencies and repairs.
    /// </summary>
    public const float PriorityModifier = 0.2f;

    /// <summary>Adds the autonomous entry to every job; call when content has loaded and at round start.</summary>
    /// <returns>Whether any job got the entry just now.</returns>
    public static bool AddToJobs()
    {
        return AutonomousObjectives.AddToAllJobs(LootOrder.IdleIdentifier, Identifier.Empty, PriorityModifier, ignoreAtOutpost: true);
    }

    /// <summary>Whether this idle bot may loot right now.</summary>
    public static bool MayLoot(Character character)
    {
        if (!ModSettings.Loot.Idle.IsOn) { return false; }
        // Not at outposts (L5): the entry keeps vanilla from creating the objective there, but one created at sea lives on.
        if (Level.IsLoadedFriendlyOutpost) { return false; }
        // Only the players' crew, never docked at an outpost.
        if (!character.IsBot || !LootTargets.MayLoot(character)) { return false; }
        return ModSettings.Loot.Idle.Allows(character);
    }

    /// <summary>Drops cached answers; call when a round ends.</summary>
    public static void ClearCache() => ModSettings.Loot.Idle.ClearCache();
}
