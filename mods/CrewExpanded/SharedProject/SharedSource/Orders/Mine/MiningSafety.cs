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
}
