using Barotrauma;
using CrewExpanded.Core;

namespace CrewExpanded.Orders.Loot;

/// <summary>
/// Cheat-only console commands for the Loot Bodies tests (docs/LOOT_BODIES.md, section 6).
/// Registered through <see cref="DebugCommands"/>.
/// </summary>
public static class LootDebugCommands
{
    private const string MarkStolenCommand = "bloat_crewexpanded_markstolen";
    private const string LootablesCommand = "bloat_crewexpanded_lootables";
    private const string TraceCommand = "bloat_crewexpanded_loottrace";

    public static void Register()
    {
        DebugCommands.Register(MarkStolenCommand,
            $"{MarkStolenCommand} [item id]: Marks an item as outpost property (spawned in a non-player outpost, stealing "
            + "not allowed), so taking it is theft. For testing that looting bots leave such items alone.",
            MarkStolen);

        DebugCommands.Register(LootablesCommand,
            $"{LootablesCommand} [character]: Lists the dead characters near your crew and the items on them, with the reason "
            + "any of them wouldn't be looted. Judged for the given bot, or for the first bot of the crew.",
            ListLootables);

        DebugCommands.Register(TraceCommand,
            $"{TraceCommand} [on|off]: Prints what looting bots do (items picked, stored, skipped) to the console. Without "
            + "an argument it switches the trace on or off. In multiplayer the trace goes to the server console.",
            ToggleTrace, getValidArgs: static () => [["on", "off"]]);
    }

    private static void ToggleTrace(string[] args, Action<string> reply)
    {
        LootTrace.Enabled = args.Length > 0 ? args[0].Equals("on", StringComparison.OrdinalIgnoreCase) : !LootTrace.Enabled;
        reply($"Loot Bodies trace {(LootTrace.Enabled ? "on" : "off")}.");
    }

    private static void MarkStolen(string[] args, Action<string> reply)
    {
        if (args.Length == 0 || !ushort.TryParse(args[0], out ushort id) || Entity.FindEntityByID(id) is not Item item)
        {
            reply($"Usage: {MarkStolenCommand} [item id]");
            return;
        }
        item.SpawnedInNonPlayerOutpostOrSubmarine = true;
        item.AllowStealing = false;
        reply($"Marked {item.Prefab.Identifier} ({item.ID}) as outpost property: illegitimate {item.Illegitimate}.");
    }

    private static void ListLootables(string[] args, Action<string> reply)
    {
        Character? bot = args.Length > 0
            ? Character.CharacterList.FirstOrDefault(c => c.Name.Equals(string.Join(' ', args), StringComparison.OrdinalIgnoreCase))
            : Character.CharacterList.FirstOrDefault(static c => c.IsBot && c.IsOnPlayerTeam && !c.IsDead);
        if (bot == null)
        {
            reply("No bot to judge for.");
            return;
        }
        reply($"Lootables for {bot.Name}: may loot {LootTargets.MayLoot(bot)}, idle {AutonomousLooting.MayLoot(bot)}.");
        int count = 0;
        // The living too, with the reason they're refused: tests read it (a dead husk can't be kept on a headless server).
        foreach (Character body in Character.CharacterList.Where(c => c != bot && !c.Removed))
        {
            bool lootable = LootTargets.IsLootableBody(body, bot, out string reason);
            reply($"  {body.Name} ({body.ID}, {body.SpeciesName}): {(lootable ? "lootable" : reason)}"
                + $"{(lootable && !LootTargets.IsHullSafe(body, bot) ? ", room not safe" : "")}");
            if (body.Inventory == null || !body.IsDead) { continue; }
            foreach (Item item in body.Inventory.AllItems.Distinct())
            {
                bool itemOk = LootTargets.IsLootableItemOn(item, body, bot, out string itemReason);
                reply($"    {item.Prefab.Identifier} ({item.ID}): {(itemOk ? "lootable" : itemReason)}");
                if (lootable && itemOk) { count++; }
            }
        }
        // Fixed words around the number, so tests can match it exactly.
        reply($"Lootable items: {count}.");
    }
}
