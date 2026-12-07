using Barotrauma;
using Barotrauma.Networking;
using Barotrauma.Plugins;
using CrewExpanded.Core;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Clean;

/// <summary>
/// Settings of idle cleaning (docs/CLEAN_STAINS.md, decision S4 and rule 7). The game builds the settings UI and saves
/// the values; they work like <see cref="ModSettings"/> (server authority, loaded after <c>OnContentLoaded</c>).
/// </summary>
/// <remarks>
/// Kept apart from <see cref="ModSettings"/> so the orders built in parallel don't all edit one file. The registration
/// helpers below mirror the private ones in <see cref="ModSettings"/>.
/// </remarks>
public static class CleanSettings
{
    private static BooleanSetting autonomousEnabled = null!;
    private static StringSetting autonomousJobs = null!;
    private static BooleanSetting autonomousFallback = null!;
    private static FloatSetting ethanolReserve = null!;

    /// <summary>Puts the game's own delegates back on our settings (see <see cref="ReleaseGameReferences"/>).</summary>
    private static readonly List<Action> restoreGameDelegates = new();

    /// <summary>Idle bots clean stains on their own (S4).</summary>
    public static bool AutonomousEnabled => autonomousEnabled.Value;

    /// <summary>Comma-separated job identifiers that clean when idle (S4).</summary>
    public static string AutonomousJobs => autonomousJobs.Value;

    /// <summary>Any idle bot cleans while no bot with a preferred job is available (S4).</summary>
    public static bool AutonomousFallback => autonomousFallback.Value;

    /// <summary>Idle cleaning only takes ethanol while the sub holds more than this many bottles (rule 7).</summary>
    public static float EthanolReserve => ethanolReserve.Value;

    public static void Register()
    {
        autonomousEnabled = Register<BooleanSetting, bool>(new BooleanSetting("cleanautonomousenabled".ToIdentifier(), true, Label("cleanautonomousenabled"))
        {
            ToolTip = Label("cleanautonomousenabled_tooltip"),
        });

        autonomousJobs = Register<StringSetting, string>(new StringSetting("cleanautonomousjobs".ToIdentifier(), "assistant", Label("cleanautonomousjobs"))
        {
            ToolTip = Label("cleanautonomousjobs_tooltip"),
            MaxSize = 200,
        });

        autonomousFallback = Register<BooleanSetting, bool>(new BooleanSetting("cleanautonomousfallback".ToIdentifier(), true, Label("cleanautonomousfallback"))
        {
            ToolTip = Label("cleanautonomousfallback_tooltip"),
        });

        ethanolReserve = Register<FloatSetting, float>(new FloatSetting("cleanethanolreserve".ToIdentifier(), 3f, Label("cleanethanolreserve"))
        {
            ToolTip = Label("cleanethanolreserve_tooltip"),
            Range = new Vector2(0f, 10f),
            StepValue = 1f,
            UseSlider = true,
        });
        SetLabelFunc(ethanolReserve, static value => $"{MathF.Round(value)}");
    }

    /// <summary>Shows the slider value in a readable unit; the game's own label comes back on unload.</summary>
    private static void SetLabelFunc(FloatSetting setting, Func<float, string> labelFunc)
    {
        Func<float, string> gameLabelFunc = setting.LabelFunc;
        setting.LabelFunc = labelFunc;
        restoreGameDelegates.Add(() => setting.LabelFunc = gameLabelFunc);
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
