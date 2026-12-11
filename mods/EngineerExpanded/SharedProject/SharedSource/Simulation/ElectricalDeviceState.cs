using Barotrauma;
using Microsoft.Xna.Framework;
using EngineerExpanded.Core;

namespace EngineerExpanded.Simulation;

/// <summary>
/// Runtime electrical fault, enclosure, stress-buffer, and diagnostic state for one managed device.
/// </summary>
public sealed class ElectricalDeviceState
{
    public const float AmbientTemperatureCelsius = Balance.AmbientTemperature;

    /// <summary>The device itself. Entity ids are reused, so the id alone does not identify it.</summary>
    public Item Item { get; }
    public ushort ItemId { get; }
    public DeviceArchetype Archetype { get; }
    public bool HasControlBoard { get; }

    public bool HousingOpen { get; set; }
    public bool BreakerOff { get; set; }

    // Internal fault states (0..1 or bool)
    public float Moisture { get; set; }
    public float Corrosion { get; set; }
    public bool FuseBlown { get; set; }
    public bool FuseBypassed { get; set; }
    public float LooseTerminal { get; set; }
    public float CapacitorDamage { get; set; }
    public float InsulationDamage { get; set; }
    public bool InsulationTaped { get; set; }
    public bool ControlBoardFried { get; set; }

    // Tolerance stress buffers (0..1) so sealed housings shrug off brief events
    public float MoistureStress { get; set; }
    public float ImpactStress { get; set; }
    public float OverloadStress { get; set; }
    public float EmpStress { get; set; }

    // Thermal & tuning state
    public float TemperatureCelsius { get; set; } = AmbientTemperatureCelsius;
    public float FineTunedBonus { get; set; }

    // Transient runtime timers (not persisted)
    public float IntermittentCutoutTimer { get; set; }
    public float IntermittentCooldownTimer { get; set; }
    public float FireHeatTimer { get; set; }

    /// <summary>An overvoltage fed the surge buffer since the last simulation step, so the buffer must not drain.</summary>
    public bool SurgeApplied { get; set; }

    /// <summary>How many intermittent cutouts this device has had this round (shown by ee_inspect).</summary>
    public int IntermittentCutoutCount { get; set; }

    /// <summary>How many times the open, live housing has shocked someone this round (shown by ee_inspect).</summary>
    public int OpenHousingShockCount { get; set; }

    /// <summary>
    /// How fast this device's contacts corrode and its terminals work loose from passive wear, 0.5 to 1.5 times
    /// the usual rate. Each device has its own pace, so they do not all need service at the same moment.
    /// </summary>
    public float CorrosionWearFactor { get; }
    public float LooseWearFactor { get; }

    // Sustained synthetic overvoltage from "ee_stress <id> surge", for deterministic tests.
    public float DebugSurgeExcess { get; set; }
    public float DebugSurgeTimer { get; set; }
    public bool IsDirty { get; set; }

    /// <summary>What the clients were last told, to notice values that drifted since (server only).</summary>
    public DeviceStatePacket? LastSyncedPacket { get; set; }

    /// <summary>How many times this device's state has been sent to the clients this round (shown by ee_inspect).</summary>
    public int SyncCount { get; set; }

    public MultimeterReadings? LastReadings { get; set; }

    public ElectricalDeviceState(Item item, DeviceArchetype archetype, bool hasControlBoard)
    {
        Item = item;
        ItemId = item.ID;
        Archetype = archetype;
        HasControlBoard = hasControlBoard;

        uint seed = WearSeed(item);
        float spread = Balance.FastestWearFactor - Balance.SlowestWearFactor;
        CorrosionWearFactor = Balance.SlowestWearFactor + spread * ((seed & 0xFFFF) / 65535f);
        LooseWearFactor = Balance.SlowestWearFactor + spread * ((seed >> 16) / 65535f);
    }

    /// <summary>
    /// The same number for the same device in every round and on every machine: it comes from the device's place
    /// in its submarine. (string.GetHashCode and HashCode differ from one process to the next.)
    /// </summary>
    private static uint WearSeed(Item item)
    {
        Vector2 place = item.Position - (item.Submarine?.HiddenSubPosition ?? Vector2.Zero);
        uint h = unchecked((uint)(int)MathF.Round(place.X) * 73856093u ^ (uint)(int)MathF.Round(place.Y) * 19349663u);
        h ^= h >> 16;
        h *= 0x85EBCA6Bu;
        h ^= h >> 13;
        h *= 0xC2B2AE35u;
        h ^= h >> 16;
        return h;
    }

    public bool IsOperational => !BreakerOff && !FuseBlown && !(HasControlBoard && ControlBoardFried);

    public bool InIntermittentCutout => IntermittentCutoutTimer > 0f;

    public bool IsHealthyForTuning =>
        !BreakerOff && !FuseBlown && !FuseBypassed && !ControlBoardFried && !InsulationTaped
        && Moisture < 0.05f && Corrosion < 0.05f && LooseTerminal < 0.05f
        && CapacitorDamage < 0.05f && InsulationDamage < 0.05f;

    public bool IsDefaultState =>
        !HousingOpen && !BreakerOff && FineTunedBonus <= 0.01f
        && Severity == FaultSeverity.Healthy && !HasWear
        && MoistureStress <= 0.01f && ImpactStress <= 0.01f
        && OverloadStress <= 0.01f && EmpStress <= 0.01f;

    /// <summary>
    /// Wear below the advisory threshold. It shows nowhere yet, but it has to be saved: passive wear takes
    /// several missions to show, and would start from zero every round otherwise.
    /// </summary>
    public bool HasWear =>
        Moisture > 0.0005f || Corrosion > 0.0005f || LooseTerminal > 0.0005f
        || CapacitorDamage > 0.0005f || InsulationDamage > 0.0005f;

    public FaultSeverity Severity
    {
        get
        {
            if (BreakerOff || FuseBlown || (HasControlBoard && ControlBoardFried)
                || InsulationDamage >= 0.60f || TemperatureCelsius >= Balance.CriticalTemperature)
            {
                return FaultSeverity.Critical;
            }

            if (Moisture >= 0.25f || Corrosion >= 0.35f || LooseTerminal >= 0.35f
                || CapacitorDamage >= 0.40f || InsulationDamage >= 0.20f || TemperatureCelsius >= Balance.DegradedTemperature)
            {
                return FaultSeverity.Degraded;
            }

            if (HousingOpen || FuseBypassed || InsulationTaped
                || Moisture >= 0.05f || Corrosion >= 0.05f || LooseTerminal >= 0.05f
                || CapacitorDamage >= 0.05f || InsulationDamage >= 0.05f)
            {
                return FaultSeverity.Advisory;
            }

            return FaultSeverity.Healthy;
        }
    }

    public void MarkDirty() => IsDirty = true;

    public void ResetToHealthy()
    {
        HousingOpen = false;
        BreakerOff = false;
        Moisture = 0f;
        Corrosion = 0f;
        FuseBlown = false;
        FuseBypassed = false;
        LooseTerminal = 0f;
        CapacitorDamage = 0f;
        InsulationDamage = 0f;
        InsulationTaped = false;
        ControlBoardFried = false;
        MoistureStress = 0f;
        ImpactStress = 0f;
        OverloadStress = 0f;
        EmpStress = 0f;
        TemperatureCelsius = AmbientTemperatureCelsius;
        FineTunedBonus = 0f;
        IntermittentCutoutTimer = 0f;
        IntermittentCooldownTimer = 0f;
        FireHeatTimer = 0f;
        SurgeApplied = false;
        IntermittentCutoutCount = 0;
        OpenHousingShockCount = 0;
        DebugSurgeExcess = 0f;
        DebugSurgeTimer = 0f;
        LastReadings = null;
        IsDirty = true;
    }

    /// <summary>
    /// Computes the 6 school-level Multimeter readings from the device's current faults and operator skill.
    /// </summary>
    public MultimeterReadings ComputeReadings(float electricalSkill01, float liveVoltageNormalized)
    {
        float clampedSkill = Math.Clamp(electricalSkill01, 0f, 1f);
        // Zero reading noise once Electrical skill reaches Balance.ExactReadingSkill; up to +-22% error below that
        float exactSkill = Balance.ExactReadingSkill / 100.0f;
        float noiseScale = Math.Max(0f, (exactSkill - clampedSkill) / exactSkill) * 0.22f;

        float baseVoltage = IsOperational
            ? Math.Clamp(liveVoltageNormalized * 100.0f * (1.0f - Corrosion * 0.28f - LooseTerminal * 0.15f), 0f, 200f)
            : 0f;
        if (baseVoltage > 1.0f && noiseScale > 0f)
        {
            baseVoltage *= 1.0f + Rand.Range(-noiseScale * 0.6f, noiseScale * 0.6f);
        }
        float voltageJitter = LooseTerminal * 24.0f + CapacitorDamage * 18.0f;

        ContinuityState continuity = FuseBlown
            ? ContinuityState.Open
            : (FuseBypassed ? ContinuityState.Bypassed : ContinuityState.Closed);

        float resistance = 0.2f + Corrosion * 58.0f + LooseTerminal * 12.0f;
        if (resistance > 0.5f && noiseScale > 0f)
        {
            resistance *= 1.0f + Rand.Range(-noiseScale, noiseScale);
        }

        float effectiveInsulation = InsulationTaped ? InsulationDamage * 0.12f : InsulationDamage;
        float leakage = Moisture * 480.0f + effectiveInsulation * 650.0f;
        if (leakage > 1.0f && noiseScale > 0f)
        {
            leakage *= 1.0f + Rand.Range(-noiseScale, noiseScale);
        }

        float temp = TemperatureCelsius;
        if (noiseScale > 0f)
        {
            temp += Rand.Range(-6.0f, 6.0f) * (noiseScale / 0.22f);
        }

        bool controlOk = !HasControlBoard || !ControlBoardFried;

        var readings = new MultimeterReadings(
            VoltagePercent: MathF.Round(baseVoltage, 1),
            VoltageJitter: MathF.Round(voltageJitter, 1),
            Continuity: continuity,
            ResistanceOhms: MathF.Round(Math.Max(0.1f, resistance), 1),
            LeakageMilliamps: MathF.Round(Math.Max(0f, leakage), 0),
            TemperatureCelsius: MathF.Round(Math.Max(20f, temp), 1),
            HasControlBoard: HasControlBoard,
            ControlSignalOk: controlOk,
            MeasuredAtTime: Timing.TotalTime);

        LastReadings = readings;
        return readings;
    }
}
