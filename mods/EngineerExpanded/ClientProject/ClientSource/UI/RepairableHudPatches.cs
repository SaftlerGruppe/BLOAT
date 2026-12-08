using Barotrauma;
using Barotrauma.Items.Components;
using Barotrauma.Sounds;
using EngineerExpanded.Simulation;
using HarmonyLib;
using Microsoft.Xna.Framework.Graphics;

namespace EngineerExpanded.UI;

/// <summary>
/// Hooks native <see cref="PowerTransfer"/> HUD creation/updates for the Multimeter &amp; Repair side panel,
/// inventory drag-and-drop onto the Repair window, world-space open-housing badges, and suppresses
/// vanilla's Repairable progress-bar HUD on managed Junction Boxes.
/// </summary>
[HarmonyPatch]
internal static class RepairableHudPatches
{
    [HarmonyPatch(typeof(Repairable), "ShouldDrawHUDComponentSpecific")]
    [HarmonyPrefix]
    private static bool SuppressVanillaRepairHudCheck(Repairable __instance, ref bool __result)
    {
        if (ElectricalDeviceRegistry.TryGet(__instance.Item, out _))
        {
            __result = false;
            return false;
        }
        return true;
    }

    [HarmonyPatch(typeof(Repairable), nameof(Repairable.DrawHUD))]
    [HarmonyPrefix]
    private static bool SuppressVanillaRepairHudDraw(Repairable __instance)
    {
        return !ElectricalDeviceRegistry.TryGet(__instance.Item, out _);
    }

    [HarmonyPatch(typeof(PowerTransfer), "CreateGUI")]
    [HarmonyPostfix]
    private static void AttachJunctionBoxHud(PowerTransfer __instance)
    {
        JunctionBoxUi.AttachToPowerTransfer(__instance);
    }

    [HarmonyPatch(typeof(PowerTransfer), nameof(PowerTransfer.UpdateHUDComponentSpecific))]
    [HarmonyPostfix]
    private static void UpdateJunctionBoxHud(PowerTransfer __instance, Character character, float deltaTime)
    {
        JunctionBoxUi.UpdatePowerTransferHud(__instance, character, deltaTime);
    }

    [HarmonyPatch(typeof(Inventory), nameof(Inventory.UpdateDragging))]
    [HarmonyPrefix]
    private static bool InterceptDragDropOntoJunctionBoxUi()
    {
        if (Character.Controlled?.SelectedItem is not Item selected) { return true; }
        if (!ElectricalDeviceRegistry.TryGet(selected, out _)) { return true; }
        if (Inventory.DraggingItems.Count == 0 || !PlayerInput.PrimaryMouseButtonReleased()) { return true; }
        if (Inventory.DetermineMouseOnInventory(out _, ignoreDraggedItem: true)) { return true; }

        Item dragged = Inventory.DraggingItems.First();
        if (!JunctionBoxUi.TryHandleItemDrop(selected, dragged, PlayerInput.MousePosition))
        {
            return true;
        }

        Inventory? srcInventory = dragged.ParentInventory;
        IEnumerable<int>? indices = srcInventory?.FindIndices(dragged);
        if (indices != null && srcInventory?.visualSlots != null)
        {
            foreach (int i in indices)
            {
                srcInventory.visualSlots[i]?.ShowBorderHighlight(GUIStyle.Green, 0.1f, 0.4f);
            }
        }

        SoundPlayer.PlayUISound(GUISoundType.PickItem);
        Inventory.DraggingItems.Clear();
        Character.Controlled?.ClearInputs();
        return false;
    }

    [HarmonyPatch(typeof(CharacterHUD), nameof(CharacterHUD.Draw))]
    [HarmonyPostfix]
    private static void DrawWorldOpenBadges(SpriteBatch spriteBatch, Character character, Camera cam)
    {
        OpenHousingRenderer.DrawWorldOpenBadges(spriteBatch, character, cam);
    }
}
