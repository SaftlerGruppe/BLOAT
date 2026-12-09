namespace EngineerExpanded.Core;

/// <summary>
/// Broad functional category for Screwdriver-repaired electrical devices.
/// </summary>
public enum DeviceArchetype
{
    PowerDistribution = 0,
    PowerGeneration = 1,
    ControlAndSensors = 2,
    ProductionAndUtility = 3,
}

/// <summary>
/// Overall fault severity shown on the Status Monitor without spoiling the specific fault.
/// </summary>
public enum FaultSeverity
{
    Healthy = 0,
    Advisory = 1,
    Degraded = 2,
    Critical = 3,
}

/// <summary>
/// Internal fault classes modeled per managed electrical device.
/// </summary>
public enum FaultKind
{
    Moisture = 0,
    Corrosion = 1,
    BlownFuse = 2,
    LooseTerminal = 3,
    FailedCapacitor = 4,
    ScorchedInsulation = 5,
    FriedControlBoard = 6,
}

/// <summary>
/// Fuse continuity state reported by the Multimeter.
/// </summary>
public enum ContinuityState
{
    Closed = 0,
    Open = 1,
    Bypassed = 2,
}

/// <summary>
/// Player actions performed inside the Maintenance & Diagnostics workflow.
/// </summary>
public enum RepairActionKind
{
    ToggleBreaker = 0,
    OpenHousing = 1,
    CloseHousing = 2,
    ProbeMultimeter = 3,
    DryMoisture = 4,
    CleanCorrosion = 5,
    ReplaceFuse = 6,
    BypassFuse = 7,
    TightenTerminal = 8,
    ReflowSolder = 9,
    ReplaceCapacitor = 10,
    RewireInsulation = 11,
    TapeInsulation = 12,
    ReplaceControlBoard = 13,
    FineTune = 14,

    /// <summary>Traitors only: stands in for the game's own sabotage, which works on the condition a managed device no longer uses.</summary>
    Sabotage = 15,
}

/// <summary>
/// School-level Multimeter measurement snapshot captured from an opened device.
/// </summary>
public readonly record struct MultimeterReadings(
    float VoltagePercent,
    float VoltageJitter,
    ContinuityState Continuity,
    float ResistanceOhms,
    float LeakageMilliamps,
    float TemperatureCelsius,
    bool HasControlBoard,
    bool ControlSignalOk,
    double MeasuredAtTime);
