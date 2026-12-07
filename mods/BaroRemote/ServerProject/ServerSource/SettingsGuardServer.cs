using Barotrauma.Networking;
using HarmonyLib;

namespace BaroRemote.Tools;

/// <summary>
/// Keeps test values out of the settings files of other mods.
/// </summary>
/// <remarks>
/// <c>GameServer.Quit</c> writes the settings of every plugin to its file in <c>ModData</c>. A
/// value that mods_settings_set changed and nobody put back yet would be saved as if the host had
/// chosen it. This runs before that and restores what BaroRemote changed.
/// </remarks>
[HarmonyPatch(typeof(GameServer), nameof(GameServer.Quit))]
internal static class RestoreSettingsBeforeQuitPatch
{
    private static void Prefix() => ModSettingsTools.Restore(0);
}
