using Barotrauma;
using Barotrauma.Items.Components;
using EngineerExpanded.Simulation;
using HarmonyLib;

namespace EngineerExpanded.Patches;

/// <summary>
/// Replaces vanilla 0-100% HP deterioration and progress-bar repairing on Screwdriver-repaired devices
/// with EngineerExpanded's internal component &amp; fault simulation.
/// </summary>
[HarmonyPatch]
internal static class RepairableAndConditionPatches
{
    [HarmonyPatch(typeof(Repairable), "UpdateDeterioration")]
    [HarmonyPrefix]
    private static bool DisableVanillaDeterioration(Repairable __instance)
    {
        return !ElectricalDeviceRegistry.TryGet(__instance.Item, out _);
    }

    [HarmonyPatch(typeof(Repairable), nameof(Repairable.StartRepairing))]
    [HarmonyPrefix]
    private static bool BlockVanillaRepairProgressBar(Repairable __instance, Repairable.FixActions action, ref bool __result)
    {
        if (action == Repairable.FixActions.Repair && ElectricalDeviceRegistry.TryGet(__instance.Item, out _))
        {
            __result = false;
            return false;
        }
        return true;
    }

    [HarmonyPatch(typeof(Item), nameof(Item.Condition), MethodType.Setter)]
    [HarmonyPrefix]
    private static void InterceptConditionDamage(Item __instance, ref float value)
    {
        if (!__instance.FullyInitialized || __instance.Removed) { return; }
        if (GameMain.NetworkMember is { IsClient: true }) { return; }

        if (!ElectricalDeviceRegistry.TryGet(__instance, out ElectricalDeviceState state)) { return; }

        if (value < __instance.Condition)
        {
            ElectricalSimulator.HandleConditionDamage(__instance, state, __instance.Condition - value);
            value = __instance.MaxCondition;
        }
    }
}
