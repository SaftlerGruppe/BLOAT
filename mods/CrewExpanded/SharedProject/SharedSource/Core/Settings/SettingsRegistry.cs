using Barotrauma;
using Barotrauma.Networking;
using Barotrauma.Plugins;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Core.Settings;

/// <summary>A heading on the settings page: one per order, plus one for what every order shares.</summary>
/// <remarks>An order's heading is the order's own name from the game's texts (<c>ordername.*</c>), so the settings page
/// always says exactly what the order menu says, also in other languages. An order that is an option of another menu
/// entry (Cleanup Items, since 1.9.0) is headed "entry: option", with the option name from <c>orderoptions.*</c>. <c>bloat_crewexpanded_settinggroup_{Key}_description</c>
/// is the line under the heading; the shared group's heading is <c>bloat_crewexpanded_settinggroup_{Key}</c>.</remarks>
public sealed class SettingGroup
{
    /// <summary>Not a record: a record's generated <c>Deconstruct</c> method would clash with the Deconstruct heading.</summary>
    private SettingGroup(string key, string? orderIdentifier = null, string? option = null)
    {
        Key = key;
        OrderIdentifier = orderIdentifier;
        Option = option;
    }

    public string Key { get; }

    /// <summary>The order this heading belongs to; null for the shared group.</summary>
    public string? OrderIdentifier { get; }

    /// <summary>The option of <see cref="OrderIdentifier"/> this heading belongs to; null for a whole order.</summary>
    public string? Option { get; }

    /// <summary>The text tag of the heading.</summary>
    public string HeadingTag => OrderIdentifier != null ? $"ordername.{OrderIdentifier}" : $"bloat_crewexpanded_settinggroup_{Key}";

    public static readonly SettingGroup General = new("general");
    public static readonly SettingGroup Restock = new("restock", "loaditems");
    public static readonly SettingGroup Mine = new("mine", "bloat_crewexpanded_minenearby");
    public static readonly SettingGroup Clean = new("clean", "cleanupitems", "stains");
    public static readonly SettingGroup Deconstruct = new("deconstruct", "deconstructitems");
    public static readonly SettingGroup Recycle = new("recycle", "bloat_crewexpanded_recycle");
    public static readonly SettingGroup Loot = new("loot", "cleanupitems", "items");
    public static readonly SettingGroup Sort = new("sort", "cleanupitems", "storage");
    public static readonly SettingGroup Gunnery = new("gunnery", "operateweapons");
    public static readonly SettingGroup Helm = new("helm", "steer");

    /// <summary>The order of the headings on the settings page: as in the order menu (Maintenance, Operate, Movement).</summary>
    public static readonly IReadOnlyList<SettingGroup> All = [General, Restock, Loot, Clean, Sort, Deconstruct, Recycle, Gunnery, Helm, Mine];

    /// <summary>The text tag listing the option names of <see cref="OrderIdentifier"/>, when the heading is an option.</summary>
    public string? OptionsTag => Option != null ? $"orderoptions.{OrderIdentifier}" : null;

    public LocalizedString Heading => Option != null && OrderPrefab.Prefabs.TryGet(OrderIdentifier!.ToIdentifier(), out OrderPrefab? order)
        // The game splits the option names at commas without trimming; our texts put a space after each comma.
        ? TextManager.Get(HeadingTag) + ": " + order!.GetOptionName(Option).Value.Trim()
        : TextManager.Get(HeadingTag);
    public LocalizedString Description => TextManager.Get($"bloat_crewexpanded_settinggroup_{Key}_description");
}

/// <summary>One registered setting, with where the settings page shows it.</summary>
public sealed record SettingEntry(ISetting Setting, SettingGroup Group, bool Advanced, string Key)
{
    public LocalizedString Label => SettingsRegistry.Text(Key);
    public LocalizedString ToolTip => SettingsRegistry.Text($"{Key}_tooltip");
}

/// <summary>
/// Registers the mod's settings with the game, one place for every order, and remembers which heading each belongs
/// to so the settings page (client only) can group them.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>The game builds each setting's controls, saves the values and syncs them; we only lay out the page.</item>
/// <item>Identifiers are the keys in players' saved settings and in the test scenarios: never rename one, or saved
/// values silently go back to their defaults.</item>
/// <item>Every setting uses <see cref="SettingSyncMode.ServerAuthority"/>: in multiplayer the server's values apply,
/// and clients with "manage round" may change them.</item>
/// <item>Values load after <c>OnContentLoaded</c> and there's no change event: read them when needed.</item>
/// </list>
/// </remarks>
public static class SettingsRegistry
{
    private static readonly List<SettingEntry> entries = new();

    /// <summary>Puts the game's own delegates back on our settings (see <see cref="ReleaseGameReferences"/>).</summary>
    private static readonly List<Action> restoreGameDelegates = new();

    /// <summary>Every registered setting, in registration order (which is also the order within a heading).</summary>
    public static IReadOnlyList<SettingEntry> Entries => entries;

    public static BoolOption Bool(SettingGroup group, string id, bool defaultValue, bool advanced = false)
    {
        var setting = new BooleanSetting(id.ToIdentifier(), defaultValue, Text(id)) { ToolTip = Text($"{id}_tooltip") };
        Register<BooleanSetting, bool>(setting, group, advanced, id);
        return new BoolOption(setting);
    }

    public static TextOption Text(SettingGroup group, string id, string defaultValue, bool advanced = false)
    {
        var setting = new StringSetting(id.ToIdentifier(), defaultValue, Text(id)) { ToolTip = Text($"{id}_tooltip"), MaxSize = 200 };
        Register<StringSetting, string>(setting, group, advanced, id);
        return new TextOption(setting);
    }

    /// <summary>A slider. <paramref name="format"/> shows the value in a readable unit next to it.</summary>
    public static FloatOption Float(SettingGroup group, string id, float defaultValue, float min, float max, float step,
        SettingUnit format, bool advanced = false)
    {
        var setting = new FloatSetting(id.ToIdentifier(), defaultValue, Text(id))
        {
            ToolTip = Text($"{id}_tooltip"),
            Range = new Vector2(min, max),
            StepValue = step,
            UseSlider = true,
        };
        Func<float, string> gameLabelFunc = setting.LabelFunc;
        setting.LabelFunc = format.Format;
        restoreGameDelegates.Add(() => setting.LabelFunc = gameLabelFunc);
        Register<FloatSetting, float>(setting, group, advanced, id);
        return new FloatOption(setting);
    }

    private static void Register<TSetting, TValue>(TSetting setting, SettingGroup group, bool advanced, string key)
        where TSetting : BaseSetting<TValue>
        where TValue : IEquatable<TValue>
    {
        // The settings page is drawn by our own layout (SettingsPage, client), which shows each setting itself.
        setting.ShowInUI = true;
        setting.SyncMode = SettingSyncMode.ServerAuthority;

        SettingIsAllowedToSetDelegate gameIsAllowedToSet = setting.IsAllowedToSet;
        setting.IsAllowedToSet = IsAllowedToSet;
        restoreGameDelegates.Add(() => setting.IsAllowedToSet = gameIsAllowedToSet);

        Services.Settings.RegisterSetting(setting);
        entries.Add(new SettingEntry(setting, group, advanced, key));
    }

    /// <summary>
    /// Call from <c>Dispose()</c>. Puts the game's default delegates back on our setting objects, so nothing the game
    /// may still hold after unloading points into this assembly.
    /// </summary>
    /// <remarks>
    /// The settings menu keeps the mod settings page (and with it our setting objects) until it closes. When the mod is
    /// disabled from that menu, our <c>IsAllowedToSet</c> and <c>LabelFunc</c> delegates would otherwise keep this
    /// assembly alive and the game would warn that the plugin could not be fully unloaded.
    /// </remarks>
    public static void ReleaseGameReferences()
    {
        restoreGameDelegates.ForEach(static restore => restore());
        restoreGameDelegates.Clear();
        entries.Clear();
    }

    /// <summary>
    /// The server itself (no client) may always change settings; in multiplayer, clients need the "manage round"
    /// permission. Without this, the game's default lets no client change them at all.
    /// </summary>
    private static bool IsAllowedToSet(ISetting setting, Client? client)
    {
        return client == null || client.Permissions.HasFlag(ClientPermissions.ManageRound);
    }

    public static LocalizedString Text(string key) => TextManager.Get($"bloat_crewexpanded_setting_{key}");

    /// <summary>Text keys a setting or heading uses that no loaded text file defines (for the settings test).</summary>
    public static IEnumerable<string> MissingTexts()
    {
        foreach (SettingEntry entry in entries)
        {
            foreach (string key in new[] { entry.Key, $"{entry.Key}_tooltip" })
            {
                if (!TextManager.ContainsTag($"bloat_crewexpanded_setting_{key}")) { yield return $"bloat_crewexpanded_setting_{key}"; }
            }
        }
        foreach (SettingGroup group in SettingGroup.All)
        {
            foreach (string? tag in new[] { group.HeadingTag, group.OptionsTag, $"bloat_crewexpanded_settinggroup_{group.Key}_description" })
            {
                if (tag != null && !TextManager.ContainsTag(tag)) { yield return tag; }
            }
        }
    }
}

/// <summary>How a slider shows its value.</summary>
public sealed class SettingUnit
{
    public static readonly SettingUnit Percent = new(static value => $"{MathF.Round(value * 100f)} %");
    public static readonly SettingUnit Meters = new(static value => $"{MathF.Round(value)} m");
    public static readonly SettingUnit Seconds = new(static value => $"{MathF.Round(value)} s");
    public static readonly SettingUnit Count = new(static value => $"{MathF.Round(value)}");
    public static readonly SettingUnit MetersPerSecond = new(static value => $"{value:0.0} m/s");

    private readonly Func<float, string> format;

    private SettingUnit(Func<float, string> format) { this.format = format; }

    public string Format(float value) => format(value);
}

/// <summary>A registered on/off setting.</summary>
public sealed class BoolOption(BooleanSetting setting)
{
    public bool Value => setting.Value;
}

/// <summary>A registered text setting.</summary>
public sealed class TextOption(StringSetting setting)
{
    public string Value => setting.Value;
}

/// <summary>A registered slider.</summary>
public sealed class FloatOption(FloatSetting setting)
{
    public float Value => setting.Value;
}
