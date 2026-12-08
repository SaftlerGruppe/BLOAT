using Barotrauma;
using Barotrauma.Items.Components;
using EngineerExpanded.Core;
using EngineerExpanded.Simulation;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace EngineerExpanded.UI;

/// <summary>
/// Replaces vanilla HP durability coloring on the Status Monitor's Electrical View with
/// severity-only status colors (Green / Yellow / Orange / Red) without spoiling exact faults.
/// </summary>
[HarmonyPatch(typeof(MiniMap), "UpdateElectricalView")]
internal static class StatusMonitorPatch
{
    [HarmonyPostfix]
    private static void ApplySeverityIndicators(MiniMap __instance)
    {
        if (__instance.item.Submarine == null || !__instance.HasPower) { return; }
        if (__instance.electricalMapComponents == null || __instance.electricalChildren == null) { return; }

        foreach ((MapEntity entity, MiniMapGUIComponent miniMapGuiComponent) in __instance.electricalMapComponents)
        {
            if (entity is not Item it || entity.Removed) { continue; }
            if (!__instance.electricalChildren.TryGetValue(miniMapGuiComponent, out GUIComponent? component) || component == null) { continue; }
            if (!miniMapGuiComponent.RectComponent.Visible) { continue; }
            if (!ElectricalDeviceRegistry.TryGet(it, out ElectricalDeviceState state)) { continue; }

            Color color = GetSeverityColor(state.Severity);

            if (GUI.MouseOn == component)
            {
                LocalizedString line1 = string.Empty;
                LocalizedString line2 = string.Empty;

                if (it.GetComponent<PowerContainer>() is { } battery)
                {
                    int batteryCapacity = (int)(battery.Charge / Math.Max(battery.GetCapacity(), 1.0f) * 100f);
                    line2 = TextManager.GetWithVariable("statusmonitor.battery.tooltip", "[amount]", batteryCapacity.ToString());
                }
                else if (it.GetComponent<PowerTransfer>() is { } powerTransfer)
                {
                    int current = 0, load = 0;
                    if (powerTransfer.PowerConnections.Count > 0 && powerTransfer.PowerConnections[0].Grid != null)
                    {
                        current = (int)powerTransfer.PowerConnections[0].Grid.Power;
                        load = (int)powerTransfer.PowerConnections[0].Grid.Load;
                    }

                    line1 = TextManager.GetWithVariable("statusmonitor.junctionpower.tooltip", "[amount]", current.ToString())
                        .Fallback(TextManager.GetWithVariable("statusmonitor.junctioncurrent.tooltip", "[amount]", current.ToString()));
                    line2 = TextManager.GetWithVariables("statusmonitor.junctionload.tooltip",
                        ("[amount]", load.ToString()),
                        ("[load]", load.ToString()));
                }

                LocalizedString line3 = GetSeverityText(state.Severity);
                __instance.SetTooltip(component.Rect.Center, it.Prefab.Name, line1, line2, line3, line3Color: color);
                component.Color = component.OutlineColor = Color.White;
            }
            else
            {
                component.Color = component.OutlineColor = color;
            }
        }
    }

    public static Color GetSeverityColor(FaultSeverity severity) => severity switch
    {
        FaultSeverity.Healthy => GUIStyle.Green,
        FaultSeverity.Advisory => Color.Yellow,
        FaultSeverity.Degraded => GUIStyle.Orange,
        FaultSeverity.Critical => GUIStyle.Red,
        _ => GUIStyle.Green,
    };

    private static LocalizedString GetSeverityText(FaultSeverity severity) => severity switch
    {
        FaultSeverity.Healthy => TextManager.Get("bloat_engineerexpanded_status_healthy"),
        FaultSeverity.Advisory => TextManager.Get("bloat_engineerexpanded_status_advisory"),
        FaultSeverity.Degraded => TextManager.Get("bloat_engineerexpanded_status_degraded"),
        FaultSeverity.Critical => TextManager.Get("bloat_engineerexpanded_status_critical"),
        _ => TextManager.Get("bloat_engineerexpanded_status_healthy"),
    };
}
