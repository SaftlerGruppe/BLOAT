using Barotrauma;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Mine;

/// <summary>
/// Lets a bot on a Mine Nearby trip stay outside (docs/MINE_NEARBY.md, 4.3, decision E6).
/// </summary>
/// <remarks>
/// <para>
/// Vanilla's <see cref="AIObjectiveFindSafety"/> gives any bot outside the sub a high priority to go back in, unless
/// its current order is one of a few vanilla types (<c>AIObjectiveFindSafety.GetPriority</c>). This postfix sets that
/// priority to 0 only while the bot's current order (or, with no order, its idle mining) is our trip and
/// <see cref="MiningSafety"/> says it's safe; in every other case vanilla's value stands, so vanilla brings the bot home.
/// </para>
/// <para>
/// Applied through the game's <c>IHarmonyProvider</c>, which removes it when the plugin unloads.
/// </para>
/// </remarks>
public static class FindSafetyPatch
{
    /// <summary>
    /// Applies the patch. Never throws: if the game changed (MQ7), mining trips get cut short by FindSafety, but the rest
    /// of the plugin (Restock included) keeps working.
    /// </summary>
    /// <returns>Whether the patch was applied.</returns>
    public static bool Apply(Harmony harmony)
    {
        try
        {
            var original = AccessTools.Method(typeof(AIObjectiveFindSafety), "GetPriority")
                ?? throw new MissingMethodException(nameof(AIObjectiveFindSafety), "GetPriority");
            harmony.Patch(original, postfix: new HarmonyMethod(typeof(FindSafetyPatch), nameof(Postfix)));
            return true;
        }
        catch (Exception e)
        {
            Core.Services.DebugConsole.NewMessage("[CrewExpanded] Couldn't patch AIObjectiveFindSafety.GetPriority "
                + $"({e.Message}); bots on Mine Nearby trips will be called back inside.", Color.Orange);
            return false;
        }
    }

    public static void Postfix(AIObjectiveFindSafety __instance, ref float __result)
    {
        if (__result <= 0.0f) { return; }
        Character character = __instance.character;
        // Only outside: inside, FindSafety is about fires, water and the like, which our order never overrides.
        if (character.CurrentHull != null) { return; }
        if (!IsOnTrip(__instance.objectiveManager)) { return; }
        if (!MiningSafety.IsSafeOutside(character)) { return; }
        __result = 0.0f;
        __instance.Priority = 0.0f;
    }

    /// <summary>
    /// The bot's current order is a Mine Nearby trip, or it has no order and its idle mining entry is on a trip (idle
    /// mining, off by default). Any other order the bot is given wins, and vanilla brings it home.
    /// </summary>
    private static bool IsOnTrip(AIObjectiveManager manager)
    {
        if (manager.CurrentOrder is AIObjectiveMineNearby { KeepsBotOutside: true }) { return true; }
        if (manager.CurrentOrder != null) { return false; }
        return manager.Objectives.Any(objective => objective is AIObjectiveMineNearby { KeepsBotOutside: true, IsAutonomous: true });
    }
}
