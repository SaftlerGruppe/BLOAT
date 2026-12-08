using Barotrauma;
using CrewExpanded.Core;

namespace CrewExpanded.Orders.Restock;

/// <summary>
/// Idle bots restock on their own (plan D4, D6): which bots may, decided whenever the objective looks for work.
/// </summary>
/// <remarks>
/// Every job gets the autonomous entry (<see cref="AutonomousObjectives"/>); this decides at runtime, so changing a
/// setting takes effect right away without rebuilding anyone's objectives.
/// </remarks>
public static class AutonomousRestock
{
    /// <summary>
    /// Same priority modifier for every job. Gives an idle-restock priority of about 15 out of 100, above idling (1)
    /// and well below orders (60+), emergencies, repairs and leaks.
    /// </summary>
    public const float PriorityModifier = 0.3f;

    /// <summary>Adds the autonomous entry to every job; call when content has loaded and at round start.</summary>
    /// <returns>Whether any job got the entry just now.</returns>
    public static bool AddToJobs()
    {
        return AutonomousObjectives.AddToAllJobs(RestockOrder.Identifier, RestockOrder.Options.All, PriorityModifier, ignoreAtOutpost: true);
    }

    /// <summary>Whether this idle bot may restock right now.</summary>
    public static bool MayRestock(Character character)
    {
        if (!ModSettings.Restock.Idle.IsOn) { return false; }
        // Not at outposts: the order may run there (the players asked for it), idle restocking may not. The autonomous
        // entry also keeps vanilla from creating the objective at an outpost, but one created at sea lives on.
        if (Level.IsLoadedFriendlyOutpost) { return false; }
        // Only the players' crew: outpost NPCs, pirates and the like keep their own business.
        if (!character.IsOnPlayerTeam || !character.IsBot) { return false; }
        return ModSettings.Restock.Idle.Allows(character);
    }

    /// <summary>Drops cached answers; call when a round ends.</summary>
    public static void ClearCache() => ModSettings.Restock.Idle.ClearCache();
}
