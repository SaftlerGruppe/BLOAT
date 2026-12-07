using Barotrauma;
using Barotrauma.Plugins;
using Microsoft.Xna.Framework.Input;
using SonarExpanded.Core;

namespace SonarExpanded.Controls;

/// <summary>
/// The nav terminal keys (M5), one per-player setting each in the game's settings menu. The game has no API for
/// rebindable plugin keys, so each key is a text setting holding a key name ("F", "Left", "OemComma"; empty for none).
/// </summary>
/// <remarks>
/// Defaults avoid the game's default bindings (WASD steer at the terminal, Shift steers faster, right mouse leaves
/// the terminal). Keys only work while the nav terminal is open and no text box has focus.
/// </remarks>
internal static class KeySettings
{
    private static StringSetting? ping;
    private static StringSetting? toggleDirectional;
    private static StringSetting? rotateLeft;
    private static StringSetting? rotateRight;

    public static void Register()
    {
        ping = Add("ping", "F");
        toggleDirectional = Add("directional", "U");
        rotateLeft = Add("rotateleft", "Left");
        rotateRight = Add("rotateright", "Right");
    }

    public static void Clear()
    {
        ping = toggleDirectional = rotateLeft = rotateRight = null;
    }

    private static StringSetting Add(string name, string defaultKey)
    {
        var setting = new StringSetting($"bloat_sonarexpanded_key_{name}".ToIdentifier(), defaultKey,
            TextManager.Get($"bloat_sonarexpanded_setting_key_{name}"))
        {
            ToolTip = TextManager.Get("bloat_sonarexpanded_setting_key_tooltip"),
            ShowInUI = true,
            // A personal preference: never synced, every player keeps their own.
            SyncMode = SettingSyncMode.NoSync,
            MaxSize = 24
        };
        Services.SettingsService.RegisterSetting(setting);
        return setting;
    }

    public static bool PingHit => Hit(ping);
    public static bool ToggleDirectionalHit => Hit(toggleDirectional);
    public static bool RotateLeftDown => Down(rotateLeft);
    public static bool RotateRightDown => Down(rotateRight);

    private static bool Hit(StringSetting? setting) => TryGetKey(setting, out Keys key) && PlayerInput.KeyHit(key);
    private static bool Down(StringSetting? setting) => TryGetKey(setting, out Keys key) && PlayerInput.KeyDown(key);

    private static bool TryGetKey(StringSetting? setting, out Keys key)
    {
        key = Keys.None;
        string? name = setting?.Value?.Trim();
        if (string.IsNullOrEmpty(name)) { return false; }
        return Enum.TryParse(name, ignoreCase: true, out key) && key != Keys.None;
    }
}
