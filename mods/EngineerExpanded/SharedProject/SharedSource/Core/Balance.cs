namespace EngineerExpanded.Core;

/// <summary>
/// The numbers of the simulation that the Engineer's Field Manual quotes. The simulation and the book
/// (<see cref="Manual.ManualFacts"/>) both read them here, so a balance change cannot leave the book wrong.
/// A number the book does not mention stays next to the code that uses it.
/// </summary>
public static class Balance
{
    // Temperature (°C)
    public const float AmbientTemperature = 40.0f;
    public const float DegradedTemperature = 80.0f;
    public const float InsulationScorchTemperature = 90.0f;
    public const float CriticalTemperature = 100.0f;
    public const float BreakerTripTemperature = 105.0f;
    public const float FireTemperature = 115.0f;

    /// <summary>Seconds a box has to stay a fire risk before a fire breaks out.</summary>
    public const float FireDelay = 12.0f;

    /// <summary>Untaped insulation damage from which a live box is a fire risk at any temperature.</summary>
    public const float FireInsulationDamage = 0.75f;

    /// <summary>Insulation damage at which heat melts a tape patch off.</summary>
    public const float TapeMeltInsulationDamage = 0.45f;

    // Moisture (0..1)
    /// <summary>From here a live box corrodes faster.</summary>
    public const float WetCorrosionMoisture = 0.10f;
    /// <summary>From here scrubbing the contacts only helps a little.</summary>
    public const float WetCleaningMoisture = 0.20f;
    /// <summary>From here a fuse blows when the box is switched on or the fuse is put in with the breaker on.</summary>
    public const float WetFuseMoisture = 0.25f;
    /// <summary>From here a live box shorts: the surge buffer fills as in an overvoltage.</summary>
    public const float WetShortMoisture = 0.45f;
    public const float BreakerTripMoisture = 0.70f;

    /// <summary>Scrubbing wet contacts takes off this much corrosion instead of all of it.</summary>
    public const float WetCleaningEffect = 0.12f;

    /// <summary>How fast a sealed housing under water uses up its tolerance, per second at housing resilience 1.</summary>
    public const float SealedFloodStressPerSecond = 0.025f;

    // Passive wear per powered second at wear rate 1, for a device of average pace. Contacts reach the advisory
    // threshold after about 55 minutes under way, between 37 and 111 minutes depending on the device, and
    // terminals take about twice as long: something for the next outpost stop, not for the middle of a mission.
    public const float CorrosionWearPerSecond = 0.000015f;
    public const float LooseWearPerSecond = 0.000007f;
    public const float SlowestWearFactor = 0.5f;
    public const float FastestWearFactor = 1.5f;

    /// <summary>The level of a fault from which the Status Monitor shows the box yellow.</summary>
    public const float AdvisoryThreshold = 0.05f;

    // Fine-tuning
    public const float FineTuneSkill = 65.0f;
    public const float FineTunedWearFactor = 0.50f;
    public const float FineTunedSurgeFactor = 0.70f;
    public const float FineTuneFadePerSecond = 0.00045f;

    // Surge through a bridged fuse
    public const float BypassSurgeCapacitorDamage = 0.45f;
    public const float BypassSurgeInsulationDamage = 0.35f;

    // Impacts
    public const float ImpactLooseTerminal = 0.45f;
    public const float EmpCapacitorDamage = 0.50f;

    // Loose terminals
    /// <summary>From here a box cuts out now and then.</summary>
    public const float CutoutLooseTerminal = 0.35f;
    /// <summary>What one tightening takes off at no skill; all of it at skill 100.</summary>
    public const float TightenMinEffect = 0.45f;
    /// <summary>Below this Electrical skill a reflowed joint can come out cold.</summary>
    public const float ColdSolderSkill = 35.0f;

    // Live work
    public const float LiveShockChance = 0.45f;
    public const float LiveShockChanceWet = 0.95f;
    public const float VdeProtection = 0.50f;
    public const float SkillProtection = 0.25f;
    public const float WorkwearProtection = 0.25f;
    public const float SuitProtection = 0.35f;
    public const float ArcFlashCapacitorDamage = 0.25f;

    // Open housing
    /// <summary>How far along the floor an open, live housing reaches someone standing in water (100 px are a metre).</summary>
    public const float OpenHousingShockReach = 150.0f;
    /// <summary>How long it then leaves everyone alone. Longer than the stun, so the victim can get away.</summary>
    public const float OpenHousingShockPause = 5.0f;

    // Sabotage
    public const float SabotageLooseTerminal = 0.80f;
    public const float SabotageInsulationDamage = 0.30f;

    // Multimeter
    /// <summary>From this Electrical skill the readings are exact.</summary>
    public const float ExactReadingSkill = 70.0f;

    // Condition a use takes off a consumable (of 100)
    public const float SprayUseCost = 20.0f;
    public const float SteelWoolUseCost = 20.0f;
    public const float TapeUseCost = 25.0f;

    /// <summary>How long a bot leaves a box alone that it could not finish.</summary>
    public const float BotRetryDelay = 120.0f;
}
