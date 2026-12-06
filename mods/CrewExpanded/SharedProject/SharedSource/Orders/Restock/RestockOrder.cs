using Barotrauma;

namespace CrewExpanded.Orders.Restock;

/// <summary>
/// Identifiers of the Restock Equipment order. Must match Content/Orders/Orders.xml.
/// </summary>
public static class RestockOrder
{
    public static readonly Identifier Identifier = "bloat_crewexpanded_restock".ToIdentifier();

    public static class Options
    {
        public static readonly Identifier All = "all".ToIdentifier();
        public static readonly Identifier Oxygen = "oxygen".ToIdentifier();
        public static readonly Identifier Batteries = "batteries".ToIdentifier();
        public static readonly Identifier Ammo = "ammo".ToIdentifier();
    }
}
