using Barotrauma;
using Barotrauma.Networking;
using Barotrauma.Plugins;

namespace BotSwitcher.Core;

/// <summary>
/// Host-authoritative mod settings exposed in Barotrauma's mod settings UI.
/// </summary>
public static class ModSettings
{
    private static BooleanSetting enabled = null!;
    private static BooleanSetting allowWhenIncapacitated = null!;
    private static BooleanSetting autoReturnOnBotIncapacitated = null!;
    private static BooleanSetting adminsOnly = null!;

    private static readonly List<Action> restoreGameDelegates = new();

    /// <summary>Master toggle for multiplayer bot switching.</summary>
    public static bool Enabled => enabled.Value;

    /// <summary>
    /// When false (default), players cannot switch to a bot while their own original character
    /// is dead, unconscious, or incapacitated (prevents using bots as a free respawn).
    /// </summary>
    public static bool AllowWhenIncapacitated => allowWhenIncapacitated.Value;

    /// <summary>
    /// When true (default), players are automatically returned to their original character if
    /// the bot they are controlling dies, falls unconscious, or becomes incapacitated.
    /// </summary>
    public static bool AutoReturnOnBotIncapacitated => autoReturnOnBotIncapacitated.Value;

    /// <summary>When true, only players with ManageRound or ConsoleCommands permissions may switch to bots.</summary>
    public static bool AdminsOnly => adminsOnly.Value;

    public static void Register()
    {
        enabled = RegisterBool("enabled", true);
        allowWhenIncapacitated = RegisterBool("allowwhenincapacitated", false);
        autoReturnOnBotIncapacitated = RegisterBool("autoreturnonbotincapacitated", true);
        adminsOnly = RegisterBool("admins_only", false);
    }

    private static BooleanSetting RegisterBool(string key, bool defaultValue)
    {
        var setting = new BooleanSetting(key.ToIdentifier(), defaultValue, Label(key))
        {
            ToolTip = Label($"{key}_tooltip"),
            ShowInUI = true,
            SyncMode = SettingSyncMode.ServerAuthority,
        };

        SettingIsAllowedToSetDelegate gameIsAllowedToSet = setting.IsAllowedToSet;
        setting.IsAllowedToSet = IsAllowedToSet;
        restoreGameDelegates.Add(() => setting.IsAllowedToSet = gameIsAllowedToSet);

        Services.Settings.RegisterSetting(setting);
        return setting;
    }

    /// <summary>
    /// Restores the game's default delegates on our setting objects during <c>Dispose()</c>
    /// so open settings menus do not keep this assembly alive after unloading.
    /// </summary>
    public static void ReleaseGameReferences()
    {
        foreach (Action restore in restoreGameDelegates)
        {
            restore();
        }
        restoreGameDelegates.Clear();
    }

    private static bool IsAllowedToSet(ISetting setting, Barotrauma.Networking.Client? client)
    {
        return client == null || client.Permissions.HasFlag(ClientPermissions.ManageRound);
    }

    private static LocalizedString Label(string key) => TextManager.Get($"bloat_botswitcher_setting_{key}");
}
