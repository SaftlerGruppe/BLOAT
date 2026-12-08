using Barotrauma;
using CrewExpanded.Core;

namespace CrewExpanded.Orders.Clean;

/// <summary>
/// Idle bots clean stains on their own (docs/CLEAN_STAINS.md, decision S4): which bots may, decided whenever the
/// objective looks for work. Same rules as idle restocking (<see cref="Restock.AutonomousRestock"/>), with its own settings.
/// </summary>
public static class AutonomousCleaning
{
    /// <summary>
    /// Same priority modifier for every job; just below idle restocking (0.3), so restocking comes first. Well above
    /// idling, far below orders, emergencies and repairs.
    /// </summary>
    public const float PriorityModifier = 0.25f;

    /// <summary>Adds the autonomous entry to every job; call when content has loaded and at round start.</summary>
    /// <returns>Whether any job got the entry just now.</returns>
    public static bool AddToJobs()
    {
        return AutonomousObjectives.AddToAllJobs(CleanOrder.Identifier, Identifier.Empty, PriorityModifier, ignoreAtOutpost: true);
    }

    /// <summary>Whether this idle bot may clean right now.</summary>
    public static bool MayClean(Character character)
    {
        if (!ModSettings.Clean.Idle.IsOn) { return false; }
        // Not at outposts (rule 3): the entry keeps vanilla from creating the objective there, but one created at sea lives on.
        if (Level.IsLoadedFriendlyOutpost || ItemQueries.IsInOutpost(character)) { return false; }
        // Only the players' crew.
        if (!character.IsOnPlayerTeam || !character.IsBot) { return false; }
        return ModSettings.Clean.Idle.Allows(character);
    }

    /// <summary>Drops cached answers; call when a round ends.</summary>
    public static void ClearCache() => ModSettings.Clean.Idle.ClearCache();
}
