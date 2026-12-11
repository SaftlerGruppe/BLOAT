using System.Globalization;
using Barotrauma;
using EngineerExpanded.Core;
using EngineerExpanded.Simulation;

namespace EngineerExpanded.Manual;

/// <summary>
/// The numbers the Field Manual quotes, worked out from the constants the simulation uses. A page text
/// names one as <c>[name]</c>; nothing in <c>English.xml</c> is a typed-in number of the simulation.
/// They describe the default mod settings (wear rate, housing resilience and shock damage at 1).
/// </summary>
public static class ManualFacts
{
    private static Dictionary<string, string>? all;

    public static IReadOnlyDictionary<string, string> All => all ??= Build();

    private static Dictionary<string, string> Build()
    {
        float wearSeconds = Balance.AdvisoryThreshold / Balance.CorrosionWearPerSecond;
        float terminalWearSeconds = Balance.AdvisoryThreshold / Balance.LooseWearPerSecond;

        var facts = new Dictionary<string, string>
        {
            // Temperature
            ["ambient_temp"] = Number(Balance.AmbientTemperature),
            ["hot_temp"] = Number(Balance.DegradedTemperature),
            ["scorch_temp"] = Number(Balance.InsulationScorchTemperature),
            ["critical_temp"] = Number(Balance.CriticalTemperature),
            ["trip_temp"] = Number(Balance.BreakerTripTemperature),
            ["fire_temp"] = Number(Balance.FireTemperature),
            ["fire_delay"] = Number(Balance.FireDelay),
            ["fire_insulation"] = Percent(Balance.FireInsulationDamage),
            ["tape_melt"] = Percent(Balance.TapeMeltInsulationDamage),

            // Moisture
            ["wet_corrosion"] = Percent(Balance.WetCorrosionMoisture),
            ["wet_cleaning"] = Percent(Balance.WetCleaningMoisture),
            ["wet_cleaning_effect"] = Percent(Balance.WetCleaningEffect),
            ["wet_fuse"] = Percent(Balance.WetFuseMoisture),
            ["wet_short"] = Percent(Balance.WetShortMoisture),
            ["trip_moisture"] = Percent(Balance.BreakerTripMoisture),
            ["flood_seconds"] = Number(1.0f / Balance.SealedFloodStressPerSecond),

            // Passive wear: minutes until a box turns yellow
            ["wear_minutes"] = Number(RoundTo(wearSeconds / 60.0f, 5)),
            ["wear_minutes_fastest"] = Number(wearSeconds / 60.0f / Balance.FastestWearFactor),
            ["wear_minutes_slowest"] = Number(wearSeconds / 60.0f / Balance.SlowestWearFactor),
            ["terminal_wear_minutes"] = Number(RoundTo(terminalWearSeconds / 60.0f, 10)),

            // Fine-tuning
            ["tune_skill"] = Number(Balance.FineTuneSkill),
            ["tune_wear"] = Percent(Balance.FineTunedWearFactor),
            ["tune_surge"] = Percent(1.0f - Balance.FineTunedSurgeFactor),
            ["tune_minutes"] = Number(RoundTo((1.0f - Balance.AdvisoryThreshold) / Balance.FineTuneFadePerSecond / 60.0f, 5)),

            // Surges, impacts, terminals
            ["bypass_capacitor"] = Percent(Balance.BypassSurgeCapacitorDamage),
            ["bypass_insulation"] = Percent(Balance.BypassSurgeInsulationDamage),
            ["impact_loose"] = Percent(Balance.ImpactLooseTerminal),
            ["emp_capacitor"] = Percent(Balance.EmpCapacitorDamage),
            ["cutout_loose"] = Percent(Balance.CutoutLooseTerminal),
            ["tighten_min"] = Percent(Balance.TightenMinEffect),
            ["cold_solder_skill"] = Number(Balance.ColdSolderSkill),

            // Live work
            ["shock_chance"] = Percent(Balance.LiveShockChance),
            ["shock_chance_wet"] = Percent(Balance.LiveShockChanceWet),
            ["vde_protection"] = Percent(Balance.VdeProtection),
            ["skill_protection"] = Percent(Balance.SkillProtection),
            ["workwear_protection"] = Percent(Balance.WorkwearProtection),
            ["suit_protection"] = Percent(Balance.SuitProtection),
            ["arc_capacitor"] = Percent(Balance.ArcFlashCapacitorDamage),

            // Open housing: the game's 100 pixels are a metre
            ["open_reach"] = (Balance.OpenHousingShockReach / 100.0f).ToString("0.#", CultureInfo.InvariantCulture),
            ["open_pause"] = Number(Balance.OpenHousingShockPause),

            // Sabotage, Multimeter, bots
            ["sabotage_loose"] = Percent(Balance.SabotageLooseTerminal),
            ["sabotage_insulation"] = Percent(Balance.SabotageInsulationDamage),
            ["exact_skill"] = Number(Balance.ExactReadingSkill),
            ["bot_retry_minutes"] = Number(Balance.BotRetryDelay / 60.0f),

            // Uses of a full consumable
            ["spray_uses"] = Number(MathF.Ceiling(100.0f / Balance.SprayUseCost)),
            ["wool_uses"] = Number(MathF.Ceiling(100.0f / Balance.SteelWoolUseCost)),
            ["tape_uses"] = Number(MathF.Ceiling(100.0f / Balance.TapeUseCost)),
        };

        // The starter kit, as StarterKit hands it out.
        AddKit(facts, "kit_fuses", ItemIds.Fuse);
        AddKit(facts, "kit_steelwool", ItemIds.SteelWool);
        AddKit(facts, "kit_spray", ItemIds.DryingSpray);
        AddKit(facts, "kit_tape", ItemIds.ElectricalTape);
        AddKit(facts, "kit_capacitors", ItemIds.Capacitor);
        AddKit(facts, "kit_irons", ItemIds.SolderingIron);

        return facts;
    }

    private static void AddKit(Dictionary<string, string> facts, string name, Identifier item)
    {
        facts[name] = StarterKit.Contents.Where(entry => entry.Item == item).Sum(entry => entry.Amount)
            .ToString(CultureInfo.InvariantCulture);
    }

    private static string Number(float value) => MathF.Round(value).ToString("0", CultureInfo.InvariantCulture);

    private static string Percent(float fraction) => Number(fraction * 100.0f);

    private static float RoundTo(float value, int step) => MathF.Round(value / step) * step;
}
