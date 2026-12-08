using Barotrauma;
using Barotrauma.Items.Components;
using CrewExpanded.Core;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Clean;

/// <summary>
/// The sprayer and the ethanol it cleans with (docs/CLEAN_STAINS.md 2.3, rules 1 and 7): finding them, and what counts
/// as ready to spray.
/// </summary>
/// <remarks>
/// The vanilla sprayer has no unique tag, so any item whose definition has a <c>Sprayer</c> component and a container
/// counts. The component class isn't public, so its range and cleaning strength are read from the item's definition
/// (the same attributes the component is built from), and its barrel from <see cref="RangedWeapon"/>, its public base.
/// It holds one <c>ethanol</c> (cleans) or <c>paint</c> (paints) item. Bots only ever spray ethanol: anything else in it is
/// taken out first. Bottles are chosen here, not by vanilla's item search, so the reserve (rule 7) can be respected.
/// </remarks>
public static class SprayerTools
{
    public static readonly Identifier Ethanol = "ethanol".ToIdentifier();

    /// <summary>The Sprayer component's values from the item's definition (vanilla defaults where unset, Sprayer.cs).</summary>
    public readonly record struct Stats(float Range, float CleanStrength);

    private static readonly Dictionary<ItemPrefab, Stats?> statsCache = new();

    public static Stats? GetStats(Item item)
    {
        if (!statsCache.TryGetValue(item.Prefab, out Stats? stats))
        {
            ContentXElement? element = item.Prefab.ConfigElement?.GetChildElement("sprayer");
            stats = element == null ? null : new Stats(element.GetAttributeFloat("range", 0.0f), element.GetAttributeFloat("cleanstrength", 10.0f));
            statsCache[item.Prefab] = stats;
        }
        return stats;
    }

    /// <summary>Forgets the cached item definitions; on unload (content may change before the next load).</summary>
    public static void ClearCache() => statsCache.Clear();

    public static bool IsSprayer(Item item) => item.OwnInventory != null && GetStats(item) != null;

    public static bool IsEthanol(Item item) => item.Prefab.Identifier == Ethanol;

    /// <summary>A sprayer the bot carries: in a pocket, in its hands, or in something it carries such as a toolbelt.</summary>
    public static Item? FindCarried(Character character) => character.Inventory.FindItem(IsSprayer, recursive: true);

    /// <summary>The sprayer holds ethanol with something left, and nothing else (rule 1: never paint).</summary>
    public static bool IsReady(Item? sprayer)
    {
        if (sprayer?.OwnInventory is not ItemInventory inventory) { return false; }
        bool any = false;
        foreach (Item contained in inventory.AllItems)
        {
            if (!IsEthanol(contained) || contained.Condition <= 0.0f) { return false; }
            any = true;
        }
        return any;
    }

    /// <summary>What has to come out before ethanol goes in: paint, or an empty bottle.</summary>
    public static IEnumerable<Item> Unwanted(Item sprayer)
    {
        return sprayer.OwnInventory?.AllItems.Where(item => !IsEthanol(item) || item.Condition <= 0.0f).ToList() ?? new List<Item>();
    }

    /// <summary>
    /// The nearest sprayer the bot may take: lying in its own sub, not carried by anyone, not in a container bots must
    /// leave alone, not reserved by another bot. One that already holds ethanol is preferred.
    /// </summary>
    public static Item? FindSpareSprayer(Character character)
    {
        return Item.ItemList
            .Where(item => !item.Removed && IsSprayer(item) && IsFreeToTake(item, character)
                && !TargetReservations.IsReservedByOther(item, character))
            .OrderByDescending(IsReady)
            .ThenBy(item => Vector2.DistanceSquared(item.WorldPosition, character.WorldPosition))
            .FirstOrDefault();
    }

    /// <summary>
    /// The ethanol bottle to load: in the bot's pockets, or lying in storage in its own sub, not claimed by another bot.
    /// The emptiest one that still has something left. With <paramref name="keepReserve"/> (idle cleaning, rule 7) only if
    /// the sub keeps at least the reserve after taking it.
    /// </summary>
    public static Item? FindEthanol(Character character, bool keepReserve)
    {
        List<Item> available = AvailableEthanol(character);
        Item? bottle = available.Where(item => item.Condition > 0.0f && !TargetReservations.IsReservedByOther(item, character))
            .OrderBy(item => item.ConditionPercentage)
            .ThenBy(item => Vector2.DistanceSquared(item.WorldPosition, character.WorldPosition))
            .FirstOrDefault();
        if (bottle == null || !keepReserve) { return bottle; }
        float total = Bottles(available);
        return total - bottle.Condition / bottle.MaxCondition >= ModSettings.Clean.EthanolReserve.Value ? bottle : null;
    }

    /// <summary>
    /// Ethanol the sub holds for anyone to use, in bottles (part-used ones count as their condition): in storage or loose
    /// in the bot's own sub, or in this bot's pockets. Not in machines, tools or other characters' hands (rule 7).
    /// </summary>
    public static float StoredEthanol(Character character) => Bottles(AvailableEthanol(character));

    private static float Bottles(IEnumerable<Item> items) => items.Sum(item => item.MaxCondition > 0.0f ? item.Condition / item.MaxCondition : 0.0f);

    private static List<Item> AvailableEthanol(Character character)
    {
        return Item.ItemList
            .Where(item => !item.Removed && IsEthanol(item) && (item.ParentInventory == character.Inventory || IsFreeToTake(item, character)))
            .ToList();
    }

    /// <summary>Lying in the bot's own sub, loose or directly in plain storage, and nobody has it.</summary>
    private static bool IsFreeToTake(Item item, Character character)
    {
        if (ItemQueries.IsHeldByCharacter(item) || ItemQueries.IsInNoTakeContainer(item)) { return false; }
        if (!ItemQueries.IsInUsableSub(item, character)) { return false; }
        return item.Container is not Item container || ItemQueries.IsPlainStorage(container);
    }
}
