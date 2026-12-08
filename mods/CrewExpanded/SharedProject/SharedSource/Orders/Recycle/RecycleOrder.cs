using Barotrauma;
using CrewExpanded.Core;

namespace CrewExpanded.Orders.Recycle;

/// <summary>
/// The Recycle order (docs/RECYCLE.md, R5): bots refill empty ammo, fuel tanks and the like with the fabricator's
/// recycle recipes. Defined in Content/Orders/Orders.xml.
/// </summary>
public static class RecycleOrder
{
    public static readonly Identifier Identifier = "bloat_crewexpanded_recycle".ToIdentifier();

    /// <summary>Option names, in the order of Orders.xml (orders are networked by option index).</summary>
    public static readonly Identifier AmmoOption = "ammo".ToIdentifier();
    public static readonly Identifier ToolFuelOption = "toolfuel".ToIdentifier();
    public static readonly Identifier AllOption = "all".ToIdentifier();

    /// <summary>Idle recycling, off by default; everything the order's "All" option covers.</summary>
    public static readonly IdleWork Idle = new(() => ModSettings.Recycle.Idle, Identifier, AllOption, 0.15f);

    /// <summary>What the order's option covers (RQ3, answered 2026-12-08).</summary>
    public static RecycleKind KindOf(Identifier option)
    {
        if (option == AmmoOption) { return RecycleKind.Ammo; }
        if (option == ToolFuelOption) { return RecycleKind.ToolFuel; }
        return RecycleKind.All;
    }
}

/// <summary>
/// The groups of refill recipes the order's options pick from (RQ3): <see cref="Ammo"/> is everything that's
/// ammunition (turret ammo boxes, railgun shells, defense bot ammo, handheld magazines), <see cref="ToolFuel"/> the
/// fuel tanks of tools (welding fuel, incendium), <see cref="All"/> also the rest (oxygenite tanks, fuel rods).
/// </summary>
public enum RecycleKind { Ammo, ToolFuel, All }
