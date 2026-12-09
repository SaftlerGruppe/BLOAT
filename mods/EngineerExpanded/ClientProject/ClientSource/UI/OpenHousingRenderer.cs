using Barotrauma;
using Barotrauma.Items.Components;
using EngineerExpanded.Core;
using EngineerExpanded.Simulation;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace EngineerExpanded.UI;

/// <summary>
/// Renders clearly visible in-world cues whenever an electrical device's housing is left open:
/// an exposed interior bay + swung-open cover directly on the item sprite, plus a floating
/// screen-space warning badge nearby.
/// </summary>
[HarmonyPatch]
internal static class OpenHousingRenderer
{
    private const float BadgeVisibleDistance = 520.0f;

    [HarmonyPatch(typeof(Repairable), nameof(Repairable.Draw))]
    [HarmonyPostfix]
    private static void DrawExposedInterior(Repairable __instance, SpriteBatch spriteBatch, bool editing)
    {
        if (editing) { return; }
        Item item = __instance.Item;
        if (item == null || item.Removed || item.IsHidden) { return; }
        if (!ElectricalDeviceRegistry.TryGet(item, out ElectricalDeviceState state) || !state.HousingOpen) { return; }

        int bayW = Math.Clamp((int)(item.Rect.Width * 0.46f), 22, 58);
        int bayH = Math.Clamp((int)(item.Rect.Height * 0.46f), 22, 58);
        int cx = (int)item.DrawPosition.X;
        int cy = (int)(-item.DrawPosition.Y);

        var bay = new Rectangle(cx - bayW / 2, cy - bayH / 2, bayW, bayH);
        float pulse = 0.5f + 0.5f * MathF.Sin((float)Timing.TotalTime * 6.0f);
        Color cautionBorder = Color.Lerp(Color.Orange, Color.Yellow, pulse);

        // Recessed dark interior bay
        GUI.DrawRectangle(spriteBatch, bay, new Color(14, 18, 22, 245), isFilled: true);

        // Copper busbar + red/blue leads inside the cavity
        int barY = bay.Y + (int)(bay.Height * 0.35f);
        GUI.DrawRectangle(spriteBatch, new Rectangle(bay.X + 4, barY, bay.Width - 8, 4), new Color(205, 135, 65, 255), isFilled: true);
        GUI.DrawLine(spriteBatch, new Vector2(bay.X + 5, bay.Y + (int)(bay.Height * 0.65f)),
            new Vector2(bay.Right - 5, bay.Y + (int)(bay.Height * 0.65f)), new Color(210, 65, 50, 255), width: 2);
        GUI.DrawLine(spriteBatch, new Vector2(bay.X + 5, bay.Y + (int)(bay.Height * 0.78f)),
            new Vector2(bay.Right - 5, bay.Y + (int)(bay.Height * 0.78f)), new Color(55, 140, 215, 255), width: 2);

        // Live/severity LED dot inside bay
        Color ledColor = StatusMonitorPatch.GetSeverityColor(state.Severity);
        bool live = SafetyAndRepair.IsLive(item, state);
        if (!live || pulse > 0.35f)
        {
            GUI.DrawRectangle(spriteBatch, new Rectangle(bay.Right - 8, bay.Y + 4, 4, 4), ledColor, isFilled: true);
        }

        // Swung-open metal door hinged to the right edge
        int doorW = Math.Max(8, (int)(bayW * 0.45f));
        var door = new Rectangle(bay.Right + 1, bay.Y - 2, doorW, bayH + 4);
        GUI.DrawRectangle(spriteBatch, door, new Color(55, 66, 77, 235), isFilled: true);
        GUI.DrawRectangle(spriteBatch, door, new Color(115, 135, 155, 255), isFilled: false, thickness: 1);

        // Pulsing amber caution frame around the open bay
        GUI.DrawRectangle(spriteBatch, bay, cautionBorder, isFilled: false, thickness: 2);
    }

    public static void DrawWorldOpenBadges(SpriteBatch spriteBatch, Character character, Camera cam)
    {
        if (character == null || character.Submarine == null || cam == null) { return; }

        float maxDistSq = BadgeVisibleDistance * BadgeVisibleDistance;
        float pulse = 0.5f + 0.5f * MathF.Sin((float)Timing.TotalTime * 5.0f);
        Color borderCol = Color.Lerp(GUIStyle.Orange, Color.Yellow, pulse);

        foreach (ElectricalDeviceState state in ElectricalDeviceRegistry.AllStates.Values)
        {
            if (!state.HousingOpen) { continue; }
            Item item = state.Item;
            if (item.Removed || item.IsHidden) { continue; }
            if (item.Submarine != character.Submarine) { continue; }
            if (Vector2.DistanceSquared(character.WorldPosition, item.WorldPosition) > maxDistSq) { continue; }

            bool live = SafetyAndRepair.IsLive(item, state);
            string label = live ? Texts.Get("ui_badge_open_live") : Texts.Get("ui_badge_open");

            Vector2 worldTop = item.WorldPosition + new Vector2(0f, item.Rect.Height * 0.55f);
            Vector2 screenPos = cam.WorldToScreen(worldTop);
            Vector2 textSize = GUIStyle.SmallFont.MeasureString(label);

            int padX = GUI.IntScale(7);
            int padY = GUI.IntScale(3);
            int w = (int)textSize.X + padX * 2;
            int h = (int)textSize.Y + padY * 2;
            var rect = new Rectangle((int)(screenPos.X - w * 0.5f), (int)(screenPos.Y - h), w, h);

            GUI.DrawRectangle(spriteBatch, rect, new Color(14, 18, 22, 225), isFilled: true);
            GUI.DrawRectangle(spriteBatch, rect, borderCol, isFilled: false, thickness: 2);
            GUI.DrawString(spriteBatch, new Vector2(rect.X + padX, rect.Y + padY), label,
                live ? Color.Orange : Color.Yellow, font: GUIStyle.SmallFont);
        }
    }
}
