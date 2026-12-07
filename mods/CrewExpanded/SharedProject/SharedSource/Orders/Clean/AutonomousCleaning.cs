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

    private const double FallbackCacheSeconds = 1.0;

    private static string? parsedJobsSetting;
    private static HashSet<Identifier> preferredJobs = new();
    /// <summary>Per team: whether a bot with a preferred job is available, and until when that answer holds.</summary>
    private static readonly Dictionary<CharacterTeamType, (bool Available, double Until)> preferredAvailable = new();

    /// <summary>Adds the autonomous entry to every job; call when content has loaded and at round start.</summary>
    /// <returns>Whether any job got the entry just now.</returns>
    public static bool AddToJobs()
    {
        return AutonomousObjectives.AddToAllJobs(CleanOrder.Identifier, Identifier.Empty, PriorityModifier, ignoreAtOutpost: true);
    }

    /// <summary>Whether this idle bot may clean right now.</summary>
    public static bool MayClean(Character character)
    {
        if (!CleanSettings.AutonomousEnabled) { return false; }
        // Not at outposts (rule 3): the entry keeps vanilla from creating the objective there, but one created at sea lives on.
        if (Level.IsLoadedFriendlyOutpost || ItemQueries.IsInOutpost(character)) { return false; }
        // Only the players' crew.
        if (!character.IsOnPlayerTeam || !character.IsBot) { return false; }
        if (IsPreferred(character)) { return true; }
        return CleanSettings.AutonomousFallback && !IsPreferredBotAvailable(character);
    }

    private static bool IsPreferred(Character character)
    {
        Identifier? job = character.Info?.Job?.Prefab.Identifier;
        return job is Identifier identifier && GetPreferredJobs().Contains(identifier);
    }

    private static HashSet<Identifier> GetPreferredJobs()
    {
        string setting = CleanSettings.AutonomousJobs;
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
