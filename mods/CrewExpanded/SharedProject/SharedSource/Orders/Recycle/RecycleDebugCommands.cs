using System.Globalization;
using Barotrauma;
using Barotrauma.Items.Components;
using CrewExpanded.Core;
using CrewExpanded.Core.Fabrication;

namespace CrewExpanded.Orders.Recycle;

/// <summary>
/// Cheat-only console commands for the Recycle tests (docs/RECYCLE.md 5). Registered through <see cref="DebugCommands"/>.
/// </summary>
public static class RecycleDebugCommands
{
    private const string RefillsCommand = "bloat_crewexpanded_refills";
    private const string TraceCommand = "bloat_crewexpanded_recycletrace";
    private const string AccessCommand = "bloat_crewexpanded_fabricatoraccess";
    private const string FabricateCommand = "bloat_crewexpanded_fabricate";
    private const string PuppetCommand = "bloat_crewexpanded_puppet";

    public static void Register()
    {
        DebugCommands.Register(RefillsCommand,
            $"{RefillsCommand} [character id]: Lists the refill recipes (the option that covers each, its ingredients), "
            + "the empty items aboard, and for each what's missing to refill it now. Without a character, the first bot of "
            + "the crew is asked. For testing the Recycle order.",
            Refills);

        DebugCommands.Register(TraceCommand,
            $"{TraceCommand} [on|off]: Prints what bots with the Recycle order decide (jobs, skipped items and fabricators, "
            + "what they say) to the console. Without an argument it switches the trace on or off. In multiplayer the trace "
            + "goes to the server console.",
            ToggleTrace, getValidArgs: static () => [["on", "off"]]);

        DebugCommands.Register(AccessCommand,
            $"{AccessCommand} [on|off]: \"off\" makes the mod behave as if the game's private Fabricator.StartFabricating "
            + "were missing (as after a game update that changed it), \"on\" undoes that. For testing.",
            ToggleAccess, getValidArgs: static () => [["on", "off"]]);

        DebugCommands.Register(FabricateCommand,
            $"{FabricateCommand} [fabricator id] [item identifier] [character id]: Starts the first recipe for the item on "
            + "the fabricator, with what's in its input, as the character, the way bots do. For testing.",
            Fabricate);

        DebugCommands.Register(PuppetCommand,
            $"{PuppetCommand} [character id] select [item id] | deselect | skill [identifier] [level] | dismiss [order identifier]: Makes a character "
            + "open an item's screen as a player would (it is moved next to the item first), close it again, sets one of "
            + "its skills, or dismisses one of its orders and keeps the others, as the crew list does. While it has the "
            + "screen open, its AI is off (as for a player at the screen). For testing.",
            Puppet);
    }

    private static void ToggleTrace(string[] args, Action<string> reply)
    {
        RecycleTrace.Enabled = args.Length > 0 ? args[0].Equals("on", StringComparison.OrdinalIgnoreCase) : !RecycleTrace.Enabled;
        reply($"Recycle trace {(RecycleTrace.Enabled ? "on" : "off")}.");
    }

    private static void ToggleAccess(string[] args, Action<string> reply)
    {
        if (args.Length > 0) { FabricatorAccess.SimulateMissing = args[0].Equals("off", StringComparison.OrdinalIgnoreCase); }
        reply($"Fabricator access {(FabricatorAccess.IsAvailable ? "available" : "unavailable")}"
            + (FabricatorAccess.SimulateMissing ? " (simulated)." : "."));
    }

    private static void Refills(string[] args, Action<string> reply)
    {
        Character? bot = args.Length > 0
            ? FindEntity(args[0]) as Character
            : Character.CharacterList.FirstOrDefault(c => c.IsBot && !c.IsDead && c.TeamID == CharacterTeamType.Team1);
        if (bot == null)
        {
            reply("No bot to ask.");
            return;
        }
        reply($"Fabricator access: {(FabricatorAccess.IsAvailable ? "available" : "unavailable")}.");
        foreach (var (identifier, refills) in RefillRecipes.All.OrderBy(entry => entry.Key.Value))
        {
            ItemPrefab prefab = ItemPrefab.Prefabs[identifier];
            foreach (RefillRecipes.Refill refill in refills)
            {
                reply($"  {identifier}: option {RefillRecipes.KindOf(prefab)}, category {prefab.Category}, tags [{string.Join(",", prefab.Tags)}], "
                    + $"needs {string.Join(" + ", refill.Recipe.RequiredItems.Select(Recipes.Describe))}");
            }
        }
        List<Fabricator> fabricators = Recipes.FindFabricators(bot);
        reply($"{fabricators.Count} fabricator(s) {bot.Name} may use: "
            + string.Join(", ", fabricators.Select(f => $"{f.Item.Name} ({f.Item.ID}) {Recipes.CheckFree(f, bot)}")));
        foreach (Item empty in Item.ItemList.Where(item => !item.Removed && RefillRecipes.IsEmpty(item)))
        {
            string where = empty.Container is Item container ? $"in {container.Prefab.Identifier} ({container.ID})" : "loose";
            string state = Recipes.IsTakeable(empty, bot) ? "takeable" : "not takeable";
            foreach (RefillRecipes.Refill refill in RefillRecipes.For(empty.Prefab))
            {
                Fabricator? fabricator = fabricators.FirstOrDefault(f => Recipes.CanRun(f, refill.Recipe, bot));
                if (fabricator == null)
                {
                    reply($"  empty {empty.Prefab.Identifier} ({empty.ID}) {where}, {state}: no fabricator runs its recipe");
                    continue;
                }
                List<Item> candidates = Recipes.IngredientCandidates(refill.Recipe, fabricator, bot).Where(item => item != empty).ToList();
                bool ready = Recipes.PickIngredients(refill.Recipe, candidates, [refill.Empty], [empty], out var missing) != null;
                reply($"  empty {empty.Prefab.Identifier} ({empty.ID}) {where}, {state}: "
                    + (ready ? "ingredients aboard" : $"missing {string.Join(", ", missing.Select(Recipes.Describe))}"));
            }
        }
    }

    private static void Fabricate(string[] args, Action<string> reply)
    {
        if (args.Length < 3 || FindEntity(args[0]) is not Item { } item || item.GetComponent<Fabricator>() is not Fabricator fabricator
            || FindEntity(args[2]) is not Character character)
        {
            reply($"Usage: {FabricateCommand} [fabricator id] [item identifier] [character id]");
            return;
        }
        Identifier target = args[1].ToIdentifier();
        if (!ItemPrefab.Prefabs.TryGet(target, out ItemPrefab? prefab)
            || prefab.FabricationRecipes.Values.FirstOrDefault(recipe => Recipes.CanRun(fabricator, recipe, character)) is not FabricationRecipe recipe)
        {
            reply($"{fabricator.Item.Name} has no recipe for \"{args[1]}\".");
            return;
        }
        bool started = FabricatorAccess.TryStart(fabricator, recipe, character);
        reply(started ? $"Started {target} on {item.Name} ({item.ID})." : $"Couldn't start {target} on {item.Name} ({item.ID}).");
    }

    private static void Puppet(string[] args, Action<string> reply)
    {
        if (args.Length < 2 || FindEntity(args[0]) is not Character character)
        {
            reply($"Usage: {PuppetCommand} [character id] select [item id] | deselect | skill [identifier] [level] | dismiss [order identifier]");
            return;
        }
        switch (args[1].ToLowerInvariant())
        {
            case "select" when args.Length > 2 && FindEntity(args[2]) is Item item:
                // Its own AI would close the screen as soon as it walks or idles (AIObjectiveGoTo, AIObjectiveIdle), so
                // it's switched off while the character holds the screen, like a player standing at it.
                if (character.AIController != null) { character.AIController.Enabled = false; }
                character.TeleportTo(item.WorldPosition);
                character.SelectedItem = item;
                reply($"{character.Name} opened {item.Name} ({item.ID}).");
                break;
            case "deselect":
                character.SelectedItem = null;
                if (character.AIController != null) { character.AIController.Enabled = true; }
                reply($"{character.Name} closed what it had open.");
                break;
            case "skill" when args.Length > 3 && character.Info != null
                && float.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float level):
                character.Info.SetSkillLevel(args[2].ToIdentifier(), level);
                reply($"{character.Name}'s {args[2]} is now {character.GetSkillLevel(args[2].ToIdentifier())}.");
                break;
            case "dismiss" when args.Length > 2
                && character.CurrentOrders.FirstOrDefault(order => order.Identifier == args[2].ToIdentifier()) is Order order:
                // A dismissal names its order, so the character's other orders stay (AIObjectiveManager.SetOrder).
                character.SetOrder(order.GetDismissal(), isNewOrder: true, speak: false, force: true);
                reply($"{character.Name} no longer has the order {order.Identifier}.");
                break;
            default:
                reply($"Usage: {PuppetCommand} [character id] select [item id] | deselect | skill [identifier] [level] | dismiss [order identifier]");
                break;
        }
    }

    private static Entity? FindEntity(string arg)
    {
        return ushort.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort id) ? Entity.FindEntityByID(id) : null;
    }
}
