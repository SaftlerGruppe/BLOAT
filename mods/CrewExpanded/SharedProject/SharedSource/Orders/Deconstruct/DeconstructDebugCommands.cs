using System.Globalization;
using Barotrauma;
using Barotrauma.Items.Components;
using CrewExpanded.Core;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Deconstruct;

/// <summary>
/// Cheat-only console commands for the Deconstruct tests (docs/DECONSTRUCT.md, section 6).
/// Registered through <see cref="DebugCommands"/>.
/// </summary>
public static class DeconstructDebugCommands
{
    private const string ListCommand = "bloat_crewexpanded_deconstructors";
    private const string MarkCommand = "bloat_crewexpanded_markdeconstruct";
    private const string LinkCommand = "bloat_crewexpanded_linkdeconstructor";
    private const string TraceCommand = "bloat_crewexpanded_deconstructtrace";
    private const string SpawnFixtureCommand = "bloat_crewexpanded_spawnfixture";

    private const int MaxMarkCount = 20;

    public static void Register()
    {
        DebugCommands.Register(ListCommand,
            $"{ListCommand}: Lists the deconstructors the first bot of the crew may use, with their input, output, "
            + "whether they are linked to a fabricator, and who has claimed what. For testing the Deconstruct order.",
            List);

        DebugCommands.Register(MarkCommand,
            $"{MarkCommand} [item id or identifier] [count] [container id]: Marks items for deconstruction, like the "
            + $"Deconstruct command on an item does. An identifier marks the items of that kind with the highest ids (default 1, "
            + $"at most {MaxMarkCount}); with a container id, only items directly in that container. For testing.",
            Mark);

        DebugCommands.Register(LinkCommand,
            $"{LinkCommand} [item id or identifier]: Links the deconstructor nearest to the item with it, both ways, "
            + "as the submarine editor does (e.g. a cabinet the output goes into, or a fabricator). Server-side only, "
            + "lasts until the round ends. For testing.",
            Link);

        DebugCommands.Register(TraceCommand,
            $"{TraceCommand} [on|off]: Prints what bots with the Deconstruct order decide (what they feed, collect and "
            + "store, and why they skip something) to the console. Without an argument it switches the trace on or off. "
            + "In multiplayer the trace goes to the server console.",
            ToggleTrace, getValidArgs: static () => [["on", "off"]]);

        DebugCommands.Register(SpawnFixtureCommand,
            $"{SpawnFixtureCommand} [item identifier] [marker item id or identifier]: Spawns an item (e.g. a deconstructor "
            + "or a cabinet) where the marker item is, as part of the marker's submarine, so a docked outpost can get one. "
            + "Items without a physics body spawned at a world position belong to no submarine. For testing.",
            SpawnFixture);
    }

    private static void SpawnFixture(string[] args, Action<string> reply)
    {
        if (args.Length < 2 || !ItemPrefab.Prefabs.TryGet(args[0].ToIdentifier(), out ItemPrefab? prefab))
        {
            reply($"Usage: {SpawnFixtureCommand} [item identifier] [marker item id or identifier]; the item identifier wasn't found.");
            return;
        }
        if (FindItems(args[1], 1).FirstOrDefault() is not Item { Submarine: Submarine sub } marker)
        {
            reply($"No marker item \"{args[1]}\" in a submarine found.");
            return;
        }
        if (Entity.Spawner == null)
        {
            reply("No round is running.");
            return;
        }
        // With a submarine the position is relative to it (EntitySpawner.ItemSpawnInfo).
        Entity.Spawner.AddItemToSpawnQueue(prefab, marker.Position, sub, onSpawned: item =>
            Services.DebugConsole.NewMessage($"Spawned {item.Name} ({item.ID}) in {sub.Info.DisplayName.Value}.", Color.White));
        reply($"Spawning {prefab.Name} at {marker.Name} ({marker.ID}) in {sub.Info.DisplayName.Value}.");
    }

    private static void ToggleTrace(string[] args, Action<string> reply)
    {
        DeconstructTrace.Enabled = args.Length > 0 ? args[0].Equals("on", StringComparison.OrdinalIgnoreCase) : !DeconstructTrace.Enabled;
        reply($"Deconstruct trace {(DeconstructTrace.Enabled ? "on" : "off")}.");
    }

    private static void List(string[] args, Action<string> reply)
    {
        Character? bot = Character.CharacterList.FirstOrDefault(c => c.IsBot && !c.IsDead && c.TeamID == CharacterTeamType.Team1);
        if (bot == null)
        {
            reply("No bot in the crew to ask.");
            return;
        }
        List<Deconstructor> usable = DeconstructorQueries.FindUsable(bot);
        reply($"{usable.Count} deconstructor(s) {bot.Name} may use; {Item.DeconstructItems.Count} item(s) marked for deconstruction.");
        foreach (Deconstructor deconstructor in usable)
        {
            Item item = deconstructor.Item;
            string where = item.Submarine?.Info?.DisplayName.Value ?? "no sub";
            reply($"  {item.Name} ({item.ID}) in {where}{(DeconstructorQueries.IsInOutpost(deconstructor) ? " (outpost)" : "")}: "
                + $"{(deconstructor.IsActive ? "running" : "idle")}, "
                + $"{(DeconstructorQueries.IsLinkedToFabricator(deconstructor) ? "linked to a fabricator" : "not linked to a fabricator")}, "
                + $"input [{Describe(deconstructor.InputContainer.Inventory.AllItems, bot)}], "
                + $"output [{Describe(deconstructor.OutputContainer.Inventory.AllItems, bot)}], "
                + $"{DeconstructorQueries.EmptySlots(deconstructor.OutputContainer.Inventory)} empty output slot(s)");
        }
    }

    private static string Describe(IEnumerable<Item> items, Character asking)
    {
        return string.Join(", ", items
            .GroupBy(item => item.Prefab.Identifier)
            .Select(group =>
            {
                int claimed = group.Count(item => TargetReservations.IsReservedByOther(item, asking));
                return $"{group.Count()}x {group.Key}{(claimed > 0 ? $" ({claimed} claimed)" : "")}";
            }));
    }

    private static void Mark(string[] args, Action<string> reply)
    {
        if (args.Length < 1)
        {
            reply($"Usage: {MarkCommand} [item id or identifier] [count] [container id]");
            return;
        }
        int count = 1;
        if (args.Length > 1 && !(int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out count)
            && count >= 1 && count <= MaxMarkCount))
        {
            reply($"\"{args[1]}\" is not a count from 1 to {MaxMarkCount}.");
            return;
        }
        // Ids are reused after items are removed, so the highest ids aren't always the newest items: a scenario names the
        // container it spawned into.
        Item? container = null;
        if (args.Length > 2 && (!ushort.TryParse(args[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort containerId)
            || (container = Entity.FindEntityByID(containerId) as Item) == null))
        {
            reply($"\"{args[2]}\" is not the id of a container item.");
            return;
        }
        List<Item> items = FindItems(args[0], count, container);
        if (items.Count == 0)
        {
            reply($"No item \"{args[0]}\" found.");
            return;
        }
        foreach (Item item in items) { Item.DeconstructItems.Add(item); }
        reply($"Marked {items.Count} item(s) for deconstruction: {string.Join(", ", items.Select(item => $"{item.Prefab.Identifier} ({item.ID})"))}");
    }

    private static void Link(string[] args, Action<string> reply)
    {
        if (args.Length < 1 || FindItems(args[0], 1).FirstOrDefault() is not Item target)
        {
            reply($"Usage: {LinkCommand} [item id or identifier]; the item wasn't found.");
            return;
        }
        Item? deconstructor = Item.ItemList
            .Where(item => !item.Removed && item.GetComponent<Deconstructor>() != null && item.Submarine == target.Submarine)
            .MinBy(item => Vector2.DistanceSquared(item.WorldPosition, target.WorldPosition));
        if (deconstructor == null)
        {
            reply($"No deconstructor in the same sub as {target.Name} ({target.ID}).");
            return;
        }
        if (!deconstructor.linkedTo.Contains(target)) { deconstructor.linkedTo.Add(target); }
        if (!target.linkedTo.Contains(deconstructor)) { target.linkedTo.Add(deconstructor); }
        reply($"Linked {deconstructor.Name} ({deconstructor.ID}) with {target.Name} ({target.ID}).");
    }

    /// <summary>By id, or the newest items with that identifier (scenarios can't put entity ids into a command line).</summary>
    private static List<Item> FindItems(string arg, int count, Item? container = null)
    {
        if (ushort.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort id))
        {
            return Entity.FindEntityByID(id) is Item byId ? [byId] : [];
        }
        Identifier identifier = arg.ToIdentifier();
        return Item.ItemList
            .Where(item => !item.Removed && item.Prefab.Identifier == identifier)
            .Where(item => container == null || item.Container == container)
            .OrderByDescending(item => item.ID)
            .Take(count)
            .ToList();
    }
}
