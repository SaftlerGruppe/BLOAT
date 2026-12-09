using System.Globalization;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Barotrauma;
using Barotrauma.Plugins;
using BaroRemote.Core;

namespace BaroRemote.Tools;

/// <summary>
/// Reads and changes the plugin settings of other mods, so a test can run a mod under a setting
/// without a human opening the settings menu.
/// </summary>
/// <remarks>
/// <para>
/// What was read in the game's source (1.15.34.1, <c>Plugins/Services/Implementation/SettingsService</c>):
/// <c>PluginServiceProvider.GetService&lt;ISettingsService&gt;()</c> is scoped to the calling
/// assembly, so the public API gives a plugin its own settings only. The game keeps every
/// plugin's service in the internal list <c>PluginData.SettingsServices</c>, which is what its own
/// settings menu and its networking walk. This class reads that list through the publicized
/// reference assemblies (the same access the rest of BaroRemote uses, no reflection) and from
/// there on uses the public <see cref="ISetting"/> / <see cref="BaseSetting{T}"/> members only.
/// </para>
/// <para>
/// Multiplayer: <c>BaseSetting.Set</c> marks the setting dirty and the server sends dirty settings
/// whose <c>SyncMode</c> is not <c>NoSync</c> to all clients on its next update. On a dedicated
/// server the caller is the server itself, which <c>IsAllowedToSet</c> always permits. A client
/// connected to a server is stopped earlier, by the guard for mutating tools.
/// </para>
/// <para>
/// No file is touched here. The game itself writes all plugin settings to <c>ModData</c> when a
/// server shuts down cleanly, so every change made here is remembered and put back: at the end of
/// the scenario that made it, and when BaroRemote unloads.
/// </para>
/// </remarks>
public static class ModSettingsTools
{
    /// <summary>A change made through mods_settings_set, with the state to put back.</summary>
    private sealed record Change(string Package, Identifier Setting, XElement Original);

    private static readonly List<Change> Changes = [];

    public static ToolDef[] Create() =>
    [
        ToolDef.Sync(
            "mods_settings_get",
            "Lists the plugin settings of another mod (a code package that registered settings with the game's settings " +
            "service): identifier, type, value, default and how the setting is synced in multiplayer. With \"setting\" it " +
            "returns just that one. The mod must be enabled and its plugin loaded.",
            """
            {"type":"object","properties":{
              "package":{"type":"string","description":"Package name as in mods_list."},
              "setting":{"type":"string","description":"Setting identifier. Omit to list all."}
            },"required":["package"],"additionalProperties":false}
            """,
            Get),

        ToolDef.Sync(
            "mods_settings_set",
            "Changes one plugin setting of another mod in the running game, the way the game's own settings menu does. " +
            "In multiplayer the server sends the new value to clients unless the setting is not synced. Nothing is " +
            "written to disk by this call, and the change is put back when the scenario that made it ends or when " +
            "BaroRemote unloads. reset=true sets the default. BaroRemote's own settings cannot be changed this way. " +
            "A mod that copies a setting once at startup will not notice the change.",
            """
            {"type":"object","properties":{
              "package":{"type":"string","description":"Package name as in mods_list."},
              "setting":{"type":"string","description":"Setting identifier as in mods_settings_get."},
              "value":{"type":["string","number","boolean"],"description":"New value."},
              "reset":{"type":"boolean","default":false,"description":"Set the default value instead of \"value\"."}
            },"required":["package","setting"],"additionalProperties":false}
            """,
            Set, mutating: true),
    ];

    private static List<ISetting> SettingsOf(string packageName, out ContentPackage package)
    {
        ContentPackage? found = ContentPackageManager.EnabledPackages.All
            .FirstOrDefault(p => p.Name.Equals(packageName, StringComparison.OrdinalIgnoreCase));
        if (found == null)
        {
            throw new ToolException($"No enabled package named \"{packageName}\". See mods_list.");
        }
        if (found == Services.Settings.ContentPackage)
        {
            throw new ToolException("BaroRemote's own settings are read from its settings file when it loads and are not available through this tool.");
        }

        package = found;
        List<ISetting> settings = PluginData.SettingsServices
            .Where(service => service.ContentPackage == found)
            .SelectMany(service => service.RegisteredSettings)
            .ToList();
        if (settings.Count == 0)
        {
            throw new ToolException($"\"{found.Name}\" has no plugin settings: it has no loaded plugin, or its plugin registers none.");
        }
        return settings;
    }

    private static ISetting Find(List<ISetting> settings, string package, string identifier)
        => settings.FirstOrDefault(s => s.Identifier == identifier)
           ?? throw new ToolException($"\"{package}\" has no setting \"{identifier}\". Settings: {string.Join(", ", settings.Select(s => s.Identifier.Value))}.");

    private static XElement Snapshot(ISetting setting)
    {
        var element = new XElement("Setting");
        setting.Save(element);
        return element;
    }

    private static JsonNode? ValueOf(ISetting setting) => setting switch
    {
        BaseSetting<bool> b => b.Value,
        BaseSetting<int> i => i.Value,
        BaseSetting<float> f => JsonUtil.R(f.Value, 4),
        BaseSetting<string> s => s.Value,
        // A setting type a mod wrote itself: show what it would save.
        _ => Snapshot(setting).Attribute("value")?.Value,
    };

    private static JsonObject Describe(ISetting setting)
    {
        var json = new JsonObject
        {
            ["identifier"] = setting.Identifier.Value,
            ["type"] = setting.GetType().Name,
            ["value"] = ValueOf(setting),
            ["sync"] = setting.SyncMode.ToString(),
        };
        switch (setting)
        {
            case BaseSetting<bool> b: json["default"] = b.DefaultValue; break;
            case IntSetting i: json["default"] = i.DefaultValue; json["min"] = i.Range.X; json["max"] = i.Range.Y; break;
            case BaseSetting<int> i: json["default"] = i.DefaultValue; break;
            case FloatSetting f: json["default"] = JsonUtil.R(f.DefaultValue, 4); json["min"] = JsonUtil.R(f.Range.X, 4); json["max"] = JsonUtil.R(f.Range.Y, 4); break;
            case BaseSetting<float> f: json["default"] = JsonUtil.R(f.DefaultValue, 4); break;
            case BaseSetting<string> s: json["default"] = s.DefaultValue; break;
        }
        return json;
    }

    private static JsonObject Get(JsonObject args)
    {
        List<ISetting> settings = SettingsOf(Args.RequiredStr(args, "package"), out ContentPackage package);
        if (Args.Str(args, "setting") is { } identifier) { settings = [Find(settings, package.Name, identifier)]; }

        var list = new JsonArray();
        foreach (ISetting setting in settings) { list.Add(Describe(setting)); }
        return new JsonObject { ["package"] = package.Name, ["settings"] = list };
    }

    private static JsonObject Set(JsonObject args)
    {
        List<ISetting> settings = SettingsOf(Args.RequiredStr(args, "package"), out ContentPackage package);
        ISetting setting = Find(settings, package.Name, Args.RequiredStr(args, "setting"));
        bool reset = Args.Bool(args, "reset") ?? false;
        if (!reset && args["value"] is not JsonValue)
        {
            throw new ToolException("Pass \"value\" (a string, a number or true/false) or reset=true.");
        }

        JsonNode? before = ValueOf(setting);
        XElement original = Snapshot(setting);

        if (reset)
        {
            setting.ResetToDefault();
            MarkChanged(setting);
        }
        else
        {
            Apply(setting, Args.ScalarToString((JsonValue)args["value"]!));
        }
        Changes.Add(new Change(package.Name, setting.Identifier, original));

        JsonObject result = Describe(setting);
        result["package"] = package.Name;
        result["old"] = before;
        result["reaches_clients"] = GameMain.NetworkMember == null ? "not_needed (singleplayer)"
            : setting.SyncMode == SettingSyncMode.NoSync ? "no (the setting is not synced)"
            : "yes (sent by the server on its next update)";
        result["note"] = "In memory only. Put back when the scenario ends or BaroRemote unloads.";
        return result;
    }

    private static void Apply(ISetting setting, string text)
    {
        switch (setting)
        {
            case BaseSetting<bool> b:
                if (!bool.TryParse(text, out bool flag)) { throw Invalid(setting, text, "true or false"); }
                b.Set(flag);
                RequireApplied(b, flag);
                break;

            case BaseSetting<int> i:
                if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number)) { throw Invalid(setting, text, "a whole number"); }
                if (i is IntSetting ranged && (number < ranged.Range.X || number > ranged.Range.Y)) { throw Invalid(setting, text, $"a whole number from {ranged.Range.X} to {ranged.Range.Y}"); }
                i.Set(number);
                RequireApplied(i, number);
                break;

            case BaseSetting<float> f:
                if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float real) || !float.IsFinite(real)) { throw Invalid(setting, text, "a number"); }
                if (f is FloatSetting rangedFloat && (real < rangedFloat.Range.X || real > rangedFloat.Range.Y))
                {
                    throw Invalid(setting, text, $"a number from {rangedFloat.Range.X.ToString(CultureInfo.InvariantCulture)} to {rangedFloat.Range.Y.ToString(CultureInfo.InvariantCulture)}");
                }
                f.Set(real);
                RequireApplied(f, real);
                break;

            case BaseSetting<string> s:
                if (s is StringSetting sized && text.Length > sized.MaxSize) { throw Invalid(setting, text, $"at most {sized.MaxSize} characters"); }
                s.Set(text);
                RequireApplied(s, text);
                break;

            default:
                // A setting type of the mod's own: it can only take the form it saves itself.
                var element = new XElement("Setting");
                element.SetAttributeValue("value", text);
                setting.Load(element);
                MarkChanged(setting);
                break;
        }
    }

    private static ToolException Invalid(ISetting setting, string text, string expected)
        => new($"\"{text}\" is not a valid value for {setting.Identifier} ({setting.GetType().Name}): expected {expected}.");

    /// <summary><c>BaseSetting.Set</c> returns silently when the setting's own rule forbids the change.</summary>
    private static void RequireApplied<T>(BaseSetting<T> setting, T wanted) where T : IEquatable<T>
    {
        if (!setting.Value.Equals(wanted))
        {
            throw new ToolException($"The game did not accept the change of {setting.Identifier}: the setting's IsAllowedToSet rule refused it.");
        }
    }

    /// <summary>For the paths that do not go through <c>BaseSetting.Set</c>, which marks the setting itself.</summary>
    private static void MarkChanged(ISetting setting)
    {
        if (GameMain.NetworkMember != null && setting.SyncMode != SettingSyncMode.NoSync) { setting.IsDirty = true; }
    }

    /// <summary>
    /// Sets every plugin setting of an enabled package to its default, as <c>mods_settings_set</c> with reset=true does
    /// for one, so <see cref="Restore"/> puts the previous values back. Scenarios start from here: the values the game
    /// loaded come from the host's own settings file (<c>ModData</c>, shared with the game client on the same machine),
    /// and a test must not depend on what a player chose there. Returns the identifiers that were not at their default.
    /// Nothing for BaroRemote itself, an unknown package or one without plugin settings.
    /// </summary>
    public static List<string> ResetToDefaults(string packageName)
    {
        var changed = new List<string>();
        ContentPackage? package = ContentPackageManager.EnabledPackages.All
            .FirstOrDefault(p => p.Name.Equals(packageName, StringComparison.OrdinalIgnoreCase));
        if (package == null || package == Services.Settings.ContentPackage) { return changed; }
        foreach (ISetting setting in PluginData.SettingsServices
                     .Where(service => service.ContentPackage == package)
                     .SelectMany(service => service.RegisteredSettings))
        {
            XElement original = Snapshot(setting);
            setting.ResetToDefault();
            if (XNode.DeepEquals(original, Snapshot(setting))) { continue; }
            MarkChanged(setting);
            Changes.Add(new Change(package.Name, setting.Identifier, original));
            changed.Add(setting.Identifier.Value);
        }
        return changed;
    }

    /// <summary>A position in the list of changes, to undo everything made after it.</summary>
    public static int Mark() => Changes.Count;

    /// <summary>
    /// Puts back the settings changed since <paramref name="mark"/>, newest first.
    /// Returns what could not be put back.
    /// </summary>
    public static List<string> Restore(int mark)
    {
        var problems = new List<string>();
        for (int i = Changes.Count - 1; i >= Math.Max(mark, 0); i--)
        {
            Change change = Changes[i];
            Changes.RemoveAt(i);
            try
            {
                ISetting? setting = PluginData.SettingsServices
                    .Where(service => service.ContentPackage.Name == change.Package)
                    .SelectMany(service => service.RegisteredSettings)
                    .FirstOrDefault(s => s.Identifier == change.Setting);

                // A mod that was unloaded since took its settings along; they come back from its file.
                if (setting == null) { continue; }
                setting.Load(change.Original);
                MarkChanged(setting);
            }
            catch (Exception e)
            {
                problems.Add($"Could not restore {change.Package}/{change.Setting}: {e.Message}");
            }
        }
        return problems;
    }
}
