using Barotrauma;
using Barotrauma.Networking;
using Barotrauma.Plugins;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Core;

/// <summary>
/// The mod's settings. The game builds the settings UI and saves the values.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Values are loaded after <c>OnContentLoaded</c>, so read them only when needed (there is no change event).</item>
/// <item>All settings use <see cref="SettingSyncMode.ServerAuthority"/>: in multiplayer the server's values apply.</item>
/// </list>
/// </remarks>
public static class ModSettings
{
    private static BooleanSetting autonomousEnabled = null!;
    private static StringSetting autonomousJobs = null!;
    private static BooleanSetting autonomousFallback = null!;
    private static FloatSetting restockThreshold = null!;
    private static BooleanSetting restockStoredDivingGear = null!;
    private static BooleanSetting restockDevices = null!;

    /// <summary>Puts the game's own delegates back on our settings (see <see cref="ReleaseGameReferences"/>).</summary>
    private static readonly List<Action> restoreGameDelegates = new();

    /// <summary>Idle bots restock on their own (plan D4).</summary>
    public static bool AutonomousEnabled => autonomousEnabled.Value;

    /// <summary>Comma-separated job identifiers that restock when idle (plan D6).</summary>
    public static string AutonomousJobs => autonomousJobs.Value;

    /// <summary>Any idle bot restocks while no bot with a preferred job is available (plan D6).</summary>
    public static bool AutonomousFallback => autonomousFallback.Value;

    /// <summary>Stored gear and devices below this condition fraction get a fresh tank or cell (plan G3).</summary>
    public static float RestockThreshold => restockThreshold.Value;

    /// <summary>Plan G1.</summary>
    public static bool RestockStoredDivingGear => restockStoredDivingGear.Value;

    /// <summary>Plan G2.</summary>
    public static bool RestockDevices => restockDevices.Value;

    public static void Register()
    {
        autonomousEnabled = Register<BooleanSetting, bool>(new BooleanSetting("autonomousenabled".ToIdentifier(), true, Label("autonomousenabled"))
        {
            ToolTip = Label("autonomousenabled_tooltip"),
        });

        autonomousJobs = Register<StringSetting, string>(new StringSetting("autonomousjobs".ToIdentifier(), "assistant", Label("autonomousjobs"))
        {
            ToolTip = Label("autonomousjobs_tooltip"),
            MaxSize = 200,
        });

        autonomousFallback = Register<BooleanSetting, bool>(new BooleanSetting("autonomousfallback".ToIdentifier(), true, Label("autonomousfallback"))
        {
            ToolTip = Label("autonomousfallback_tooltip"),
        });

        restockThreshold = Register<FloatSetting, float>(new FloatSetting("restockthreshold".ToIdentifier(), 0.25f, Label("restockthreshold"))
        {
            ToolTip = Label("restockthreshold_tooltip"),
            Range = new Vector2(0.05f, 0.95f),
            StepValue = 0.05f,
            UseSlider = true,
        });
        Func<float, string> gameLabelFunc = restockThreshold.LabelFunc;
        restockThreshold.LabelFunc = static value => $"{MathF.Round(value * 100f)} %";
        restoreGameDelegates.Add(() => restockThreshold.LabelFunc = gameLabelFunc);

        restockStoredDivingGear = Register<BooleanSetting, bool>(new BooleanSetting("restockstoreddivinggear".ToIdentifier(), true, Label("restockstoreddivinggear"))
        {
            ToolTip = Label("restockstoreddivinggear_tooltip"),
        });

        restockDevices = Register<BooleanSetting, bool>(new BooleanSetting("restockdevices".ToIdentifier(), true, Label("restockdevices"))
        {
            ToolTip = Label("restockdevices_tooltip"),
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
    /// Call from <c>Dispose()</c>. Puts the game's default delegates back on our setting objects, so nothing
    /// the game may still hold after unloading points into this assembly.
    /// </summary>
    /// <remarks>
    /// The settings menu keeps the mod settings page (and with it our setting objects) until it closes.
    /// When the mod is disabled from that menu, our <c>IsAllowedToSet</c> and <c>LabelFunc</c> delegates would
    /// otherwise keep this assembly alive and the game would warn that the plugin could not be fully unloaded.
    /// </remarks>
    public static void ReleaseGameReferences()
    {
        restoreGameDelegates.ForEach(static restore => restore());
        restoreGameDelegates.Clear();
    }

    /// <summary>
    /// The server itself (no client) may always change settings; in multiplayer, clients need the
    /// "manage round" permission. Without this, the game's default lets no client change them at all.
    /// </summary>
    private static bool IsAllowedToSet(ISetting setting, Client? client)
    {
        return client == null || client.Permissions.HasFlag(ClientPermissions.ManageRound);
    }

    private static LocalizedString Label(string key) => TextManager.Get($"bloat_crewexpanded_setting_{key}");
}
