using Barotrauma;
using Barotrauma.Items.Components;
using EngineerExpanded.Core;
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
        // Vanilla repair and sabotage both work on the condition, which a managed device keeps at full: the
        // fixer would stay busy forever. Sabotage is RepairActionKind.Sabotage in the Maintenance window instead.
        if (action is Repairable.FixActions.Repair or Repairable.FixActions.Sabotage
            && ElectricalDeviceRegistry.TryGet(__instance.Item, out _))
        {
            __result = false;
            return false;
        }
        return true;
    }

    // What a circuit on "condition_out" reads for each severity, as text because that is what a signal carries.
    private static readonly string[] ConditionSignals = { "100", "80", "40", "0" };

    public static string ConditionSignalFor(FaultSeverity severity) => ConditionSignals[(int)severity];

    /// <summary>
    /// A managed box stays at full condition, so its "condition_out" pin always read 100 and an alarm circuit
    /// wired to it never went off. The pin now carries the box's health: 100 healthy, 80 advisory, 40 degraded,
    /// 0 critical. Repairable.Update only renews its signal text when the condition changes, so setting the
    /// text and the value it was made from keeps ours in place.
    /// </summary>
    [HarmonyPatch(typeof(Repairable), nameof(Repairable.Update))]
    [HarmonyPrefix]
    private static void SendHealthAsCondition(Repairable __instance)
    {
        Item item = __instance.Item;
        if (!ElectricalDeviceRegistry.TryGet(item, out ElectricalDeviceState state)) { return; }

        __instance.prevSentConditionValue = (int)(item.Condition / (item.MaxCondition / item.MaxRepairConditionMultiplier) * 100f);
        __instance.conditionSignal = ConditionSignalFor(state.Severity);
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
