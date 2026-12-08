using Barotrauma;
using Barotrauma.Items.Components;
using EngineerExpanded.Simulation;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace EngineerExpanded.Patches;

/// <summary>
/// Translates internal device faults into real power-grid, voltage, capacitor, and reactor behavior.
/// </summary>
[HarmonyPatch]
internal static class PowerGridPatches
{
    [HarmonyPatch(typeof(PowerTransfer), "UpdateOvervoltage")]
    [HarmonyPrefix]
    private static bool ReplacePowerTransferOvervoltage(PowerTransfer __instance, float deltaTime)
    {
        if (!ElectricalDeviceRegistry.TryGet(__instance.Item, out ElectricalDeviceState state))
        {
            return true;
        }

        if (!__instance.Item.Repairables.Any() || !__instance.CanBeOverloaded)
        {
            return false;
        }

        float maxOverVoltage = Math.Max(__instance.OverloadVoltage, 1.0f);
        __instance.Overload = __instance.Voltage > maxOverVoltage && GameMain.GameSession is not { RoundDuration: < 5 };

        if (__instance.Overload && GameMain.NetworkMember is not { IsClient: true })
        {
            ElectricalSimulator.ApplyOvervoltageStress(__instance.Item, state, __instance.Voltage - maxOverVoltage, deltaTime);
        }

        return false;
    }

    [HarmonyPatch(typeof(Powered), nameof(Powered.Voltage), MethodType.Getter)]
    [HarmonyPostfix]
    private static void ApplyDeviceVoltageEffects(Powered __instance, ref float __result)
    {
        if (__instance is PowerTransfer) { return; }
        if (!ElectricalDeviceRegistry.TryGet(__instance.Item, out ElectricalDeviceState state)) { return; }

        if (!state.IsOperational || state.InIntermittentCutout)
        {
            __result = 0f;
            return;
        }

        float factor = 1.0f
            - state.Corrosion * 0.25f
            - state.LooseTerminal * 0.12f
            + state.FineTunedBonus * 0.08f;

        if (state.CapacitorDamage > 0.1f)
        {
            factor += MathF.Sin((float)Timing.TotalTime * 11.0f + state.ItemId) * state.CapacitorDamage * 0.22f;
        }

        __result = Math.Max(0f, __result * factor);
    }

    [HarmonyPatch(typeof(PowerContainer), nameof(PowerContainer.MinMaxPowerOut))]
    [HarmonyPostfix]
    private static void ApplyBatteryOutputEffects(PowerContainer __instance, ref PowerRange __result)
    {
        if (!ElectricalDeviceRegistry.TryGet(__instance.Item, out ElectricalDeviceState state)) { return; }

        if (!state.IsOperational || state.InIntermittentCutout)
        {
            __result = PowerRange.Zero;
            return;
        }

        float scale = Math.Clamp(1.0f - state.Corrosion * 0.30f - state.CapacitorDamage * 0.25f + state.FineTunedBonus * 0.10f, 0.10f, 1.15f);
        __result = new PowerRange(__result.Min * scale, __result.Max * scale, __result.ReactorMaxOutput * scale);
    }

    [HarmonyPatch(typeof(PowerContainer), nameof(PowerContainer.GetCurrentPowerConsumption))]
    [HarmonyPostfix]
    private static void ApplyBatteryChargeGating(PowerContainer __instance, ref float __result)
    {
        if (!ElectricalDeviceRegistry.TryGet(__instance.Item, out ElectricalDeviceState state)) { return; }
        if (!state.IsOperational)
        {
            __result = 0f;
        }
    }

    [HarmonyPatch(typeof(Reactor), nameof(Reactor.MinMaxPowerOut))]
    [HarmonyPostfix]
    private static void ApplyReactorOutputEffects(Reactor __instance, ref PowerRange __result)
    {
        if (!ElectricalDeviceRegistry.TryGet(__instance.Item, out ElectricalDeviceState state)) { return; }

        if (!state.IsOperational)
        {
            __result = PowerRange.Zero;
            return;
        }

        float ripple = state.CapacitorDamage > 0.2f
            ? MathF.Sin((float)Timing.TotalTime * 7.0f) * state.CapacitorDamage * 0.12f
            : 0f;
        float scale = Math.Clamp(1.0f - state.Corrosion * 0.20f + state.FineTunedBonus * 0.08f + ripple, 0.20f, 1.15f);
        __result = new PowerRange(__result.Min * scale, __result.Max * scale, __result.ReactorMaxOutput * scale);
    }
}
