using Barotrauma;
using Barotrauma.Items.Components;
using CrewExpanded.Core;

namespace CrewExpanded.Orders.Restock;

/// <summary>
/// Stored gear that runs on a swappable tank or cell: diving suits and masks (plan G1) and devices such as
/// flashlights, sonars and scooters (plan G2). When the tank or cell is missing or below the
/// <see cref="ModSettings.Restock.Threshold"/> (plan G3), a bot puts in a fuller one and stores the old one.
/// </summary>
/// <remarks>
/// <para>
/// The work is done by <see cref="AIObjectiveSwapSupply"/>: two of the mod's own deliveries
/// (<see cref="AIObjectiveDeliver"/>), the fuller tank or cell into the gear, then the old one to a refiller,
/// charger or storage with room.
/// </para>
/// <para>
/// Gear whose tank is being refilled right now is skipped: a powered diving suit locker linked to an oxygen
/// generator refills the tanks inside the suits it holds by itself.
/// </para>
/// </remarks>
public sealed class GearRestock : RestockKind
{
    /// <summary>G1: diving suits and masks.</summary>
    public static readonly GearRestock StoredDivingGear = new(
        RestockOrder.Options.OxygenTanks, "diving gear", supplyTag: Tags.OxygenSource, requiredTag: Tags.DivingGear,
        refillerTag: "oxygentankrefiller".ToIdentifier(), isEnabled: static () => ModSettings.Restock.StoredDivingGear.Value);

    /// <summary>G2: anything that can be picked up and has a battery cell slot.</summary>
    public static readonly GearRestock Devices = new(
        RestockOrder.Options.BatteryCells, "device", supplyTag: Tags.MobileBattery, requiredTag: null,
        refillerTag: "batterycellrecharger".ToIdentifier(), isEnabled: static () => ModSettings.Restock.Devices.Value);

    /// <summary>
    /// Never targets: chargers, refillers and other containers (their contents aren't "the tank" of the item),
    /// items bots shouldn't touch, and explosives.
    /// </summary>
    private static readonly Identifier[] ExcludedTags =
        new[]
        {
            "batterycellrecharger", "oxygentankrefiller", "container", "crate", "cargocontainer", "mobilecontainer",
            "poweredcontainer", "donttakeitems", "donttakeitemsunlessemergency", "traitormissionitem", "explosive",
        }.Select(static tag => tag.ToIdentifier()).ToArray();

    private readonly Identifier? requiredTag;
    private readonly Func<bool> isEnabled;

    /// <summary>Tag of the tanks or cells this gear runs on.</summary>
    public Identifier SupplyTag { get; }

    /// <summary>Tag of the containers that refill or recharge the supply; spare supply may be taken from them.</summary>
    public Identifier RefillerTag { get; }

    private GearRestock(Identifier option, string name, Identifier supplyTag, Identifier? requiredTag,
        Identifier refillerTag, Func<bool> isEnabled)
        : base(option, name)
    {
        SupplyTag = supplyTag;
        this.requiredTag = requiredTag;
        RefillerTag = refillerTag;
        this.isEnabled = isEnabled;
    }

    public override bool IsEnabled => isEnabled();

    /// <summary>Condition percentage below which the tank or cell needs replacing (plan G3).</summary>
    public static float ThresholdPercentage => ModSettings.Restock.Threshold.Value * 100.0f;

    /// <summary>
    /// The least a replacement must hold: halfway between the threshold and full. Requiring more than the
    /// threshold keeps bots from swapping a tank just below it for one just above it (plan rule 6).
    /// </summary>
    public static float ReplacementPercentage => (ThresholdPercentage + 100.0f) / 2.0f;

    public override bool Matches(Item item)
    {
        if (item.Removed || item.GetComponent<Pickable>() == null) { return false; }
        if (requiredTag is Identifier tag && !item.HasTag(tag)) { return false; }
        if (ExcludedTags.Any(excluded => item.HasTag(excluded))) { return false; }
        return GetSupplySlot(item) != null;
    }

    /// <summary>
    /// The container (and sub-slot, if it has several kinds of slots) that holds the tank or cell. Only slots
    /// that explicitly ask for the supply tag count, and only ones players could also fill by hand.
    /// </summary>
    public ContainerSlot? GetSupplySlot(Item item)
    {
        foreach (ItemContainer container in item.GetComponents<ItemContainer>())
        {
            if (container.Inventory == null || !container.DrawInventory || !container.AllowDragAndDrop) { continue; }

            if (!ItemQueries.ContainerAsksFor(container, SupplyTag)) { continue; }
            if (!container.HasSubContainers) { return new ContainerSlot(container, null); }
            if (container.FindSuitableSubContainerIndex(SupplyTag) is int slot) { return new ContainerSlot(container, slot); }
        }
        return null;
    }

    public override bool IsValidTarget(Item target, Character character)
    {
        if (!IsEnabled || target.Removed) { return false; }
        // Worn or carried gear belongs to that character (plan rule 3).
        if (ItemQueries.IsHeldByCharacter(target)) { return false; }
        // Placed or mounted, e.g. a lamp attached to a wall: in use, not stored.
        if (target.GetComponent<Holdable>() is { Attached: true }) { return false; }
        if (character.IsOnPlayerTeam && target.Illegitimate) { return false; }
        if (ItemQueries.IsInNoTakeContainer(target)) { return false; }
        if (!ItemQueries.IsInUsableSub(target, character)) { return false; }
        if (!target.HasAccess(character)) { return false; }
        return NeedsRestock(target);
    }

    /// <summary>The slot is empty, or its tank or cell is below the threshold and not being refilled right now.</summary>
    public bool NeedsRestock(Item target)
    {
        if (GetSupplySlot(target) is not ContainerSlot slot) { return false; }
        Item? current = slot.GetContents().FirstOrDefault();
        if (current == null) { return true; }
        // Something else sits in the slot (e.g. a welding fuel tank in a suit): leave it to the players.
        if (!current.HasTag(SupplyTag)) { return false; }
        if (current.ConditionIncreasedRecently) { return false; }
        return current.ConditionPercentage < ThresholdPercentage;
    }

    /// <summary>
    /// Spare tanks or cells a bot may take for this kind: full enough, loose or in storage or a refiller/charger
    /// (never out of other gear or devices, which would only move the problem), in a usable sub, not held by anyone.
    /// </summary>
    public bool IsUsableSupply(Item item, Character character)
    {
        if (item.Removed || !item.HasTag(SupplyTag)) { return false; }
        if (item.ConditionPercentage < ReplacementPercentage) { return false; }
        if (ItemQueries.IsHeldByCharacter(item)) { return false; }
        if (item.Container is Item container && !container.HasTag(RefillerTag))
        {
            if (!ItemQueries.IsPlainStorage(container)) { return false; }
            // Storage that runs on the supply itself, e.g. the cell of an artifact case or a cargo scooter.
            if (ItemQueries.HasSlotFor(container, SupplyTag)) { return false; }
        }
        if (character.IsOnPlayerTeam && item.Illegitimate) { return false; }
        if (ItemQueries.IsInNoTakeContainer(item)) { return false; }
        if (!item.HasAccess(character)) { return false; }
        return ItemQueries.IsInUsableSub(item, character);
    }

    /// <summary>
    /// All supply this bot may use for this kind: spare supply, plus what it already carries loose (so the target
    /// stays valid after the bot has picked up the last spare). Called once per target search, not per target.
    /// </summary>
    public List<Item> FindSupply(Character character)
    {
        return Item.ItemList.Where(item => GetFetchPriority(item, character) > 0.0f).ToList();
    }

    /// <summary>Whether any of the spare supply fits the target's slot.</summary>
    public bool HasSupplyFor(Item target, IReadOnlyList<Item> supply)
    {
        if (GetSupplySlot(target) is not ContainerSlot slot) { return false; }
        return supply.Any(item => item.Container != target && slot.Accepts(item));
    }

    public override AIObjective CreateObjective(Item target, Character character, AIObjectiveManager objectiveManager,
        float priorityModifier, bool isOrder)
    {
        return new AIObjectiveSwapSupply(character, objectiveManager, priorityModifier, this, target, isOrder);
    }

    /// <summary>
    /// The supply to put into <paramref name="target"/>: what the bot already carries loose first, else the nearest
    /// usable spare that fits the slot and isn't reserved by another bot.
    /// </summary>
    public Item? FindBestSupply(Item target, Character character)
    {
        if (GetSupplySlot(target) is not ContainerSlot slot) { return null; }
        Item? best = null;
        float bestDistance = float.MaxValue;
        foreach (Item item in Item.ItemList)
        {
            if (item.Container == target || GetFetchPriority(item, character) <= 0.0f || !slot.Accepts(item)) { continue; }
            if (TargetReservations.IsReservedByOther(item, character)) { continue; }
            if (item.ParentInventory == character.Inventory) { return item; }
            float distance = Microsoft.Xna.Framework.Vector2.DistanceSquared((item.RootContainer ?? item).WorldPosition, character.WorldPosition);
            if (distance < bestDistance)
            {
                best = item;
                bestDistance = distance;
            }
        }
        return best;
    }

    /// <summary>
    /// Whether the item may be put into gear of this kind. Zero rules an item out: without these checks, a bot would
    /// take the tank out of its own mask or out of another stored suit.
    /// </summary>
    public float GetFetchPriority(Item item, Character character)
    {
        bool carriedLoose = item.ParentInventory == character.Inventory;
        if (carriedLoose)
        {
            if (!item.HasTag(SupplyTag) || item.ConditionPercentage < ReplacementPercentage) { return 0.0f; }
        }
        else if (!IsUsableSupply(item, character))
        {
            return 0.0f;
        }
        // Prefer fuller tanks and cells.
        return Math.Max(item.ConditionPercentage / 100.0f, 0.01f);
    }
}
