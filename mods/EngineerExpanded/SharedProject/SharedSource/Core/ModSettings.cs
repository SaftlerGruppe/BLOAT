using Barotrauma;
using Barotrauma.Networking;
using Barotrauma.Plugins;
using Microsoft.Xna.Framework;

namespace EngineerExpanded.Core;

/// <summary>
/// Server-authoritative mod balance settings registered in Barotrauma's Mod Settings menu.
/// </summary>
public static class ModSettings
{
    private static FloatSetting wearRate = null!;
    private static FloatSetting housingResilience = null!;
    private static FloatSetting shockDamage = null!;
    private static FloatSetting repairDuration = null!;

    private static readonly List<Action> RestoreGameDelegates = new();

    /// <summary>Multiplier for slow passive contact/terminal wear over time.</summary>
    public static float WearRate => wearRate.Value;

    /// <summary>Multiplier for sealed-housing tolerance buffers against floods, impacts, and spikes.</summary>
    public static float HousingResilience => housingResilience.Value;

    /// <summary>Multiplier for electrical shock and arc-flash burn damage on live-work mistakes.</summary>
    public static float ShockDamage => shockDamage.Value;

    /// <summary>Multiplier for repair action duration.</summary>
    public static float RepairDuration => repairDuration.Value;

    public static void Register()
    {
        wearRate = RegisterSlider("wearrate", 1.0f, 0.0f, 3.0f, 0.1f);
        housingResilience = RegisterSlider("housingresilience", 1.0f, 0.5f, 3.0f, 0.1f);
        shockDamage = RegisterSlider("shockdamage", 1.0f, 0.0f, 2.0f, 0.1f);
        repairDuration = RegisterSlider("repairduration", 1.0f, 0.5f, 2.5f, 0.1f);
    }

    private static FloatSetting RegisterSlider(string key, float defaultValue, float min, float max, float step)
    {
        var setting = new FloatSetting(key.ToIdentifier(), defaultValue, Label(key))
        {
            ToolTip = Label($"{key}_tooltip"),
            Range = new Vector2(min, max),
            StepValue = step,
            UseSlider = true,
            ShowInUI = true,
            SyncMode = SettingSyncMode.ServerAuthority,
        };

        SettingIsAllowedToSetDelegate gameIsAllowedToSet = setting.IsAllowedToSet;
        setting.IsAllowedToSet = IsAllowedToSet;
        RestoreGameDelegates.Add(() => setting.IsAllowedToSet = gameIsAllowedToSet);

        Func<float, string> gameLabelFunc = setting.LabelFunc;
        setting.LabelFunc = static value => $"{MathF.Round(value * 100f)} %";
        RestoreGameDelegates.Add(() => setting.LabelFunc = gameLabelFunc);

        Services.Settings.RegisterSetting(setting);
        return setting;
    }

    /// <summary>
    /// Restores the game's original delegates so the settings UI never keeps this assembly alive on unload.
    /// </summary>
    public static void ReleaseGameReferences()
    {
        foreach (Action restore in RestoreGameDelegates)
        {
            restore();
        }
        RestoreGameDelegates.Clear();
    }

    private static bool IsAllowedToSet(ISetting setting, Client? client)
    {
        return client == null || client.Permissions.HasFlag(ClientPermissions.ManageRound);
    }

    private static LocalizedString Label(string key) => TextManager.Get($"bloat_engineerexpanded_setting_{key}");
}
