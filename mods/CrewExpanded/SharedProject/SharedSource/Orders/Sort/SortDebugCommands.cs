using System.Globalization;
using Barotrauma;
using CrewExpanded.Core;

namespace CrewExpanded.Orders.Sort;

/// <summary>
/// Cheat-only console commands for testing Sort Storage (docs/SORT_STORAGE.md 5, automated scenarios in tests/).
/// Registered through <see cref="DebugCommands"/>.
/// </summary>
public static class SortDebugCommands
{
    private const string MisplacedCommand = "bloat_crewexpanded_misplaced";
    private const string TraceCommand = "bloat_crewexpanded_sorttrace";
    private const string HoldCommand = "bloat_crewexpanded_hold";

    public static void Register()
    {
        DebugCommands.Register(MisplacedCommand,
            $"{MisplacedCommand} [character id]: Lists the items a bot with the Sort Storage order would move now: what it "
            + "carries but doesn't need, then stored items with a strictly better container that has room, each with its "
            + "current and best container and their ranks. Without a character, the first bot of the crew is asked. For testing.",
            Misplaced);
        DebugCommands.Register(TraceCommand,
            $"{TraceCommand} [on|off]: Prints what bots with the Sort Storage order decide (which item they move where, and "
            + "what they give up on) to the console. Without an argument it switches the trace on or off. In multiplayer "
            + "the trace goes to the server console.",
            ToggleTrace, getValidArgs: static () => [["on", "off"]]);
        DebugCommands.Register(HoldCommand,
            $"{HoldCommand} [item id] [character id] [hands|back]: Puts the item into the character's hands (e.g. a weapon a "
            + "bot should be holding), or with back into its bag slot, where vanilla slings a weapon it isn't using. For "
            + "testing: spawning into a character's inventory fills pockets or worn slots first.",
            Hold);
    }

    private static void Hold(string[] args, Action<string> reply)
    {
        Item? item = args.Length > 0 ? FindEntity(args[0]) as Item : null;
        Character? character = args.Length > 1 ? FindEntity(args[1]) as Character : null;
        if (item == null || character?.Inventory == null)
        {
            reply($"Usage: {HoldCommand} [item id] [character id]; item or character not found.");
            return;
        }
        bool back = args.Length > 2 && args[2].Equals("back", StringComparison.OrdinalIgnoreCase);
        InvSlotType wanted = back ? InvSlotType.Bag : InvSlotType.LeftHand | InvSlotType.RightHand;
        List<InvSlotType> targetSlots = item.AllowedSlots.Where(slots => slots != InvSlotType.None && (slots & ~wanted) == 0).ToList();
        bool held = targetSlots.Count > 0 && character.Inventory.TryPutItem(item, character, targetSlots);
        string slots = string.Join(", ", character.Inventory.FindIndices(item).Select(i => character.Inventory.SlotTypes[i]));
        reply(held ? $"{character.Name} holds {MisplacedItems.Describe(item)} (slots: {slots})." : $"{character.Name} can't hold {MisplacedItems.Describe(item)} (slots: {slots}).");
    }

    private static Entity? FindEntity(string arg)
    {
        return ushort.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort id) ? Entity.FindEntityByID(id) : null;
    }

    private static void Misplaced(string[] args, Action<string> reply)
    {
        Character? character = args.Length > 0
            ? ushort.TryParse(args[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort id) ? Entity.FindEntityByID(id) as Character : null
            : Character.CharacterList.FirstOrDefault(c => c.IsBot && !c.IsDead && c.TeamID == CharacterTeamType.Team1);
        if (character == null)
        {
            reply($"Usage: {MisplacedCommand} [character id]; no such bot.");
            return;
        }
        foreach (var (item, keptBecause) in MisplacedItems.CarriedItems(character).Where(entry => entry.KeptBecause != null))
        {
            reply($"Kept: {MisplacedItems.Describe(item)} ({keptBecause})");
        }
        int count = 0;
        foreach (SortMove move in MisplacedItems.FindAll(character))
        {
            reply($"Misplaced: {MisplacedItems.Describe(move, character)}");
            count++;
        }
        reply($"Misplaced items: {count} for {character.Name} ({character.ID})");
    }

    private static void ToggleTrace(string[] args, Action<string> reply)
    {
        SortTrace.Enabled = args.Length > 0 ? args[0].Equals("on", StringComparison.OrdinalIgnoreCase) : !SortTrace.Enabled;
        reply($"Sort trace {(SortTrace.Enabled ? "on" : "off")}.");
    }
}
