using Barotrauma;
using Barotrauma.Plugins;

namespace BaroRemote.Core;

/// <summary>
/// Host-side settings, stored by the game's <see cref="ISettingsService"/> in
/// <c>ModData/BaroRemote/BaroRemoteSettings.xml</c> inside the game's save folder.
/// None of them is synced in multiplayer: they describe this machine only.
/// </summary>
public static class RemoteSettings
{
    public const int DefaultPort = 15702;

    private static readonly IntSetting PortSetting =
        new("bloat_baroremote_port".ToIdentifier(), DefaultPort, "BaroRemote: HTTP port (127.0.0.1 only)");

    private static readonly StringSetting TokenSetting =
        new("bloat_baroremote_token".ToIdentifier(), "", "BaroRemote: bearer token (empty = none)");

    private static readonly BooleanSetting AllowMutationsWithPlayersSetting =
        new("bloat_baroremote_allow_mutations_with_players".ToIdentifier(), false, "BaroRemote: allow mutating tools while players are connected");

    private static readonly StringSetting AutoApproveCodePackagesSetting =
        new("bloat_baroremote_auto_approve_code_packages".ToIdentifier(), "", "BaroRemote (dev only): LocalMods code packages to approve automatically, comma-separated");

    public static int Port { get; private set; } = DefaultPort;
    public static string Token { get; private set; } = "";
    public static bool AllowMutationsWithPlayers { get; private set; }
    public static IReadOnlyList<string> AutoApproveCodePackages { get; private set; } = [];

    /// <summary>
    /// Registers the settings and reads the settings file.
    /// </summary>
    /// <remarks>
    /// The game loads plugin settings only after <c>Init()</c> has returned, but the listener is
    /// started inside <c>Init()</c> and needs the port and the token, so the file is read here too.
    /// The values are copied into plain properties because the listener threads read them.
    /// </remarks>
    public static void Load()
    {
        PortSetting.ShowInUI = false;
        TokenSetting.ShowInUI = false;
        AllowMutationsWithPlayersSetting.ShowInUI = true;
        AutoApproveCodePackagesSetting.ShowInUI = false;

        Services.Settings.RegisterSetting(PortSetting);
        Services.Settings.RegisterSetting(TokenSetting);
        Services.Settings.RegisterSetting(AllowMutationsWithPlayersSetting);
        Services.Settings.RegisterSetting(AutoApproveCodePackagesSetting);

        try
        {
            Services.Settings.Load();
        }
        catch (Exception e)
        {
            Services.DebugConsole.ThrowError("Could not read the settings file, using defaults.", e);
        }

        Port = PortSetting.Value is > 0 and < 65536 ? PortSetting.Value : DefaultPort;
        Token = TokenSetting.Value.Trim();
        AllowMutationsWithPlayers = AllowMutationsWithPlayersSetting.Value;
        AutoApproveCodePackages = AutoApproveCodePackagesSetting.Value
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    public static string SettingsFolder => Services.Settings.SaveFolder;
}
