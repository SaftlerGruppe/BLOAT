using Barotrauma;

namespace CrewExpanded.Orders.Restock;

/// <summary>
/// Identifiers of vanilla's Load Items order, which this mod takes over (plan, decision D3).
/// Must match Content/Orders/Orders.xml.
/// </summary>
public static class RestockOrder
{
    /// <summary>Vanilla's order; the objective factory answers it before vanilla does.</summary>
    public static readonly Identifier Identifier = "loaditems".ToIdentifier();

    /// <summary>Identifier of the mod's loop objective (vanilla's own is "load items").</summary>
    public static readonly Identifier ObjectiveIdentifier = "bloat_crewexpanded_restock".ToIdentifier();

    /// <summary>Vanilla's three options plus "all", in the order of the XML (options are networked by index).</summary>
    public static class Options
    {
        public static readonly Identifier BatteryCells = "batterycells".ToIdentifier();
        public static readonly Identifier OxygenTanks = "oxygentanks".ToIdentifier();
        public static readonly Identifier TurretAmmo = "turretammo".ToIdentifier();
        public static readonly Identifier All = "all".ToIdentifier();
    }
}
