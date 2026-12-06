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

    private const double FallbackCacheSeconds = 1.0;

    private static string? parsedJobsSetting;
    private static HashSet<Identifier> preferredJobs = new();
    /// <summary>Per team: whether a bot with a preferred job is available, and until when that answer holds.</summary>
    private static readonly Dictionary<CharacterTeamType, (bool Available, double Until)> preferredAvailable = new();

    /// <summary>Adds the autonomous entry to every job; call when content has loaded and at round start.</summary>
    /// <returns>Whether any job got the entry just now.</returns>
    public static bool AddToJobs()
    {
        return AutonomousObjectives.AddToAllJobs(RestockOrder.Identifier, RestockOrder.Options.All, PriorityModifier, ignoreAtOutpost: true);
    }

    /// <summary>Whether this idle bot may restock right now.</summary>
    public static bool MayRestock(Character character)
    {
        if (!ModSettings.AutonomousEnabled) { return false; }
        // Not at outposts: the order may run there (the players asked for it), idle restocking may not. The autonomous
        // entry also keeps vanilla from creating the objective at an outpost, but one created at sea lives on.
        if (Level.IsLoadedFriendlyOutpost) { return false; }
        // Only the players' crew: outpost NPCs, pirates and the like keep their own business.
        if (!character.IsOnPlayerTeam || !character.IsBot) { return false; }
        if (IsPreferred(character)) { return true; }
        return ModSettings.AutonomousFallback && !IsPreferredBotAvailable(character);
    }

    private static bool IsPreferred(Character character)
    {
        Identifier? job = character.Info?.Job?.Prefab.Identifier;
        return job is Identifier identifier && GetPreferredJobs().Contains(identifier);
    }

    private static HashSet<Identifier> GetPreferredJobs()
    {
        string setting = ModSettings.AutonomousJobs;
        if (setting != parsedJobsSetting)
        {
            preferredJobs = setting
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(static job => job.ToIdentifier())
                .ToHashSet();
            parsedJobsSetting = setting;
        }
        return preferredJobs;
    }

    /// <summary>Some bot of the same team with a preferred job is alive, conscious and in a connected sub. Cached briefly.</summary>
    private static bool IsPreferredBotAvailable(Character character)
    {
        if (preferredAvailable.TryGetValue(character.TeamID, out var cached) && Timing.TotalTime < cached.Until)
        {
            return cached.Available;
        }
        bool available = Character.CharacterList.Any(other =>
            other != character
            && other.TeamID == character.TeamID
            && other.IsBot && !other.Removed && !other.IsDead && !other.IsIncapacitated
            && IsPreferred(other)
            && (other.Submarine == character.Submarine
                || (other.Submarine != null && character.Submarine != null && other.Submarine.IsConnectedTo(character.Submarine))));
        preferredAvailable[character.TeamID] = (available, Timing.TotalTime + FallbackCacheSeconds);
        return available;
    }

    /// <summary>Drops cached answers; call when a round ends.</summary>
    public static void ClearCache() => preferredAvailable.Clear();
}
