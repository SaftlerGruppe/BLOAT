using Barotrauma;
using Barotrauma.Plugins;
using CrewExpanded.Core;
#if SERVER
using Barotrauma.Networking;
#endif

namespace CrewExpanded.Orders.Restock;

/// <summary>
/// Cheat-only console commands that make the Restock Equipment tests repeatable (plan, section 7).
/// They need "enablecheats" in singleplayer; in multiplayer they run on the server and need console permissions.
/// The game removes them when the plugin unloads.
/// </summary>
public static class RestockDebugCommands
{
    private const string DrainCommand = "bloat_crewexpanded_drain";
    private const string TargetsCommand = "bloat_crewexpanded_targets";

    private static readonly string[] OptionNames = ["all", "oxygen", "batteries", "ammo"];

    public static void Register()
    {
        RegisterCommand(DrainCommand,
            $"{DrainCommand} [all|oxygen|batteries|ammo]: Empties spare oxygen tanks and battery cells (loose, in cabinets, "
            + "crates or toolboxes, but not in their refillers/chargers) and the ammo in turret loaders, in your submarine. For testing the Restock Equipment order.",
            Drain, getValidArgs: static () => [OptionNames]);

        RegisterCommand(TargetsCommand,
            $"{TargetsCommand}: Lists what every bot with a Restock Equipment order is restocking.",
            ListTargets);
    }

    /// <summary>
    /// Registers a command that runs where the bots' AI runs: locally in singleplayer, on the server in
    /// multiplayer (clients relay it there), replying to whoever typed it.
    /// </summary>
    private static void RegisterCommand(string name, string help, Action<string[], Action<string>> run,
        Func<string[][]>? getValidArgs = null)
    {
        Action<string> replyLocal = static message => Services.DebugConsole.NewMessage(message);
#if SERVER
        Services.DebugConsole.RegisterCommand(name, help, CommandFlags.IsCheat,
            onCommandExecuted: args => run(args, replyLocal),
            onCommandExecutedByClient: (client, _, args) => run(args, message => GameMain.Server?.SendConsoleMessage(message, client)),
            getValidArgs: getValidArgs);
#else
        Services.DebugConsole.RegisterCommand(name, help, CommandFlags.IsCheat,
            onCommandExecuted: args => run(args, replyLocal),
            getValidArgs: getValidArgs);
#endif
    }

    private static void Drain(string[] args, Action<string> reply)
    {
        string optionName = args.Length > 0 ? args[0] : "all";
        var categories = RestockCategory.ForOption(optionName.ToIdentifier());
        if (categories.Length == 0)
        {
            reply($"Unknown option \"{optionName}\". Use one of: {string.Join(", ", OptionNames)}.");
            return;
        }
        if (Submarine.MainSub == null)
        {
            reply("No submarine is loaded.");
            return;
        }

        // The main sub and docked player subs (shuttles), but never a docked outpost.
        HashSet<Submarine> playerSubs =
        [
            Submarine.MainSub,
            .. Submarine.MainSub.GetConnectedSubs().Where(static sub => sub.Info?.Type == SubmarineType.Player),
        ];
        int drained = 0;
        foreach (Item item in Item.ItemList.ToList())
        {
            if (item.Removed || !playerSubs.Contains(item.Submarine)) { continue; }
            // Never touch what characters carry or wear.
            if (item.GetRootInventoryOwner() is Character) { continue; }
            if (!categories.Any(category => ShouldDrain(item, category))) { continue; }

            item.Condition = 0.0f;
            drained++;
        }
        reply($"Emptied {drained} item(s) ({optionName}).");
    }

    /// <summary>
    /// Tags of plain storage: cabinets and shelves ("container"), crates ("crate"), cargo shelves ("cargocontainer")
    /// and toolboxes ("mobilecontainer"). Diving gear and devices have none of these.
    /// </summary>
    private static readonly Identifier[] StorageTags =
        new[] { "container", "crate", "cargocontainer", "mobilecontainer" }.Select(static tag => tag.ToIdentifier()).ToArray();

    private static readonly Identifier DontTakeItemsTag = "donttakeitems".ToIdentifier();

    /// <summary>
    /// Spare tanks and cells lying loose or in any storage, which bots carry to the chargers/refillers, and ammo
    /// inside loaders.
    /// </summary>
    /// <remarks>
    /// Left alone: tanks and cells already in their chargers/refillers (they refill in place, so there's nothing
    /// for a bot to do), the ones inside diving gear and devices (stored diving gear is milestone M2), and storage
    /// bots aren't allowed to take from.
    /// </remarks>
    private static bool ShouldDrain(Item item, RestockCategory category)
    {
        Item? container = item.Container;
        if (category.SupplyTag is not Identifier supplyTag)
        {
            return container != null && category.MatchesContainer(container);
        }

        if (!item.HasTag(supplyTag)) { return false; }
        if (container == null) { return true; }
        if (category.MatchesContainer(container)) { return false; }
        if (container.HasTag(DontTakeItemsTag)) { return false; }
        return StorageTags.Any(tag => container.HasTag(tag));
    }

    private static void ListTargets(string[] args, Action<string> reply)
    {
        int bots = 0;
        foreach (Character character in Character.CharacterList)
        {
            if (character.AIController is not HumanAIController ai) { continue; }

            AIObjectiveManager manager = ai.ObjectiveManager;
            AIObjectiveRestock? restock =
                manager.CurrentOrders.Select(static order => order.Objective).OfType<AIObjectiveRestock>().FirstOrDefault()
                ?? manager.GetObjective<AIObjectiveRestock>();
            if (restock == null) { continue; }

            bots++;
            string working = restock.CurrentTarget is Item current ? Describe(current, restock) : "nothing";
            reply($"{character.Name} [{restock.Option}]: {restock.Targets.Count} target(s), working on {working}.");
            foreach (Item target in restock.Targets)
            {
                reply($"  - {Describe(target, restock)}");
            }
        }
        if (bots == 0)
        {
            reply("No bot has a Restock Equipment order.");
        }
    }

    private static string Describe(Item container, AIObjectiveRestock restock)
    {
        string category = restock.GetCategory(container)?.Option.Value ?? "?";
        string room = container.CurrentHull?.DisplayName.Value ?? "outside";
        return $"{container.Name} ({category}) in {room}";
    }
}
