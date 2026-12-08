using Barotrauma;
using Barotrauma.Items.Components;
using CrewExpanded.Core;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Mine;

/// <summary>
/// When a bot may go out and keep working outside (docs/MINE_NEARBY.md, section 5). When <see cref="IsSafeOutside"/>
/// says no, the order turns back and the Harmony patch on FindSafety steps aside, so vanilla brings the bot home too.
/// </summary>
/// <remarks>
/// <para>
/// <b>Oxygen (MQ12):</b> a fixed tank floor (the <c>MiningReturnOxygen</c> setting) isn't enough far from the sub, so the
/// tank must also cover the swim home: distance × <see cref="PathFactor"/> ÷ <see cref="SwimSpeed"/> × the tank's drain,
/// plus <see cref="OxygenMargin"/>. A suit drains its tank by 0.3 %/s (oxygenite 0.5 %/s, divinggear.xml); the order
/// measures the real drain on each trip and reports it here (<see cref="ReportDrain"/>), so the FindSafety patch and
/// the order judge by the same numbers. Outside, bots swim fast once more than 3 m from their goal
/// (AIObjectiveGoTo.ShouldRun): 2.5 m/s, less 20 % for a diving suit (HumanSwimFast.xml, divinggear.xml).
/// </para>
/// <para>
/// <b>Depth:</b> a resource is too deep when it lies below the worn suit's rating less vanilla's warning margin, the
/// rule vanilla uses for suits (AIObjectiveFindDivingGear.IsSuitablePressureProtection).
/// </para>
/// <para>
/// <b>Enemies:</b> anything hostile, alive and conscious within <see cref="EnemyDistance"/>, filtered like vanilla's
/// SpotEnemies (same submarine, so monsters inside wrecks don't count). Checked at most once a second per bot.
/// </para>
/// </remarks>
public static class MiningSafety
{
    /// <summary>Below this health a bot turns back.</summary>
    public static float MinHealthPercentage => ModSettings.Mine.MinHealth.Value * 100.0f;
    /// <summary>Tank percentage points kept in reserve on top of the swim home.</summary>
    public static float OxygenMargin => ModSettings.Mine.OxygenMargin.Value * 100.0f;
    /// <summary>Extra tank a bot needs before setting out, so a trip isn't over at the airlock.</summary>
    public const float StartOxygenMargin = 10.0f;
    /// <summary>Default tank drain in %/s (plain oxygen tank in a diving suit) until a trip has measured it.</summary>
    public const float DefaultDrain = 0.3f;
    /// <summary>Swimming speed outside in a diving suit, m/s.</summary>
    public const float SwimSpeed = 2.0f;
    /// <summary>Paths around rock are longer than the straight line.</summary>
    public const float PathFactor = 1.3f;
    /// <summary>How close a threat makes a bot turn back (and keeps bots in), metres.</summary>
    public static float EnemyDistance => ModSettings.Mine.EnemyDistance.Value;
    private const double EnemyCheckInterval = 1.0;

    private static readonly Identifier OxygenSource = "oxygensource".ToIdentifier();
    private static readonly Dictionary<Character, float> drains = new();
    private static readonly Dictionary<Character, (double Until, Character? Enemy)> enemyChecks = new();
    /// <summary>The same for "near the sub", which waiting bots ask every update.</summary>
    private static readonly Dictionary<Character, (double Until, Character? Enemy)> subEnemyChecks = new();

    // ---- Decisions ----

    /// <summary>Whether a bot outside may keep working. Also what the FindSafety patch asks.</summary>
    public static bool IsSafeOutside(Character character) => UnsafeReason(character) == null;

    /// <summary>Why a bot outside should turn back, or null if it's safe. For the trace.</summary>
    public static string? UnsafeReason(Character character)
    {
        if (character.IsDead || character.IsIncapacitated) { return "incapacitated"; }
        if (character.HealthPercentage < MinHealthPercentage) { return $"health {character.HealthPercentage:0} %"; }
        if (SuitTankPercentage(character) is not float tank) { return "no diving suit"; }
        float needed = OxygenToReturn(character, character.WorldPosition);
        if (tank < needed) { return $"tank {tank:0} % < {needed:0} % needed to get back"; }
        if (FindEnemy(character) is Character enemy) { return $"{enemy.Name} nearby"; }
        return null;
    }

    /// <summary>Healthy and conscious enough to go out (checked inside, before a trip).</summary>
    public static bool IsFit(Character character)
    {
        return !character.IsDead && !character.IsIncapacitated && character.HealthPercentage >= MinHealthPercentage;
    }

    /// <summary>Tank percentage a bot inside needs before setting out for a target: the target's budget plus a start margin.</summary>
    public static float StartOxygenNeeded(Character character, Vector2 targetPosition, float workSeconds)
    {
        return OxygenForTarget(character, character.WorldPosition, targetPosition, workSeconds) + StartOxygenMargin;
    }

    /// <summary>
    /// Whether the worn suit's tank covers going from <paramref name="from"/> to a target, working there and getting
    /// back from it with the reserve left: the per-target budget, so far targets aren't even started.
    /// </summary>
    public static bool CanAffordTarget(Character character, Vector2 from, Vector2 targetPosition, float workSeconds)
    {
        if (SuitTankPercentage(character) is not float tank) { return true; }
        return tank >= OxygenForTarget(character, from, targetPosition, workSeconds);
    }

    /// <summary>Whether a resource lies deeper than the worn suit allows. Without a suit on, nothing is too deep yet.</summary>
    public static bool IsTooDeep(Character character, Item resource)
    {
        if (SuitProtection(character) is not float protection || Level.Loaded is not Level level) { return false; }
        return level.GetRealWorldDepth(resource.WorldPosition.Y) + Steering.PressureWarningThreshold > protection;
    }

    // ---- Oxygen ----

    /// <summary>Tank percentage needed to swim from <paramref name="position"/> back to the sub, with the reserve and the floor.</summary>
    public static float OxygenToReturn(Character character, Vector2 position)
    {
        float floor = ModSettings.Mine.ReturnOxygen.Value * 100.0f;
        float swim = SwimCost(character, DistanceToSubMeters(character, position)) + OxygenMargin;
        return Math.Max(floor, swim);
    }

    /// <summary>Tank needed to reach the target, work there and still have <see cref="OxygenToReturn"/> from there.</summary>
    public static float OxygenForTarget(Character character, Vector2 from, Vector2 targetPosition, float workSeconds)
    {
        float there = SwimCost(character, MiningTargets.ToMeters(Vector2.Distance(from, targetPosition)));
        return there + workSeconds * Drain(character) + OxygenToReturn(character, targetPosition);
    }

    private static float SwimCost(Character character, float meters) => meters * PathFactor / SwimSpeed * Drain(character);

    /// <summary>Straight-line distance to the outside of the home sub, roughly (its centre less half its size).</summary>
    public static float DistanceToSubMeters(Character character, Vector2 position)
    {
        if (ItemQueries.HomeSub(character) is not Submarine home) { return 0.0f; }
        float halfSize = Math.Max(home.Borders.Width, home.Borders.Height) / 2.0f;
        return MiningTargets.ToMeters(Math.Max(0.0f, Vector2.Distance(position, home.WorldPosition) - halfSize));
    }

    public static float Drain(Character character) => drains.TryGetValue(character, out float drain) ? drain : DefaultDrain;

    /// <summary>The order's measurement of how fast this bot's tank drains (%/s); never below the default.</summary>
    public static void ReportDrain(Character character, float drainPerSecond)
    {
        drains[character] = Math.Max(DefaultDrain, drainPerSecond);
    }

    /// <summary>The worn suit's tank level, or null without a suit on.</summary>
    public static float? SuitTankPercentage(Character character)
    {
        if (WornSuit(character) is not Item suit) { return null; }
        return suit.OwnInventory?.AllItems.Where(item => item.HasTag(OxygenSource)).Select(item => item.ConditionPercentage).DefaultIfEmpty(0.0f).Max() ?? 0.0f;
    }

    public static float? SuitProtection(Character character) => WornSuit(character)?.GetComponent<Wearable>()?.PressureProtection;

    public static Item? WornSuit(Character character)
    {
        return HumanAIController.HasDivingSuit(character, out Item suit, requireOxygenTank: false, requireSuitablePressureProtection: false) ? suit : null;
    }

    // ---- Enemies ----

    /// <summary>
    /// The nearest threat within <see cref="EnemyDistance"/> of the bot (or of <paramref name="nearSubOf"/>'s sub),
    /// as vanilla's SpotEnemies filters them. Cached for a second per bot and question: the FindSafety patch and waiting
    /// bots ask every update.
    /// </summary>
    public static Character? FindEnemy(Character character, Character? nearSubOf = null)
    {
        var cache = nearSubOf == null ? enemyChecks : subEnemyChecks;
        if (cache.TryGetValue(character, out var cached) && Timing.TotalTime < cached.Until)
        {
            return cached.Enemy is { Removed: false, IsDead: false } ? cached.Enemy : null;
        }
        Character? found = null;
        float closest = float.MaxValue;
        foreach (Character other in Character.CharacterList)
        {
            if (other == character || other.Removed || other.IsDead || other.IsIncapacitated || other.InDetectable) { continue; }
            // Outside means no sub; a monster inside a wreck or another sub isn't out here.
            if (other.Submarine != null) { continue; }
            if (HumanAIController.IsFriendly(character, other)) { continue; }
            float distance = nearSubOf != null
                ? DistanceToSubMeters(nearSubOf, other.WorldPosition)
                : MiningTargets.ToMeters(Vector2.Distance(character.WorldPosition, other.WorldPosition));
            if (distance < EnemyDistance && distance < closest)
            {
                closest = distance;
                found = other;
            }
        }
        cache[character] = (Timing.TotalTime + EnemyCheckInterval, found);
        return found;
    }

    private const double PruneIntervalSeconds = 0.5;
    private static double nextPruneTime;

    /// <summary>The plugin's post-update hook: prunes now and then.</summary>
    public static void Update()
    {
        if (Timing.TotalTime < nextPruneTime) { return; }
        nextPruneTime = Timing.TotalTime + PruneIntervalSeconds;
        Prune();
    }

    /// <summary>Forgets per-bot data; also drops dead or removed bots.</summary>
    public static void Prune()
    {
        foreach (Character gone in drains.Keys.Where(c => c.Removed || c.IsDead).ToList()) { drains.Remove(gone); }
        foreach (Character gone in enemyChecks.Keys.Where(c => c.Removed || c.IsDead).ToList()) { enemyChecks.Remove(gone); }
        foreach (Character gone in subEnemyChecks.Keys.Where(c => c.Removed || c.IsDead).ToList()) { subEnemyChecks.Remove(gone); }
    }

    public static void Clear()
    {
        nextPruneTime = 0.0;
        drains.Clear();
        enemyChecks.Clear();
        subEnemyChecks.Clear();
    }
}
