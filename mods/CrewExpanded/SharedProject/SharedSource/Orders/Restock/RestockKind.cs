using System.Collections.Immutable;
using Barotrauma;

namespace CrewExpanded.Orders.Restock;

/// <summary>
/// One kind of thing the Restock order looks after: which items are targets, when a target needs work, and the
/// objective that does the work.
/// </summary>
/// <remarks>
/// Two families: <see cref="RestockCategory"/> (vanilla Load Items containers: refillers, chargers, loaders) and
/// <see cref="GearRestock"/> (stored diving gear and devices, plan gaps G1 and G2).
/// </remarks>
public abstract class RestockKind
{
    /// <summary>Every kind, in the order a target is matched against them.</summary>
    public static ImmutableArray<RestockKind> All { get; } =
    [
        RestockCategory.Oxygen,
        GearRestock.StoredDivingGear,
        RestockCategory.Batteries,
        GearRestock.Devices,
        RestockCategory.Ammo,
    ];

    protected RestockKind(Identifier option, string name)
    {
        Option = option;
        Name = name;
    }

    /// <summary>The order option this kind belongs to.</summary>
    public Identifier Option { get; }

    /// <summary>Short name for the test commands.</summary>
    public string Name { get; }

    /// <summary>Switched on by its setting (always, for kinds without one).</summary>
    public virtual bool IsEnabled => true;

    /// <summary>Whether the item is the kind of thing this kind looks after (cheap, no state checks).</summary>
    public abstract bool Matches(Item item);

    /// <summary>Whether the bot should work on the target now.</summary>
    public abstract bool IsValidTarget(Item target, Character character);

    /// <param name="isOrder">
    /// Under an explicit order bots may fetch diving gear to cross flooded rooms, like vanilla's Load Items order.
    /// </param>
    public abstract AIObjective CreateObjective(Item target, Character character, AIObjectiveManager objectiveManager,
        float priorityModifier, bool isOrder);

    /// <summary>
    /// The kinds an order option covers: oxygen and batteries each have a container and a gear kind, "all" (or no
    /// option) covers every kind, an unknown option none.
    /// </summary>
    public static ImmutableArray<RestockKind> ForOption(Identifier option)
    {
        if (option == Identifier.Empty || option == RestockOrder.Options.All) { return All; }
        return All.Where(kind => kind.Option == option).ToImmutableArray();
    }

    public override string ToString() => Name;
}
