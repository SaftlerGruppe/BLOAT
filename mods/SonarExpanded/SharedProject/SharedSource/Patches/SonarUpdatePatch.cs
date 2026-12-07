using Barotrauma.Items.Components;
using HarmonyLib;

namespace SonarExpanded.Patches;

/// <summary>
/// Keeps how loud a ping is to creatures exactly vanilla while the display is zoomed out past vanilla's limit.
/// </summary>
/// <remarks>
/// <see cref="Sonar.Update"/> makes the terminal's AI target louder as a ping spreads, using
/// <c>Range * State / zoom</c>. Our extended zoom goes below 1 (display only), which would make pings
/// reach creatures faster. Only a client can zoom below 1, but in singleplayer that client also runs the
/// creature AI, so the zoom is held at 1 for the duration of the call.
/// </remarks>
[HarmonyPatch(typeof(Sonar), nameof(Sonar.Update))]
internal static class SonarUpdatePatch
{
    private static void Prefix(Sonar __instance, out float __state)
    {
        __state = __instance.zoom;
        if (__state < 1.0f) { __instance.zoom = 1.0f; }
    }

    // A finalizer also runs when Update throws, so the display zoom is never lost.
    private static void Finalizer(Sonar __instance, float __state)
    {
        if (__state < 1.0f && __instance.zoom == 1.0f) { __instance.zoom = __state; }
    }
}
