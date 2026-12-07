using System.Runtime.CompilerServices;
using Barotrauma;
using Barotrauma.Items.Components;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace SonarExpanded.Display;

/// <summary>
/// M1: lets the nav terminal's zoom slider (and the mouse wheel) go out to <see cref="SonarDisplay.MinZoom"/>,
/// so the display can show twice the terminal's range (D27).
/// </summary>
/// <remarks>
/// The zoom below 1 is purely local and visual. Vanilla code that uses the zoom for anything else is shielded:
/// <list type="bullet">
/// <item>The network writes clamp it to 1 (vanilla writes it as an 8-bit value between 1 and 4 and would
/// corrupt anything lower), and the server's echo does not overwrite the local value.</item>
/// <item>Creature loudness uses zoom 1 (<see cref="Patches.SonarUpdatePatch"/>).</item>
/// <item>The per-frame ping and blip logic runs at zoom 1 (<see cref="SonarPingPatches"/>), so the circular ping
/// keeps exactly its vanilla reach when zoomed out.</item>
/// </list>
/// </remarks>
internal static class ExtendedZoom
{
    // The vanilla slider handler of every slider we took over, so it can be put back when the plugin unloads.
    private static readonly ConditionalWeakTable<GUIScrollBar, GUIScrollBar.OnMovedHandler> originalHandlers = new();

    /// <summary>Set when the player moves the zoom slider or wheel. Read by the HUD patch, which runs around that input.</summary>
    internal static bool ZoomChangedByPlayer;

    public static float ToSliderValue(float zoom) => MathUtils.InverseLerp(SonarDisplay.MinZoom, SonarDisplay.MaxZoom, zoom);

    public static float FromSliderValue(float scroll) => MathHelper.Lerp(SonarDisplay.MinZoom, SonarDisplay.MaxZoom, scroll);

    private static bool IsExtended(Sonar sonar) => sonar.zoomSlider != null && originalHandlers.TryGetValue(sonar.zoomSlider, out _);

    /// <summary>Moves the slider knob to the current zoom with the extended mapping, if it has drifted.</summary>
    public static void SyncSlider(Sonar sonar)
    {
        if (!IsExtended(sonar)) { return; }
        float scroll = ToSliderValue(sonar.zoom);
        if (Math.Abs(sonar.zoomSlider.BarScroll - scroll) > 0.002f)
        {
            // Setting BarScroll only moves the knob; it does not call OnMoved.
            sonar.zoomSlider.BarScroll = scroll;
        }
    }

    private static void Attach(Sonar sonar)
    {
        GUIScrollBar slider = sonar.zoomSlider;
        if (slider == null || slider.OnMoved == null) { return; }

        originalHandlers.AddOrUpdate(slider, slider.OnMoved);
        // Same as vanilla's handler, only with the wider range. The mouse wheel also goes through OnMoved.
        slider.OnMoved = (_, scroll) =>
        {
            sonar.zoom = FromSliderValue(scroll);
            ZoomChangedByPlayer = true;
            if (GameMain.Client != null)
            {
                sonar.unsentChanges = true;
                sonar.correctionTimer = ItemComponent.CorrectionDelay;
            }
            return true;
        };
        slider.BarScroll = ToSliderValue(sonar.zoom);
    }

    /// <summary>Puts the vanilla slider handlers back and returns every sonar to a vanilla zoom (plugin unload).</summary>
    public static void RestoreAll()
    {
        foreach (Sonar sonar in Sonar.SonarList)
        {
            if (sonar.zoomSlider is GUIScrollBar slider && originalHandlers.TryGetValue(slider, out var handler))
            {
                slider.OnMoved = handler;
                originalHandlers.Remove(slider);
                if (sonar.zoom < 1.0f) { sonar.zoom = 1.0f; }
                slider.BarScroll = MathUtils.InverseLerp(1.0f, SonarDisplay.MaxZoom, sonar.zoom);
            }
        }
        ZoomChangedByPlayer = false;
    }

    // CreateGUI runs while the item is being built and again on every resolution change (new slider each time).
    [HarmonyPatch(typeof(Sonar), nameof(Sonar.CreateGUI))]
    private static class CreateGuiPatch
    {
        private static void Postfix(Sonar __instance)
        {
            if (SonarDisplay.IsNavTerminal(__instance)) { Attach(__instance); }
        }
    }

    // Vanilla OnItemLoaded sets the knob with the 1..4 mapping.
    [HarmonyPatch(typeof(Sonar), nameof(Sonar.OnItemLoaded))]
    private static class OnItemLoadedPatch
    {
        private static void Postfix(Sonar __instance) => SyncSlider(__instance);
    }

    [HarmonyPatch(typeof(Sonar), nameof(Sonar.ClientEventWrite))]
    private static class ClientEventWritePatch
    {
        private static void Prefix(Sonar __instance, out float __state)
        {
            __state = __instance.zoom;
            if (__state < 1.0f) { __instance.zoom = 1.0f; }
        }

        private static void Finalizer(Sonar __instance, float __state)
        {
            if (__state < 1.0f && __instance.zoom == 1.0f) { __instance.zoom = __state; }
        }
    }

    // The server echoes the state back (zoom 1, because that is what we sent); keep the local zoom-out.
    // This also covers the delayed corrections, which call the same method later.
    [HarmonyPatch(typeof(Sonar), nameof(Sonar.ClientEventRead))]
    private static class ClientEventReadPatch
    {
        private static void Prefix(Sonar __instance, out float __state) => __state = __instance.zoom;

        private static void Postfix(Sonar __instance, float __state)
        {
            if (__state < 1.0f && __instance.zoom <= 1.0001f) { __instance.zoom = __state; }
            SyncSlider(__instance);
        }
    }
}
