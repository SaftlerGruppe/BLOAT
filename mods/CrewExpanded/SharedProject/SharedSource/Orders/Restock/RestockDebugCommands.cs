using System.Globalization;
using Barotrauma;
using Barotrauma.Plugins;
using CrewExpanded.Core;
#if SERVER
using Barotrauma.Networking;
#endif

namespace CrewExpanded.Orders.Restock;

/// <summary>
/// Cheat-only console commands that make the Load Items (restocking) tests repeatable (plan, section 7).
/// They need "enablecheats" in singleplayer; in multiplayer they run on the server and need console permissions.
/// The game removes them when the plugin unloads.
/// </summary>
public static class RestockDebugCommands
{
    private const string DrainCommand = "bloat_crewexpanded_drain";
    private const string DrainGearCommand = "bloat_crewexpanded_draingear";
    private const string TargetsCommand = "bloat_crewexpanded_targets";

    private static readonly string[] OptionNames = ["all", "oxygen", "batteries", "ammo"];
    private static readonly string[] GearOptionNames = ["all", "oxygen", "batteries"];
    private static readonly string[] PercentExamples = ["0", "20", "30"];

    public static void Register()
    {
        RegisterCommand(DrainCommand,
            $"{DrainCommand} [all|oxygen|batteries|ammo] [percent]: Sets spare oxygen tanks and battery cells (loose, in "
            + "cabinets, crates or toolboxes, but not in their refillers/chargers) and the ammo in turret loaders, in your "
            + "submarine, to the given percentage (default 0). For testing the Load Items order.",
            Drain, getValidArgs: static () => [OptionNames, PercentExamples]);

        RegisterCommand(DrainGearCommand,
            $"{DrainGearCommand} [all|oxygen|batteries] [percent]: Sets the tanks in stored diving suits and masks and the "
            + "cells in stored devices (not worn or carried), in your submarine, to the given percentage (default 0). "
            + "For testing the Load Items order.",
            DrainGear, getValidArgs: static () => [GearOptionNames, PercentExamples]);

        RegisterCommand(TargetsCommand,
            $"{TargetsCommand}: Lists what every bot with a Load Items order or idle restocking is working on.",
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
        if (!TryParseArgs(args, OptionNames, reply, out string optionName, out float percent)) { return; }
        var categories = RestockKind.ForOption(ToOrderOption(optionName)).OfType<RestockCategory>().ToArray();

        int drained = SetCondition(item => categories.Any(category => IsSpareOrLoaded(item, category)), percent, reply);
        reply($"Set {drained} item(s) to {percent} % ({optionName}).");
    }

    private static void DrainGear(string[] args, Action<string> reply)
    {
        if (!TryParseArgs(args, GearOptionNames, reply, out string optionName, out float percent)) { return; }
        var gearKinds = RestockKind.ForOption(ToOrderOption(optionName)).OfType<GearRestock>().ToArray();

        int drained = SetCondition(item => gearKinds.Any(gear => IsInStoredGear(item, gear)), percent, reply);
        reply($"Set {drained} tank(s)/cell(s) in stored gear to {percent} % ({optionName}).");
    }

    /// <summary>The short command names map to the order's option identifiers.</summary>
    private static Identifier ToOrderOption(string name) => name switch
    {
        "oxygen" => RestockOrder.Options.OxygenTanks,
        "batteries" => RestockOrder.Options.BatteryCells,
        "ammo" => RestockOrder.Options.TurretAmmo,
        _ => RestockOrder.Options.All,
    };

    private static bool TryParseArgs(string[] args, string[] validOptions, Action<string> reply,
        out string optionName, out float percent)
    {
        optionName = args.Length > 0 ? args[0].ToLowerInvariant() : "all";
        percent = 0.0f;
        if (!validOptions.Contains(optionName))
        {
            reply($"Unknown option \"{optionName}\". Use one of: {string.Join(", ", validOptions)}.");
            return false;
        }
        if (args.Length > 1 && !(float.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out percent)
            && percent >= 0.0f && percent <= 100.0f))
        {
            reply($"\"{args[1]}\" is not a percentage from 0 to 100.");
            return false;
        }
        return true;
    }

    /// <summary>
    /// Sets matching items in the main sub and docked player subs (shuttles, never a docked outpost) to a
    /// percentage of their maximum condition. Never touches what characters carry or wear.
    /// </summary>
    private static int SetCondition(Func<Item, bool> matches, float percent, Action<string> reply)
    {
        if (Submarine.MainSub == null)
        {
            reply("No submarine is loaded.");
            return 0;
        }
        HashSet<Submarine> playerSubs =
        [
            Submarine.MainSub,
            .. Submarine.MainSub.GetConnectedSubs().Where(static sub => sub.Info?.Type == SubmarineType.Player),
        ];

        int changed = 0;
        foreach (Item item in Item.ItemList.ToList())
        {
            if (item.Removed) { continue; }
            Submarine? sub = (item.RootContainer ?? item).Submarine;
            if (sub == null || !playerSubs.Contains(sub)) { continue; }
            if (ItemQueries.IsHeldByCharacter(item)) { continue; }
            if (!matches(item)) { continue; }

            item.Condition = item.MaxCondition * percent / 100.0f;
            changed++;
        }
        return changed;
    }

    /// <summary>
    /// Spare tanks and cells lying loose or in any storage, which bots carry to the chargers/refillers, and ammo
    /// inside loaders.
    /// </summary>
    /// <remarks>
    /// Left alone: tanks and cells already in their chargers/refillers (they refill in place, so there's nothing
    /// for a bot to do), the ones inside diving gear and devices (see <see cref="DrainGearCommand"/>), and storage
    /// bots aren't allowed to take from.
    /// </remarks>
    private static bool IsSpareOrLoaded(Item item, RestockCategory category)
    {
        Item? container = item.Container;
        if (category.SupplyTag is not Identifier supplyTag)
        {
            return container != null && category.Matches(container);
        }

        if (!item.HasTag(supplyTag)) { return false; }
        if (container == null) { return true; }
        if (category.Matches(container)) { return false; }
        if (ItemQueries.IsInNoTakeContainer(item)) { return false; }
        // Not the cell that powers an artifact case or a cargo scooter.
        return ItemQueries.IsPlainStorage(container) && !ItemQueries.HasSlotFor(container, supplyTag);
    }

    /// <summary>The tank or cell in the supply slot of stored diving gear or a stored device.</summary>
    private static bool IsInStoredGear(Item item, GearRestock gear)
    {
        if (!item.HasTag(gear.SupplyTag) || item.Container is not Item owner) { return false; }
        if (!gear.Matches(owner) || gear.GetSupplySlot(owner) is not ContainerSlot slot) { return false; }
        return slot.GetContents().Contains(item);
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
            string mode = manager.IsOrder(restock) ? "order" : "idle";
            reply($"{character.Name} [{restock.Option}, {mode}]: {restock.Targets.Count} target(s), working on {working}.");
            foreach (Item target in restock.Targets)
            {
                reply($"  - {Describe(target, restock)}");
            }
        }
        if (bots == 0)
        {
            reply("No bot has a Load Items order or idle restocking.");
        }
    }

    private static string Describe(Item target, AIObjectiveRestock restock)
    {
        string kind = restock.GetKind(target)?.Name ?? "?";
        string room = (target.RootContainer ?? target).CurrentHull?.DisplayName.Value ?? "outside";
        string place = target.Container is Item container ? $" in {container.Name}," : "";
        return $"{target.Name} ({kind}){place} in {room}";
    }
}
