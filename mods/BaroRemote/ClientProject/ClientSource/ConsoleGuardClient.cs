using System.Reflection;
using Barotrauma;
using BaroRemote.Core;
using HarmonyLib;

namespace BaroRemote;

/// <summary>
/// Keeps an error from opening the debug console on a client.
/// </summary>
/// <remarks>
/// <c>DebugConsole.ThrowError</c> opens the console, and an open console pauses a singleplayer game
/// (<c>GameMain.Update</c>). For someone playing that is a useful alarm. For a round an agent runs or only
/// watches it is a dead stop: time stands still, every tool that needs time fails, each scenario after the
/// first logged error fails with "simulated time is not passing", and only a key press in the game window
/// (F3) gets it going again. The error itself is not hidden: it is in the console when it is opened, in
/// <c>logs_tail</c>, and it still fails the scenario that caused it.
/// A console that was already open stays open, and so does one a person opens with F3.
/// Switched off with <c>bloat_baroremote_keep_console_closed</c>.
/// </remarks>
[HarmonyPatch(typeof(DebugConsole), nameof(DebugConsole.ThrowError),
    typeof(string), typeof(Exception), typeof(ContentPackage), typeof(Assembly), typeof(bool), typeof(bool))]
internal static class ConsoleGuard
{
    private static void Prefix(out bool __state) => __state = DebugConsole.IsOpen;

    private static void Postfix(bool __state)
    {
        if (!__state && RemoteSettings.KeepConsoleClosed) { DebugConsole.IsOpen = false; }
    }
}
