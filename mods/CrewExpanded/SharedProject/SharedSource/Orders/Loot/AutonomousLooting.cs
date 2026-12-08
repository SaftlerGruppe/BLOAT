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

    private const double FallbackCacheSeconds = 1.0;

    private static string? parsedJobsSetting;
    private static HashSet<Identifier> preferredJobs = new();
    /// <summary>Per team: whether a bot with a preferred job is available, and until when that answer holds.</summary>
    private static readonly Dictionary<CharacterTeamType, (bool Available, double Until)> preferredAvailable = new();

    /// <summary>Adds the autonomous entry to every job; call when content has loaded and at round start.</summary>
    /// <returns>Whether any job got the entry just now.</returns>
    public static bool AddToJobs()
    {
        return AutonomousObjectives.AddToAllJobs(LootOrder.IdleIdentifier, Identifier.Empty, PriorityModifier, ignoreAtOutpost: true);
    }

    /// <summary>Whether this idle bot may loot right now.</summary>
    public static bool MayLoot(Character character)
    {
        if (!LootSettings.AutonomousEnabled) { return false; }
        // Not at outposts (L5): the entry keeps vanilla from creating the objective there, but one created at sea lives on.
        if (Level.IsLoadedFriendlyOutpost) { return false; }
        // Only the players' crew, never docked at an outpost.
        if (!character.IsBot || !LootTargets.MayLoot(character)) { return false; }
        if (IsPreferred(character)) { return true; }
        return LootSettings.AutonomousFallback && !IsPreferredBotAvailable(character);
    }

    private static bool IsPreferred(Character character)
    {
        Identifier? job = character.Info?.Job?.Prefab.Identifier;
        return job is Identifier identifier && GetPreferredJobs().Contains(identifier);
    }

    private static HashSet<Identifier> GetPreferredJobs()
    {
        string setting = LootSettings.AutonomousJobs;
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
