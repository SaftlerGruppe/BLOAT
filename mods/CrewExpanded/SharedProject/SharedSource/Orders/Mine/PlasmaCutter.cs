using Barotrauma;
using Barotrauma.Items.Components;
using CrewExpanded.Core;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Mine;

/// <summary>
/// The plasma cutter Mine Nearby uses on minerals (docs/MINE_NEARBY.md, rule 5): finding one, and the oxygen tank it runs on.
/// </summary>
/// <remarks>
/// The vanilla cutter accepts <c>oxygensource</c> and <c>weldingtoolfuel</c> items, but welding fuel (and incendium)
/// in it explodes a second after firing (tools.xml). Bots only ever load plain oxygen tanks, and swap out anything else.
/// The tank is chosen here rather than through vanilla's item search, which also looks inside the bot's own equipment
/// and could take the tank out of its diving suit (AIObjectiveGetItem.CheckInventory, recursive).
/// </remarks>
public static class PlasmaCutter
{
    /// <summary>What minerals require equipped (minerals.xml); the vanilla plasma cutter has it.</summary>
    public static readonly Identifier Tag = "cuttingequipment".ToIdentifier();
    public static readonly Identifier OxygenSourceTag = "oxygensource".ToIdentifier();
    private static readonly Identifier WeldingFuel = "weldingtoolfuel".ToIdentifier();
    /// <summary>The only tank bots load; oxygenite is too valuable to burn.</summary>
    private static readonly Identifier OxygenTank = "oxygentank".ToIdentifier();

    /// <summary>A loaded tank below this is swapped for a fuller one before a trip.</summary>
    public static float MinTankPercentage => ModSettings.Mine.MinCutterTank.Value * 100.0f;
    /// <summary>A spare tank must have at least this much to be worth fetching.</summary>
    public static float MinSparePercentage => ModSettings.Mine.MinSpareTank.Value * 100.0f;

    public static bool IsCutter(Item item) => item.HasTag(Tag) && item.GetComponent<RepairTool>() != null && item.OwnInventory != null;

    /// <summary>
    /// A cutter the bot carries: in a pocket, in its hands, or in something it carries such as a toolbelt. Recursive like
    /// vanilla's item search, which counts those as already had (AIObjectiveGetItem.CheckInventory).
    /// </summary>
    public static Item? FindCarried(Character character)
    {
        return character.Inventory.FindItem(item => IsCutter(item) && item.Container?.GetComponent<RepairTool>() == null, recursive: true);
    }

    /// <summary>The tank the cutter can safely fire on: an oxygen source that isn't fuel, with something left in it.</summary>
    public static Item? LoadedTank(Item cutter)
    {
        return cutter.OwnInventory?.AllItems.FirstOrDefault(item => IsSafeTank(item) && item.Condition > 0.0f);
    }

    public static bool IsSafeTank(Item item) => item.HasTag(OxygenSourceTag) && !item.HasTag(WeldingFuel);

    /// <summary>The cutter can fire right now.</summary>
    public static bool IsReady(Item? cutter) => cutter != null && LoadedTank(cutter) != null;

    /// <summary>Ready, with enough left for a trip.</summary>
    public static bool IsReadyForTrip(Item? cutter)
        => cutter != null && LoadedTank(cutter) is Item tank && tank.ConditionPercentage >= MinTankPercentage;

    public static float TankPercentage(Item cutter) => LoadedTank(cutter)?.ConditionPercentage ?? 0.0f;

    /// <summary>
    /// The nearest oxygen tank worth loading: in the bot's pockets, or lying in a sub the bot may take from, and not part
    /// of anything (a suit, a mask, a tool) or reserved by another bot.
    /// </summary>
    public static Item? FindSpareTank(Character character, float minPercentage = 0.0f)
    {
        return Item.ItemList
            .Where(item => !item.Removed
                && item.Prefab.Identifier == OxygenTank
                && item.ConditionPercentage >= Math.Max(minPercentage, MinSparePercentage)
                && !TargetReservations.IsReservedByOther(item, character)
                && (IsInPocket(item, character) || IsFreeToTake(item, character)))
            .MinBy(item => Vector2.DistanceSquared(item.WorldPosition, character.WorldPosition));
    }

    private static bool IsInPocket(Item item, Character character) => item.ParentInventory == character.Inventory;

    private static bool IsFreeToTake(Item item, Character character)
    {
        if (ItemQueries.IsHeldByCharacter(item) || ItemQueries.IsInNoTakeContainer(item)) { return false; }
        if (!ItemQueries.IsInUsableSub(item, character)) { return false; }
        // Directly in a cabinet, shelf or on the floor; never out of a suit, a mask or a tool.
        return item.Container is not Item container || ItemQueries.IsPlainStorage(container) || IsTankStorage(container);
    }

    /// <summary>
    /// Oxygen tank shelves and diving lockers hold spare tanks (also the refilling ones: Restock keeps them full). Suits,
    /// masks and tools hold tanks in use.
    /// </summary>
    private static bool IsTankStorage(Item container)
    {
        return container.GetComponent<Wearable>() == null
            && container.GetComponent<Holdable>() == null
            && container.GetComponent<ItemContainer>() is ItemContainer itemContainer
            && ItemQueries.ContainerAsksFor(itemContainer, OxygenSourceTag);
    }
}
