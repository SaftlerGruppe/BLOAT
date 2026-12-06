using Barotrauma;
using CrewExpanded.Core;

namespace CrewExpanded.Orders.Mine;

/// <summary>
/// When a bot outside may keep working (docs/MINE_NEARBY.md, section 5). When this says no, the Harmony patch on
/// FindSafety steps aside and vanilla brings the bot home.
/// </summary>
/// <remarks>
/// M5 covers the suit and its tank and the bot's health. The distance-aware tank rule (MQ12), the time limit, enemies
/// and the sub moving follow in M8.
/// </remarks>
public static class MiningSafety
{
    /// <summary>Below this health a bot turns back.</summary>
    public const float MinHealthPercentage = 75.0f;

    public static bool IsSafeOutside(Character character)
    {
        if (character.IsDead || character.IsIncapacitated) { return false; }
        if (character.HealthPercentage < MinHealthPercentage) { return false; }
        // A suit rated for the depth, with a tank above the setting.
        return HumanAIController.HasDivingSuit(character, conditionPercentage: ModSettings.MiningReturnOxygen * 100.0f);
    }

    /// <summary>Extra tank (percentage points) a worn suit needs before setting out, so a trip isn't over at the airlock.</summary>
    public const float StartOxygenMargin = 10.0f;

    /// <summary>
    /// Whether a bot inside may set out. Without this it would leave, be unsafe at once, come back and leave again: the
    /// suit vanilla fetches only needs 10 % in its tank (AIObjectiveFindDivingGear.GetMinOxygen).
    /// </summary>
    /// <remarks>
    /// A bot without a suit on may go: the walk out fetches one. If that one's tank is low the trip ends at the airlock
    /// and the order waits a while before trying again (AIObjectiveMineNearby). Swapping tanks first comes in M8.
    /// </remarks>
    public static bool MayStartTrip(Character character)
    {
        if (character.IsDead || character.IsIncapacitated) { return false; }
        if (character.HealthPercentage < MinHealthPercentage) { return false; }
        bool wearsSuit = HumanAIController.HasDivingSuit(character, requireOxygenTank: false, requireSuitablePressureProtection: false);
        return !wearsSuit
            || HumanAIController.HasDivingSuit(character, conditionPercentage: ModSettings.MiningReturnOxygen * 100.0f + StartOxygenMargin);
    }
}
