using Barotrauma;

namespace CrewExpanded.Orders.Mine;

/// <summary>
/// Identifiers of the Mine Nearby order (docs/MINE_NEARBY.md). Must match Content/Orders/Orders.xml.
/// </summary>
public static class MineOrder
{
    public static readonly Identifier Identifier = "bloat_crewexpanded_minenearby".ToIdentifier();

    /// <summary>Identifier of the order's objective.</summary>
    public static readonly Identifier ObjectiveIdentifier = "bloat_crewexpanded_minenearby".ToIdentifier();

    /// <summary>In the order of the XML (options are networked by index).</summary>
    public static class Options
    {
        public static readonly Identifier Minerals = "minerals".ToIdentifier();
        public static readonly Identifier Plants = "plants".ToIdentifier();
        public static readonly Identifier All = "all".ToIdentifier();
    }
}
