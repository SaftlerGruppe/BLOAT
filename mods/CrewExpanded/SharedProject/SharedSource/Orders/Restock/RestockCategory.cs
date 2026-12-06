using System.Collections.Immutable;
using Barotrauma;

namespace CrewExpanded.Orders.Restock;

/// <summary>
/// One kind of container the Restock order keeps stocked, mapped onto vanilla's Load Items behaviour.
/// </summary>
/// <remarks>
/// The container tags, item conditions and vanilla option identifiers mirror vanilla's <c>loaditems</c> order
/// (Content/Orders.xml) and <c>AIObjectiveLoadItems</c>, so the per-container work can be done by vanilla's
/// <see cref="AIObjectiveLoadItem"/>.
/// </remarks>
public sealed class RestockCategory
{
    /// <summary>Oxygen generators, tank shelves and diving suit lockers: depleted tanks go in, full ones come out.</summary>
    public static readonly RestockCategory Oxygen = new(
        RestockOrder.Options.Oxygen, vanillaOption: "oxygentanks",
        containerTags: ["oxygentankrefiller"], AIObjectiveLoadItems.ItemCondition.Full,
        supplyTag: "refillableoxygensource");

    /// <summary>Battery cell chargers and charging docks: depleted cells go in, full ones come out.</summary>
    public static readonly RestockCategory Batteries = new(
        RestockOrder.Options.Batteries, vanillaOption: "batterycells",
        containerTags: ["batterycellrecharger"], AIObjectiveLoadItems.ItemCondition.Full,
        supplyTag: "mobilebattery");

    /// <summary>Turret and depth charge loaders: empty ammo is replaced with non-empty ammo.</summary>
    public static readonly RestockCategory Ammo = new(
        RestockOrder.Options.Ammo, vanillaOption: "turretammo",
        containerTags: ["turretammosource", "depthchargeammosource"], AIObjectiveLoadItems.ItemCondition.Empty,
        supplyTag: null);

    public static readonly ImmutableArray<RestockCategory> All = [Oxygen, Batteries, Ammo];

    /// <summary>Our order option this category belongs to.</summary>
    public Identifier Option { get; }

    /// <summary>The matching vanilla <c>loaditems</c> option; vanilla uses it to pick bot dialogue lines.</summary>
    public Identifier VanillaOption { get; }

    public ImmutableArray<Identifier> ContainerTags { get; }

    /// <summary>Which contained items are taken out and replaced (see <see cref="AIObjectiveLoadItems.ItemCondition"/>).</summary>
    public AIObjectiveLoadItems.ItemCondition Condition { get; }

    /// <summary>Tag of the spare items that get carried to the containers, if they have one tag in common.</summary>
    public Identifier? SupplyTag { get; }

    private RestockCategory(Identifier option, string vanillaOption, string[] containerTags,
        AIObjectiveLoadItems.ItemCondition condition, string? supplyTag)
    {
        Option = option;
        VanillaOption = vanillaOption.ToIdentifier();
        ContainerTags = containerTags.Select(static tag => tag.ToIdentifier()).ToImmutableArray();
        Condition = condition;
        SupplyTag = supplyTag?.ToIdentifier();
    }

    public bool MatchesContainer(Item item) => OrderPrefab.TargetItemsMatchItem(ContainerTags, item);

    /// <summary>
    /// The categories an order option covers: one for oxygen, batteries and ammo, all of them for "all",
    /// none for an unknown option.
    /// </summary>
    public static ImmutableArray<RestockCategory> ForOption(Identifier option)
    {
        if (option == RestockOrder.Options.All) { return All; }
        return All.Where(category => category.Option == option).ToImmutableArray();
    }
}
