using System.Globalization;
using Barotrauma;
using CrewExpanded.Core;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Clean;

/// <summary>
/// Cheat-only console commands for the Clean Stains tests (docs/CLEAN_STAINS.md, section 7).
/// Registered through <see cref="DebugCommands"/>.
/// </summary>
public static class CleanDebugCommands
{
    private const string StainsCommand = "bloat_crewexpanded_stains";
    private const string SpawnCommand = "bloat_crewexpanded_spawnstains";
    private const string TraceCommand = "bloat_crewexpanded_cleantrace";

    private const int MaxSpawnCount = 10;
    private static readonly string[] VanillaKinds =
    [
        "blood", "blackblood", "vomitsplatter", "burnt", "explosion", "oilyspatter", "fruitsplatter1", "fruitsplatter_red",
        "fruitsplatter_green", "fruitsplatter_blue", "fruitsplatter_black", "fruitsplatter_white", "fruitsplatter_brown",
    ];
    private static readonly string[] CountExamples = ["1", "3", "6"];

    public static void Register()
    {
        DebugCommands.Register(StainsCommand,
            $"{StainsCommand}: Lists the stains the mod knows of in your submarine (and subs docked to it): kind, room, alpha "
            + "and how many wall sections each covers. For testing the Clean Stains order.",
            ListStains);

        DebugCommands.Register(SpawnCommand,
            $"{SpawnCommand} [kind] [count] [item]: Adds up to {MaxSpawnCount} stains (default: 3 of kind blood) on the wall "
            + "of the room you're in, or of the room of the newest item with the given identifier (e.g. a marker item "
            + "spawned for a test). Kinds are decal identifiers such as blood, blackblood, vomitsplatter, burnt.",
            SpawnStains, getValidArgs: static () => [VanillaKinds, CountExamples]);

        DebugCommands.Register(TraceCommand,
            $"{TraceCommand} [on|off]: Prints what cleaning bots decide (getting ready, stains picked, spraying, why they "
            + "give up) to the console. Without an argument it switches the trace on or off. In multiplayer the trace goes "
            + "to the server console.",
            ToggleTrace, getValidArgs: static () => [["on", "off"]]);
    }

    private static void ToggleTrace(string[] args, Action<string> reply)
    {
        CleanTrace.Enabled = args.Length > 0 ? args[0].Equals("on", StringComparison.OrdinalIgnoreCase) : !CleanTrace.Enabled;
        reply($"Clean Stains trace {(CleanTrace.Enabled ? "on" : "off")}.");
    }

    private static void ListStains(string[] args, Action<string> reply)
    {
        if (ItemQueries.HomeSub(null) is not Submarine home)
        {
            reply("No submarine is loaded.");
            return;
        }
        List<Stain> found = StainRegistry.All().Where(stain => StainRegistry.IsInOwnSub(stain.Hull, home)).ToList();
        // The count line has fixed words around the number, so tests can match it exactly.
        reply($"Stains aboard {home.Info.DisplayName}: count={found.Count}, cleanable={found.Count(stain => stain.IsCleanable)}.");
        if (Character.CharacterList.FirstOrDefault(character => character.IsBot && character.IsOnPlayerTeam && !character.IsDead) is Character bot)
        {
            reply($"Ethanol in storage for cleaning: {SprayerTools.StoredEthanol(bot):0.0} bottle(s) (reserve for idle cleaning: {ModSettings.Clean.EthanolReserve.Value:0}).");
        }
        foreach (Stain stain in found.OrderBy(stain => stain.Hull.DisplayName.Value))
        {
            reply($"  {stain.Kind} in {stain.Hull.DisplayName}: alpha {stain.Decal.BaseAlpha:0.00}, "
                + $"{stain.Sections.Count} section(s), at {stain.AimWorldPosition.X:0},{stain.AimWorldPosition.Y:0}");
        }
    }

    /// <summary>Adds stains the way blood from a wound does (Limb.cs): <see cref="Hull.AddDecal"/> at a wall position.</summary>
    private static void SpawnStains(string[] args, Action<string> reply)
    {
        string kind = args.Length > 0 ? args[0] : "blood";
        // The game's list of stain kinds isn't public; these are vanilla's (Content/Particles/DecalPrefabs.xml).
        if (!VanillaKinds.Contains(kind))
        {
            reply($"Unknown stain kind \"{kind}\". Use one of: {string.Join(", ", VanillaKinds)}.");
            return;
        }
        int count = 3;
        if (args.Length > 1 && !(int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out count)
            && count >= 1 && count <= MaxSpawnCount))
        {
            reply($"\"{args[1]}\" is not a count from 1 to {MaxSpawnCount}.");
            return;
        }
        if (FindAnchor(args.Length > 2 ? args[2] : null) is not (Hull hull, Vector2 anchor))
        {
            reply(args.Length > 2 ? $"No item \"{args[2]}\" in a room." : "You're not in a room; name an item to place the stains next to.");
            return;
        }

        Rectangle rect = hull.WorldRect;
        int placed = 0;
        for (int i = 0; i < count; i++)
        {
            // Spread along the wall at about chest height, alternately left and right of the anchor, inside the room.
            float x = MathHelper.Clamp(anchor.X + 80.0f * ((i + 1) / 2) * (i % 2 == 0 ? 1 : -1), rect.X + 40, rect.Right - 40);
            float y = MathHelper.Clamp(rect.Y - rect.Height + 120.0f + 30.0f * (i % 3), rect.Y - rect.Height + 20, rect.Y - 20);
            if (hull.AddDecal(kind.ToIdentifier(), new Vector2(x, y), scale: 1.0f, isNetworkEvent: false) != null) { placed++; }
        }
        reply($"Placed {placed} {kind} stain(s) in {hull.DisplayName}"
            + (placed < count ? $" ({count - placed} refused: at most {Hull.MaxDecalsPerHull} per room)." : "."));
    }

    /// <summary>The room and spot to put stains: next to the newest item of that identifier, or where the caller stands.</summary>
    private static (Hull, Vector2)? FindAnchor(string? itemIdentifier)
    {
        if (itemIdentifier != null)
        {
            Item? item = Item.ItemList.LastOrDefault(item => !item.Removed && item.Prefab.Identifier == itemIdentifier);
            Item? root = item?.RootContainer ?? item;
            return root?.CurrentHull is Hull itemHull ? (itemHull, root.WorldPosition) : null;
        }
        Character? character = Character.Controlled;
        return character?.CurrentHull is Hull hull ? (hull, character.WorldPosition) : null;
    }
}
