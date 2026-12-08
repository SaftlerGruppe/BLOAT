using Barotrauma;

namespace CrewExpanded.Core.Settings;

/// <summary>
/// The idle mode of one order: whether idle bots take it on by themselves, which jobs prefer it, and whether any idle
/// bot steps in when none of those is free. Every order with an idle mode has the same three settings, laid out the
/// same way on the settings page.
/// </summary>
/// <remarks>
/// Each order's idle class (e.g. <c>AutonomousRestock</c>) adds its own checks (outposts, team) and asks
/// <see cref="Allows"/> last. Decided whenever the objective looks for work, so a changed setting applies at once.
/// </remarks>
public sealed class IdleMode
{
    private const double FallbackCacheSeconds = 1.0;

    private readonly BoolOption orderEnabled;
    private string? parsedJobsSetting;
    private HashSet<Identifier> preferredJobs = new();
    /// <summary>Per team: whether a bot with a preferred job is available, and until when that answer holds.</summary>
    private readonly Dictionary<CharacterTeamType, (bool Available, double Until)> preferredAvailable = new();

    /// <summary>Idle bots take the order on by themselves.</summary>
    public BoolOption Enabled { get; }

    /// <summary>Comma-separated job identifiers whose idle bots take the order on.</summary>
    public TextOption Jobs { get; }

    /// <summary>Any idle bot takes it on while no bot with a preferred job is available.</summary>
    public BoolOption Fallback { get; }

    /// <param name="orderEnabled">The order's own on/off setting: idle bots never do what the order may not.</param>
    public IdleMode(SettingGroup group, BoolOption orderEnabled, string enabledId, string jobsId, string fallbackId,
        bool defaultEnabled, string defaultJobs, bool defaultFallback)
    {
        this.orderEnabled = orderEnabled;
        Enabled = SettingsRegistry.Bool(group, enabledId, defaultEnabled);
        Jobs = SettingsRegistry.Text(group, jobsId, defaultJobs);
        Fallback = SettingsRegistry.Bool(group, fallbackId, defaultFallback);
    }

    /// <summary>The order and its idle mode are both switched on.</summary>
    public bool IsOn => orderEnabled.Value && Enabled.Value;

    /// <summary>
    /// The settings let this bot take the order on now: it has a preferred job, or none of those is free and any bot
    /// may step in. The caller checks <see cref="IsOn"/> and its own rules first.
    /// </summary>
    public bool Allows(Character character)
    {
        if (IsPreferred(character)) { return true; }
        return Fallback.Value && !IsPreferredBotAvailable(character);
    }

    public bool IsPreferred(Character character)
    {
        Identifier? job = character.Info?.Job?.Prefab.Identifier;
        return job is Identifier identifier && GetPreferredJobs().Contains(identifier);
    }

    private HashSet<Identifier> GetPreferredJobs()
    {
        string setting = Jobs.Value;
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
    private bool IsPreferredBotAvailable(Character character)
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
    public void ClearCache() => preferredAvailable.Clear();
}
