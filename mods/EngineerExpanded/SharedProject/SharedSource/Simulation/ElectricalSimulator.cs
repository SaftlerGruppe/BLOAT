using Barotrauma;
using FarseerPhysics;
using Barotrauma.Items.Components;
using EngineerExpanded.Core;
using Microsoft.Xna.Framework;

namespace EngineerExpanded.Simulation;

/// <summary>
/// Authoritative simulation step for sealed-housing stress buffers, fault cascades, thermal buildup,
/// power grid waste/disconnects, and open-housing shock hazards.
/// </summary>
public static class ElectricalSimulator
{
    private const float StepInterval = 0.25f;
    private static float stepAccumulator;
    private static float openShockCooldown;

    public static void Reset()
    {
        stepAccumulator = 0f;
        openShockCooldown = 0f;
        SimulatedTime = 0.0;
    }

    /// <summary>Seconds of simulation this round. Timing.TotalTime does not keep up when the game runs faster.</summary>
    public static double SimulatedTime { get; private set; }

    public static void Update(float deltaTime)
    {
        if (GameMain.GameSession == null || !GameMain.GameSession.IsRunning) { return; }
        bool isClient = GameMain.NetworkMember is { IsClient: true };
        SimulatedTime += deltaTime;

        // Per-frame cutout timer decay so loose-terminal flickers feel responsive.
        foreach (ElectricalDeviceState state in ElectricalDeviceRegistry.AllStates.Values)
        {
            if (state.IntermittentCutoutTimer > 0f)
            {
                state.IntermittentCutoutTimer = Math.Max(0f, state.IntermittentCutoutTimer - deltaTime);
            }

            if (state.DebugSurgeTimer > 0f && !isClient)
            {
                state.DebugSurgeTimer -= deltaTime;
                if (state.IsOperational && !state.Item.Removed)
                {
                    ApplyOvervoltageStress(state.Item, state, state.DebugSurgeExcess, deltaTime);
                }
            }
        }

        if (openShockCooldown > 0f)
        {
            openShockCooldown = Math.Max(0f, openShockCooldown - deltaTime);
        }

        stepAccumulator += deltaTime;
        if (stepAccumulator < StepInterval) { return; }

        float dt = stepAccumulator;
        stepAccumulator = 0f;

        ElectricalDeviceRegistry.RemoveStale();

        if (isClient)
        {
            // Clients compute the power grid themselves and the game does not sync CanTransfer, so the
            // faults the server reported have to cut and load the local grid as well.
            foreach (ElectricalDeviceState state in ElectricalDeviceRegistry.AllStates.Values)
            {
                ApplyPowerTransferEffects(state.Item, state);
            }
            return;
        }

        float resilience = Math.Max(0.25f, ModSettings.HousingResilience);
        float wearRate = Math.Max(0f, ModSettings.WearRate);
        bool inFriendlyOutpost = Level.IsLoadedFriendlyOutpost;

        foreach (ElectricalDeviceState state in ElectricalDeviceRegistry.AllStates.Values)
        {
            Item item = state.Item;

            FaultSeverity prevSeverity = state.Severity;
            bool prevOperational = state.IsOperational;

            float liveVoltage = GetLiveVoltage(item, state);
            bool energized = state.IsOperational && liveVoltage > 0.1f;

            // An invulnerable box only decays its buffers and cools down: no water, wear, heat damage or fire.
            bool immune = IsImmune(item);
            if (!immune) { UpdateFloodExposure(item, state, resilience, dt); }
            UpdateWearAndCascades(item, state, energized && !immune, inFriendlyOutpost, wearRate, dt);
            UpdateIntermittentCutouts(state, energized, dt);
            ApplyPowerTransferEffects(item, state);
            CheckOpenHousingHazard(item, state, energized);

            if (state.Severity != prevSeverity || state.IsOperational != prevOperational)
            {
                state.MarkDirty();
            }
        }

#if SERVER
        Plugin.BroadcastDirtyStates();
#endif
    }

    /// <summary>
    /// The game protects some devices from damage in the middle of a round: those of a beacon station once
    /// it is active, so that it stays active. Such a box takes no new faults; the ones it has can be repaired.
    /// Only the server knows this flag, which is enough: the server alone creates faults.
    /// </summary>
    public static bool IsImmune(Item item) => item.InvulnerableToDamage || item.Indestructible;

    private static float GetLiveVoltage(Item item, ElectricalDeviceState state)
    {
        if (!state.IsOperational) { return 0f; }
        if (item.GetComponent<Reactor>() is Reactor reactor) { return reactor.PowerOn ? 1.0f : 0f; }
        if (item.GetComponent<PowerContainer>() is PowerContainer pc) { return (pc.Charge > 0.1f || pc.Voltage > 0.1f) ? 1.0f : 0f; }
        return item.GetComponent<Powered>()?.Voltage ?? 0f;
    }

    private static void UpdateFloodExposure(Item item, ElectricalDeviceState state, float resilience, float dt)
    {
        if (item.InWater)
        {
            if (state.HousingOpen)
            {
                state.Moisture = Math.Min(1.0f, state.Moisture + 0.30f * dt);
                state.MoistureStress = 1.0f;
                state.MarkDirty();
            }
            else
            {
                state.MoistureStress = Math.Min(1.0f, state.MoistureStress + (0.025f / resilience) * dt);
                if (state.MoistureStress >= 1.0f)
                {
                    state.Moisture = Math.Min(1.0f, state.Moisture + 0.035f * dt);
                    state.MarkDirty();
                }
            }
        }
        else
        {
            if (state.MoistureStress > 0f)
            {
                state.MoistureStress = Math.Max(0f, state.MoistureStress - 0.06f * dt);
            }
        }
    }

    // Passive wear per powered second at wear rate 1, for a device of average pace. Contacts reach the advisory
    // threshold (5 %) after about 55 minutes under way, between 37 and 111 minutes depending on the device, and
    // terminals take about twice as long: something for the next outpost stop, not for the middle of a mission.
    private const float CorrosionWearPerSecond = 0.000015f;
    private const float LooseWearPerSecond = 0.000007f;

    /// <summary>
    /// Slow wear of a powered device under way (none at friendly outposts, half when fine-tuned).
    /// </summary>
    public static void ApplyPassiveWear(ElectricalDeviceState state, float wearRate, float dt)
    {
        if (wearRate <= 0f || dt <= 0f) { return; }

        float pace = wearRate * (state.FineTunedBonus > 0.05f ? 0.50f : 1.0f) * dt;
        state.Corrosion = Math.Min(1.0f, state.Corrosion + CorrosionWearPerSecond * state.CorrosionWearFactor * pace);
        state.LooseTerminal = Math.Min(1.0f, state.LooseTerminal + LooseWearPerSecond * state.LooseWearFactor * pace);
    }

    private static void UpdateWearAndCascades(Item item, ElectricalDeviceState state, bool energized, bool inOutpost, float wearRate, float dt)
    {
        // The surge buffer drains only between surges. Draining it during one made every overvoltage
        // below about 2.7 times the nominal voltage harmless, however long it lasted.
        if (state.SurgeApplied)
        {
            state.SurgeApplied = false;
        }
        else if (state.OverloadStress > 0f)
        {
            state.OverloadStress = Math.Max(0f, state.OverloadStress - (energized ? 0.25f : 0.40f) * dt);
        }

        if (state.ImpactStress > 0f)
        {
            state.ImpactStress = Math.Max(0f, state.ImpactStress - 0.08f * dt);
        }
        if (state.EmpStress > 0f)
        {
            state.EmpStress = Math.Max(0f, state.EmpStress - 0.10f * dt);
        }

        if (!inOutpost && energized)
        {
            ApplyPassiveWear(state, wearRate, dt);
        }

        if (state.FineTunedBonus > 0f && energized)
        {
            state.FineTunedBonus = Math.Max(0f, state.FineTunedBonus - 0.00045f * dt);
        }

        // Auto-tripping circuit breaker protects un-bypassed devices from runaway heat or severe flooding
        if (energized && !state.BreakerOff && !state.FuseBypassed
            && (state.TemperatureCelsius >= 105.0f || state.Moisture >= 0.70f))
        {
            state.BreakerOff = true;
            state.MarkDirty();
            Plugin.EmitElectricalEffect(item, null, ElectricalEffectKind.BreakerTrip);
            return;
        }

        // Wet circuit cascade: accelerated corrosion and wet short stress.
        if (state.Moisture >= 0.10f && energized)
        {
            state.Corrosion = Math.Min(1.0f, state.Corrosion + state.Moisture * 0.012f * dt);
            if (state.Moisture >= 0.45f)
            {
                ApplyOvervoltageStress(item, state, state.Moisture * 1.15f, dt);
            }
        }

        // Thermal model.
        float targetTemp = ElectricalDeviceState.AmbientTemperatureCelsius;
        if (energized)
        {
            float insulHeat = state.InsulationTaped ? state.InsulationDamage * 20.0f : state.InsulationDamage * 55.0f;
            targetTemp += state.Corrosion * 48.0f + insulHeat + state.LooseTerminal * 18.0f + state.OverloadStress * 25.0f;
        }

        float tempRate = targetTemp < state.TemperatureCelsius ? 8.0f : 6.0f;
        if (Math.Abs(targetTemp - state.TemperatureCelsius) <= tempRate * dt)
        {
            state.TemperatureCelsius = targetTemp;
        }
        else
        {
            state.TemperatureCelsius += Math.Sign(targetTemp - state.TemperatureCelsius) * tempRate * dt;
        }

        // Overheat -> scorched insulation cascade (melts temporary tape under sustained heat).
        if (state.TemperatureCelsius >= 90.0f && energized)
        {
            state.InsulationDamage = Math.Min(1.0f, state.InsulationDamage + 0.015f * dt);
            if (state.InsulationTaped && state.InsulationDamage >= 0.45f)
            {
                state.InsulationTaped = false;
                state.MarkDirty();
            }
        }

        // Critical overheat / exposed scorched wiring -> compartment electrical fire.
        bool fireRisk = energized && !item.InWater && item.CurrentHull != null
            && (state.TemperatureCelsius >= 115.0f || (state.InsulationDamage >= 0.75f && !state.InsulationTaped));
        if (fireRisk)
        {
            state.FireHeatTimer += dt;
            if (state.FireHeatTimer >= 12.0f)
            {
                state.FireHeatTimer = 0f;
                new FireSource(item.WorldPosition);
            }
        }
        else
        {
            state.FireHeatTimer = Math.Max(0f, state.FireHeatTimer - dt);
        }
    }

    private static void UpdateIntermittentCutouts(ElectricalDeviceState state, bool energized, float dt)
    {
        if (state.LooseTerminal < 0.35f)
        {
            state.IntermittentCooldownTimer = 0f;
            return;
        }

        // A cut-out box is disconnected and reads 0 V, also for a moment after the cutout ends. That
        // only pauses the wait for the next cutout: restarting it made the box cut out again at once.
        if (state.InIntermittentCutout || !energized) { return; }

        state.IntermittentCooldownTimer -= dt;
        if (state.IntermittentCooldownTimer <= 0f)
        {
            state.IntermittentCutoutTimer = Rand.Range(0.4f, 1.0f);
            state.IntermittentCutoutCount++;
            state.IntermittentCooldownTimer = MathHelper.Lerp(14.0f, 4.0f, state.LooseTerminal);
            // Clients cut their own grid for the same time (DeviceStatePacket).
            state.MarkDirty();
        }
    }

    private static void ApplyPowerTransferEffects(Item item, ElectricalDeviceState state)
    {
        if (item.GetComponent<PowerTransfer>() is not PowerTransfer pt) { return; }

        bool shouldTransfer = state.IsOperational && !state.InIntermittentCutout;
        if (pt.CanTransfer != shouldTransfer)
        {
            pt.CanTransfer = shouldTransfer;
        }

        if (shouldTransfer)
        {
            float insulWaste = state.InsulationTaped ? state.InsulationDamage * 30.0f : state.InsulationDamage * 250.0f;
            float extraLoad = state.Corrosion * 120.0f + insulWaste + GetCapacitorRipple(pt, state);
            // The game lets ExtraLoad fall back to zero a second after it was last set.
            if (extraLoad > 5.0f)
            {
                pt.ExtraLoad = extraLoad;
            }
        }
    }

    /// <summary>
    /// A failed capacitor no longer smooths the supply: the box draws an unsteady share of what its grid
    /// carries, which everything on that grid sees as a wavering voltage.
    /// </summary>
    private static float GetCapacitorRipple(PowerTransfer pt, ElectricalDeviceState state)
    {
        if (state.CapacitorDamage <= 0.1f || pt.PowerConnections.Count == 0 || pt.PowerConnections[0].Grid == null)
        {
            return 0f;
        }

        float gridLoad = Math.Max(0f, pt.PowerConnections[0].Grid.Load - pt.ExtraLoad);
        return gridLoad * state.CapacitorDamage * 0.35f * Rand.Range(0f, 1f);
    }

    /// <summary>Lets every managed box transfer power again, for when the mod stops managing them.</summary>
    public static void RestoreVanillaPower()
    {
        foreach (ElectricalDeviceState state in ElectricalDeviceRegistry.AllStates.Values)
        {
            if (!state.Item.Removed && state.Item.GetComponent<PowerTransfer>() is { CanTransfer: false } pt)
            {
                pt.CanTransfer = true;
            }
        }
    }

    /// <summary>
    /// Turns the vanilla damage a box carries when the mod starts managing it (a beacon station, a wreck,
    /// a save from before the mod) into faults and restores its condition. Vanilla repairing is switched
    /// off for managed boxes, so the damage could never be repaired otherwise.
    /// </summary>
    public static void AdoptVanillaDamage(Item item, ElectricalDeviceState state)
    {
        float maxCondition = item.MaxCondition;
        if (maxCondition <= 0f || item.Condition >= maxCondition - 0.01f) { return; }

        if (item.Condition <= 0f)
        {
            state.FuseBlown = true;
            state.Corrosion = Math.Max(state.Corrosion, 0.6f);
        }
        else
        {
            state.Corrosion = Math.Max(state.Corrosion, Math.Clamp(1.0f - item.Condition / maxCondition, 0f, 1f));
        }

        state.MarkDirty();
        item.Condition = maxCondition;
    }

    // How far along the floor an open, live housing reaches someone standing in water, and how long it then
    // leaves everyone alone. The pause is longer than the stun, so the victim can get away.
    private const float OpenHousingShockReach = 150.0f;
    private const float OpenHousingShockPause = 5.0f;
    private const float MinShockWaterDepth = 8.0f;

    private static void CheckOpenHousingHazard(Item item, ElectricalDeviceState state, bool energized)
    {
        if (!state.HousingOpen || !energized || openShockCooldown > 0f) { return; }

        Hull? hull = item.CurrentHull;
        if (hull == null) { return; }

        foreach (Character c in Character.CharacterList)
        {
            if (c.IsDead || c.Removed || c.CurrentHull != hull) { continue; }
            if (MathF.Abs(c.WorldPosition.X - item.WorldPosition.X) > OpenHousingShockReach) { continue; }
            if (!StandsInWater(c, hull)) { continue; }

            SafetyAndRepair.ApplyShock(c, baseBurn: 12.0f, baseStun: 1.5f, sourceItem: item, knockbackStrength: 0.90f);
            state.OpenHousingShockCount++;
            openShockCooldown = OpenHousingShockPause;
            break;
        }
    }

    /// <summary>
    /// Wading counts, not only swimming: Character.InWater turns true when the water is about chest-deep, and
    /// by then it has usually reached the box as well and tripped its breaker.
    /// </summary>
    private static bool StandsInWater(Character character, Hull hull)
    {
        if (character.InWater) { return true; }
        if (character.AnimController == null) { return false; }

        float floorY = hull.Rect.Y - hull.Rect.Height;
        if (hull.Surface - floorY < MinShockWaterDepth) { return false; }

        float feetY = ConvertUnits.ToDisplayUnits(character.AnimController.GetColliderBottom().Y);
        return feetY < hull.Surface;
    }

    /// <summary>
    /// Feeds overvoltage stress into the device's surge tolerance buffer.
    /// Intact fuses sacrifice themselves cleanly; bypassed fuses let the surge fry internals.
    /// </summary>
    public static void ApplyOvervoltageStress(Item item, ElectricalDeviceState state, float excessVoltageRatio, float dt)
    {
        if (IsImmune(item)) { return; }

        float resilience = Math.Max(0.25f, ModSettings.HousingResilience);
        float tunedMult = state.FineTunedBonus > 0.05f ? 0.70f : 1.0f;
        state.SurgeApplied = true;
        state.OverloadStress += (Math.Max(0.1f, excessVoltageRatio) * 0.35f * tunedMult / resilience) * dt;
        if (state.OverloadStress < 1.0f) { return; }

        state.OverloadStress = 0f;
        if (!state.FuseBlown && !state.FuseBypassed)
        {
            state.FuseBlown = true;
            state.MarkDirty();
            return;
        }

        if (state.FuseBypassed)
        {
            state.CapacitorDamage = Math.Min(1.0f, state.CapacitorDamage + 0.45f);
            state.InsulationDamage = Math.Min(1.0f, state.InsulationDamage + 0.35f);
            if (state.HasControlBoard)
            {
                state.ControlBoardFried = true;
            }
            state.TemperatureCelsius = Math.Min(140.0f, state.TemperatureCelsius + 45.0f);
            state.MarkDirty();

            if (state.TemperatureCelsius >= 110.0f && !item.InWater && item.CurrentHull != null)
            {
                new FireSource(item.WorldPosition);
            }
        }
    }

    /// <summary>
    /// Translates external vanilla damage (hull impacts, explosions, EMP) into targeted internal stress.
    /// Small vanilla water ticks are ignored in favor of sealed-housing MoistureStress.
    /// </summary>
    public static void HandleConditionDamage(Item item, ElectricalDeviceState state, float damageDelta)
    {
        if (damageDelta <= 0f || IsImmune(item)) { return; }
        if (item.InWater && damageDelta <= 2.5f) { return; }

        float resilience = Math.Max(0.25f, ModSettings.HousingResilience);
        if (damageDelta >= 6.0f)
        {
            state.ImpactStress += (damageDelta / 35.0f) / resilience;
            if (state.ImpactStress >= 1.0f)
            {
                state.LooseTerminal = Math.Min(1.0f, state.LooseTerminal + 0.45f);
                state.ImpactStress = 0.2f;
                state.MarkDirty();
            }

            if (damageDelta >= 25.0f && item.GetComponent<Powered>() is { VulnerableToEMP: true })
            {
                state.EmpStress += (damageDelta / 50.0f) / resilience;
                if (state.EmpStress >= 1.0f)
                {
                    state.CapacitorDamage = Math.Min(1.0f, state.CapacitorDamage + 0.50f);
                    if (state.HasControlBoard)
                    {
                        state.ControlBoardFried = true;
                    }
                    state.EmpStress = 0f;
                    state.MarkDirty();
                }
            }
        }
    }

    /// <summary>
    /// Direct stress injection helper for console testing and deterministic BaroRemote scenarios.
    /// </summary>
    public static void InjectStress(Item item, ElectricalDeviceState state, string kind, float amount)
    {
        switch (kind.ToLowerInvariant())
        {
            case "moisture":
                state.MoistureStress += amount;
                if (state.MoistureStress >= 1.0f)
                {
                    state.Moisture = Math.Min(1.0f, state.Moisture + 0.45f);
                    state.MoistureStress = 0.2f;
                }
                break;
            case "impact":
                HandleConditionDamage(item, state, amount * 35.0f * Math.Max(0.25f, ModSettings.HousingResilience));
                break;
            case "overload":
                ApplyOvervoltageStress(item, state, amount, Math.Max(0.25f, ModSettings.HousingResilience) / 0.35f);
                break;
            case "emp":
                state.EmpStress += amount;
                if (state.EmpStress >= 1.0f)
                {
                    state.CapacitorDamage = Math.Min(1.0f, state.CapacitorDamage + 0.50f);
                    if (state.HasControlBoard) { state.ControlBoardFried = true; }
                    state.EmpStress = 0f;
                }
                break;
        }
        state.MarkDirty();
    }
}
