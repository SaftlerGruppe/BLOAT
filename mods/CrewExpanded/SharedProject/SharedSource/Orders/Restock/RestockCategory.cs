using System.Collections.Immutable;
using Barotrauma;
using Barotrauma.Items.Components;
using CrewExpanded.Core;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Restock;

/// <summary>
/// One kind of container the Load Items order keeps stocked: refillers, chargers and ammo loaders.
/// </summary>
/// <remarks>
/// <para>
/// The container tags, item conditions and options mirror vanilla's <c>loaditems</c> order (Content/Orders.xml) and
/// <c>AIObjectiveLoadItems</c>.
/// </para>
/// <para>
/// Ammo loaders use vanilla's <see cref="AIObjectiveLoadItem"/> (it never collided with the rest of the order).
/// Refillers and chargers use our <see cref="AIObjectiveDeliver"/> instead: vanilla's version also took tanks out
/// of stored diving suits (fighting G1), swapped full tanks out of full shelves and dropped them when the put-away
/// went wrong. Ours only carries used spares from loose or plain storage into free slots.
/// </para>
/// </remarks>
public sealed class RestockCategory : RestockKind
{
    /// <summary>Oxygen generators and tank shelves: used tanks go into free slots.</summary>
    public static readonly RestockCategory Oxygen = new(
        RestockOrder.Options.OxygenTanks, "oxygen refiller",
        containerTags: ["oxygentankrefiller"], AIObjectiveLoadItems.ItemCondition.Full,
        supplyTag: "refillableoxygensource");

    /// <summary>Battery cell chargers and charging docks: used cells go into free slots.</summary>
    public static readonly RestockCategory Batteries = new(
        RestockOrder.Options.BatteryCells, "battery charger",
        containerTags: ["batterycellrecharger"], AIObjectiveLoadItems.ItemCondition.Full,
        supplyTag: "mobilebattery");

    /// <summary>Turret and depth charge loaders: empty ammo is replaced with non-empty ammo.</summary>
    public static readonly RestockCategory Ammo = new(
        RestockOrder.Options.TurretAmmo, "ammo loader",
        containerTags: ["turretammosource", "depthchargeammosource"], AIObjectiveLoadItems.ItemCondition.Empty,
        supplyTag: null);

    public ImmutableArray<Identifier> ContainerTags { get; }

    /// <summary>Which contained items are taken out and replaced (see <see cref="AIObjectiveLoadItems.ItemCondition"/>).</summary>
    public AIObjectiveLoadItems.ItemCondition Condition { get; }

    /// <summary>Tag of the spare items that get carried to the containers, if they have one tag in common.</summary>
    public Identifier? SupplyTag { get; }

    /// <summary>Refillers and chargers use <see cref="AIObjectiveDeliver"/>; ammo loaders use vanilla's logic.</summary>
    public bool UsesDelivery => SupplyTag != null;

    private RestockCategory(Identifier option, string name, string[] containerTags,
        AIObjectiveLoadItems.ItemCondition condition, string? supplyTag)
        : base(option, name)
    {
        ContainerTags = containerTags.Select(static tag => tag.ToIdentifier()).ToImmutableArray();
        Condition = condition;
        SupplyTag = supplyTag?.ToIdentifier();
    }

    public override bool Matches(Item item) => OrderPrefab.TargetItemsMatchItem(ContainerTags, item);

    /// <summary>
    /// Vanilla's own checks: own sub only, accessible, powered, not held by someone else. Ammo loaders also need
    /// something to swap; for refillers and chargers the loop checks for a spare that fits a free slot.
    /// </summary>
    public override bool IsValidTarget(Item target, Character character)
    {
        // Vanilla's check accepts the players' own outposts; restocking stays on the sub.
        if (ItemQueries.IsInOutpost(target)) { return false; }
        // Vanilla's ammo objective isn't allowed to run while the bot stands in an outpost (it would be abandoned at
        // once); the bot picks the loaders up again once it's aboard.
        if (!UsesDelivery && ItemQueries.IsInOutpost(character)) { return false; }
        return UsesDelivery
            ? AIObjectiveLoadItems.IsValidTarget(target, character)
            : AIObjectiveLoadItems.IsValidTarget(target, character, targetCondition: Condition);
    }

    public override AIObjective CreateObjective(Item target, Character character, AIObjectiveManager objectiveManager,
        float priorityModifier, bool isOrder)
    {
        if (!UsesDelivery)
        {
            // Option decides vanilla's dialogue lines; ours are the same identifiers.
            return new AIObjectiveLoadItem(target, ContainerTags, Condition, Option, character, objectiveManager, priorityModifier);
        }

        ItemContainer container = target.GetComponent<ItemContainer>()!;
        Identifier refillerTag = ContainerTags[0];
        return new AIObjectiveDeliver(character, objectiveManager, priorityModifier,
            chooseItem: () => FindNearestSpare(character, container),
            destination: new ContainerSlot(container, null),
            // The loop reserves the refiller itself: one bot per refiller at a time.
            destinationReservedByCaller: true)
        {
            AllowFindDivingGear = isOrder,
            // Filled up meanwhile: another refiller with room, else storage.
            FindNewDestination = (item, failed) => Destinations.FindRefillerOrStorage(item, character, refillerTag, exclude: failed),
        };
    }

    /// <summary>
    /// A used tank or cell a bot may carry to a refiller or charger: not full and not being refilled, lying loose or
    /// in plain storage (never in a refiller, in diving gear or a device, or powering a container), in a usable sub,
    /// not held or reserved by anyone else.
    /// </summary>
    public bool IsUsableSpare(Item item, Character character)
    {
        if (SupplyTag is not Identifier supplyTag) { return false; }
        if (item.Removed || !item.HasTag(supplyTag)) { return false; }
        if (item.IsFullCondition || item.ConditionIncreasedRecently) { return false; }
        if (ItemQueries.IsHeldByCharacter(item)) { return false; }
        if (item.Container is Item container)
        {
            if (Matches(container) || !ItemQueries.IsPlainStorage(container)) { return false; }
            if (ItemQueries.HasSlotFor(container, supplyTag)) { return false; }
        }
        if (character.IsOnPlayerTeam && item.Illegitimate) { return false; }
        if (ItemQueries.IsInNoTakeContainer(item)) { return false; }
        if (TargetReservations.IsReservedByOther(item, character)) { return false; }
        if (!item.HasAccess(character)) { return false; }
        return ItemQueries.IsInUsableSub(item, character);
    }

    /// <summary>All usable spares for one bot. Called once per target search, not per target.</summary>
    public List<Item> FindSpares(Character character)
    {
        return Item.ItemList.Where(item => IsUsableSpare(item, character)).ToList();
    }

    /// <summary>Whether a spare fits a free slot of the refiller or charger.</summary>
    public static bool HasSpareFor(Item target, IReadOnlyList<Item> spares)
    {
        if (target.GetComponent<ItemContainer>() is not { } container) { return false; }
        return spares.Any(spare => container.Inventory.CanBePut(spare));
    }

    /// <summary>The nearest usable spare that fits a free slot of the container.</summary>
    private Item? FindNearestSpare(Character character, ItemContainer container)
    {
        Item? best = null;
        float bestDistance = float.MaxValue;
        foreach (Item item in Item.ItemList)
        {
            if (!IsUsableSpare(item, character) || !container.Inventory.CanBePut(item)) { continue; }
            Vector2 position = (item.RootContainer ?? item).WorldPosition;
            float distance = Vector2.DistanceSquared(position, character.WorldPosition);
            if (distance < bestDistance)
            {
                best = item;
                bestDistance = distance;
            }
        }
        return best;
    }
}
