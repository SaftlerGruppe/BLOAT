using Barotrauma;
using Barotrauma.Items.Components;
using CrewExpanded.Core;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Mine;

public enum ResourceKind
{
    /// <summary>Needs cutting equipment (a plasma cutter) to come off the wall.</summary>
    Mineral,
    /// <summary>Picked by hand.</summary>
    Plant,
}

/// <summary>An attached level resource and how far it is from the search center, in meters.</summary>
public readonly record struct Resource(Item Item, ResourceKind Kind, float DistanceMeters);

/// <summary>
/// Finds the minerals and plants still attached to the level walls near a submarine (docs/MINE_NEARBY.md, 2.2).
/// </summary>
/// <remarks>
/// The game's <c>LevelResource</c> component is internal, so resources are recognised from public data: the item's
/// prefab has a <c>&lt;LevelResource&gt;</c> element, and its <see cref="Holdable"/> is attached to a wall.
/// </remarks>
public static class MiningTargets
{
    private static readonly Identifier CuttingEquipment = "cuttingequipment".ToIdentifier();
    private static readonly Identifier PlantTag = "plant".ToIdentifier();

    /// <summary>Per prefab: what kind of resource it is, or null if it isn't one bots can collect.</summary>
    private static readonly Dictionary<ItemPrefab, ResourceKind?> kinds = new();

    /// <summary>
    /// The kind of resource a prefab is, or null for items that aren't level resources and for resources no tool can
    /// free (e.g. piezocrystal: <c>deattachduration="Infinity"</c>, requires a nonexistent item). Checked against every
    /// item in the 1.15.34.1 content: 5 plants, 33 minerals (ores, alien ores, paralyxis).
    /// </summary>
    public static ResourceKind? GetKind(ItemPrefab prefab)
    {
        if (kinds.TryGetValue(prefab, out ResourceKind? cached)) { return cached; }
        ResourceKind? kind = ReadKind(prefab);
        kinds[prefab] = kind;
        return kind;
    }

    private static ResourceKind? ReadKind(ItemPrefab prefab)
    {
        ContentXElement? element = prefab.ConfigElement?.GetChildElement("levelresource");
        if (element == null) { return null; }
        if (!float.IsFinite(element.GetAttributeFloat("deattachduration", 1.0f))) { return null; }

        var requiredItems = element.GetChildElements("requireditem").ToList();
        // Plants need no tool. The tag check keeps out other items with a bare <LevelResource> (e.g. the traitor
        // item dementonite_mindsunraveled), which never grow in levels.
        if (requiredItems.Count == 0) { return prefab.Tags.Contains(PlantTag) ? ResourceKind.Plant : null; }
        // Every required item must be cutting equipment; anything else (like "nonexistentitem") can't be freed.
        bool onlyCutting = requiredItems.All(required =>
            required.GetAttributeString("items", "")
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(static identifier => identifier.ToIdentifier())
                .Contains(CuttingEquipment));
        return onlyCutting ? ResourceKind.Mineral : null;
    }

    /// <summary>The option's kinds: minerals, plants or both.</summary>
    public static bool OptionIncludes(Identifier option, ResourceKind kind)
    {
        if (option == MineOrder.Options.Minerals) { return kind == ResourceKind.Mineral; }
        if (option == MineOrder.Options.Plants) { return kind == ResourceKind.Plant; }
        return true;
    }

    /// <summary>Still attached to a level wall, outside every submarine, and a kind bots can collect.</summary>
    public static bool IsAttachedResource(Item item, out ResourceKind kind)
    {
        kind = default;
        if (item.Removed || item.Submarine != null) { return false; }
        if (item.GetComponent<Holdable>() is not { Attached: true }) { return false; }
        if (GetKind(item.Prefab) is not ResourceKind found) { return false; }
        kind = found;
        return true;
    }

    /// <summary>The player sub the search is centred on: the character's team's main sub, else the main sub.</summary>
    public static Submarine? HomeSub(Character? character)
    {
        if (character != null && Submarine.MainSubs.FirstOrDefault(sub => sub?.TeamID == character.TeamID) is Submarine own)
        {
            return own;
        }
        return Submarine.MainSub;
    }

    public static float ToMeters(float displayUnits) => displayUnits * Physics.DisplayToRealWorldRatio;

    /// <summary>
    /// Attached resources of the option's kinds within <paramref name="rangeMeters"/> of <paramref name="center"/>,
    /// nearest first. With a character, resources another bot has reserved are left out.
    /// </summary>
    public static List<Resource> Find(Vector2 center, float rangeMeters, Identifier option, Character? character = null)
    {
        float rangeDisplay = rangeMeters / Physics.DisplayToRealWorldRatio;
        var found = new List<Resource>();
        foreach (Item item in Item.ItemList)
        {
            if (!IsAttachedResource(item, out ResourceKind kind) || !OptionIncludes(option, kind)) { continue; }
            float distance = Vector2.Distance(item.WorldPosition, center);
            if (distance > rangeDisplay) { continue; }
            if (character != null && TargetReservations.IsReservedByOther(item, character)) { continue; }
            found.Add(new Resource(item, kind, ToMeters(distance)));
        }
        found.Sort(static (a, b) => a.DistanceMeters.CompareTo(b.DistanceMeters));
        return found;
    }

    /// <summary>Every attached resource in the level, for comparison in the test command.</summary>
    public static int CountAll() => Item.ItemList.Count(item => IsAttachedResource(item, out _));

    /// <summary>Drops cached prefab lookups; call when the plugin unloads.</summary>
    public static void ClearCache() => kinds.Clear();
}
