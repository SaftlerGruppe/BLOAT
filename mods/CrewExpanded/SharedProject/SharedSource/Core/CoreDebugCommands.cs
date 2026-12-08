using System.Globalization;
using Barotrauma;
using Barotrauma.Items.Components;
using CrewExpanded.Core.Settings;

namespace CrewExpanded.Core;

/// <summary>
/// Cheat-only console commands for testing the shared parts (automated scenarios in tests/).
/// Registered through <see cref="DebugCommands"/>.
/// </summary>
public static class CoreDebugCommands
{
    private const string StorageCommand = "bloat_crewexpanded_storage";
    private const string SettingsCommand = "bloat_crewexpanded_settings";

    public static void Register()
    {
        DebugCommands.Register(StorageCommand,
            $"{StorageCommand} [item id or identifier] [character id]: Prints where a bot would put the item away "
            + "(Destinations.FindStorage) and that container's storage rank. An identifier means the newest item of that "
            + "kind. Without a character, the first bot of the crew is asked. For testing.",
            Storage);
        DebugCommands.Register(SettingsCommand,
            $"{SettingsCommand}: Lists the mod's settings by heading (identifier, advanced or not), each heading's text and every text "
            + "a setting or heading needs that no text file defines. For testing.",
            ListSettings);
    }

    private static void ListSettings(string[] args, Action<string> reply)
    {
        foreach (var group in SettingsRegistry.Entries.GroupBy(static entry => entry.Group))
        {
            reply($"[{group.Key.Key}] " + string.Join(", ", group.Select(static entry =>
                $"{entry.Setting.Identifier}{(entry.Advanced ? " (advanced)" : "")}")));
        }
        foreach (SettingGroup group in SettingGroup.All)
        {
            reply($"Heading [{group.Key}]: {group.Heading.Value}");
        }
        var missing = SettingsRegistry.MissingTexts().ToList();
        reply(missing.Count == 0 ? "Setting texts: all present" : $"Setting texts missing: {string.Join(", ", missing)}");
    }

    private static void Storage(string[] args, Action<string> reply)
    {
        if (args.Length < 1 || FindItem(args[0]) is not Item item)
        {
            reply($"Usage: {StorageCommand} [item id or identifier] [character id]; the item wasn't found.");
            return;
        }
        Character? character = args.Length > 1
            ? FindEntity(args[1]) as Character
            : Character.CharacterList.FirstOrDefault(c => c.IsBot && !c.IsDead && c.TeamID == CharacterTeamType.Team1);
        if (character == null)
        {
            reply("No character to ask.");
            return;
        }

        if (Destinations.FindStorage(item, character) is not ContainerSlot slot)
        {
            reply($"Storage for {item.Prefab.Identifier} ({item.ID}): none");
            return;
        }
        Item container = slot.Container.Item;
        int rank = Destinations.StorageRank(item, slot.Container);
        reply($"Storage for {item.Prefab.Identifier} ({item.ID}): {container.Prefab.Identifier} ({container.ID}), rank {rank}");
    }

    /// <summary>By id, or the newest item with that identifier (scenarios can't put entity ids into a command line).</summary>
    private static Item? FindItem(string arg)
    {
        if (FindEntity(arg) is Item byId) { return byId; }
        Identifier identifier = arg.ToIdentifier();
        return Item.ItemList.Where(item => !item.Removed && item.Prefab.Identifier == identifier).MaxBy(item => item.ID);
    }

    private static Entity? FindEntity(string arg)
    {
        return ushort.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort id) ? Entity.FindEntityByID(id) : null;
    }
}
