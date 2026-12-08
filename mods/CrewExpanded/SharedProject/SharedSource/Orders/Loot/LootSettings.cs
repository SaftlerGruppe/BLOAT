using Barotrauma;
using Barotrauma.Networking;
using Barotrauma.Plugins;
using CrewExpanded.Core;

namespace CrewExpanded.Orders.Loot;

/// <summary>
/// Settings of idle looting (docs/LOOT_BODIES.md, decision L9). The game builds the settings UI and saves
/// the values; they work like <see cref="ModSettings"/> (server authority, loaded after <c>OnContentLoaded</c>).
/// </summary>
/// <remarks>
/// Kept apart from <see cref="ModSettings"/> so the features built in parallel don't all edit one file. The registration
/// helpers below mirror the private ones in <see cref="ModSettings"/>.
/// </remarks>
public static class LootSettings
{
    private static BooleanSetting autonomousEnabled = null!;
    private static StringSetting autonomousJobs = null!;
    private static BooleanSetting autonomousFallback = null!;

    /// <summary>Puts the game's own delegates back on our settings (see <see cref="ReleaseGameReferences"/>).</summary>
    private static readonly List<Action> restoreGameDelegates = new();

    /// <summary>Idle bots loot dead enemies on their own (L9).</summary>
    public static bool AutonomousEnabled => autonomousEnabled.Value;

    /// <summary>Comma-separated job identifiers that loot when idle (L9).</summary>
    public static string AutonomousJobs => autonomousJobs.Value;

    /// <summary>Any idle bot loots while no bot with a preferred job is available (L9).</summary>
    public static bool AutonomousFallback => autonomousFallback.Value;

    public static void Register()
    {
        autonomousEnabled = Register<BooleanSetting, bool>(new BooleanSetting("lootautonomousenabled".ToIdentifier(), true, Label("lootautonomousenabled"))
        {
            ToolTip = Label("lootautonomousenabled_tooltip"),
        });

        autonomousJobs = Register<StringSetting, string>(new StringSetting("lootautonomousjobs".ToIdentifier(), "assistant", Label("lootautonomousjobs"))
        {
            ToolTip = Label("lootautonomousjobs_tooltip"),
            MaxSize = 200,
        });

        autonomousFallback = Register<BooleanSetting, bool>(new BooleanSetting("lootautonomousfallback".ToIdentifier(), true, Label("lootautonomousfallback"))
        {
            ToolTip = Label("lootautonomousfallback_tooltip"),
        });
    }

    private static TSetting Register<TSetting, TValue>(TSetting setting)
        where TSetting : BaseSetting<TValue>
        where TValue : IEquatable<TValue>
    {
        setting.ShowInUI = true;
        setting.SyncMode = SettingSyncMode.ServerAuthority;

        SettingIsAllowedToSetDelegate gameIsAllowedToSet = setting.IsAllowedToSet;
        setting.IsAllowedToSet = IsAllowedToSet;
        restoreGameDelegates.Add(() => setting.IsAllowedToSet = gameIsAllowedToSet);

        Services.Settings.RegisterSetting(setting);
        return setting;
    }

    /// <summary>
    /// Call from <c>Dispose()</c>: puts the game's default delegates back, so the settings page the game may still hold
    /// doesn't keep this assembly alive (see <see cref="ModSettings.ReleaseGameReferences"/>).
    /// </summary>
    public static void ReleaseGameReferences()
    {
        restoreGameDelegates.ForEach(static restore => restore());
        restoreGameDelegates.Clear();
    }

    /// <summary>Same rule as <see cref="ModSettings"/>: the server itself, or clients with "manage round".</summary>
    private static bool IsAllowedToSet(ISetting setting, Client? client)
    {
        return client == null || client.Permissions.HasFlag(ClientPermissions.ManageRound);
    }

    private static LocalizedString Label(string key) => TextManager.Get($"bloat_crewexpanded_setting_{key}");
}
