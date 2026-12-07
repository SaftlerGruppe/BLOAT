using Barotrauma;

namespace CrewExpanded.Orders.Clean;

/// <summary>
/// Identifiers of the Clean Stains order (docs/CLEAN_STAINS.md, decision S3). Must match Content/Orders/Orders.xml.
/// </summary>
public static class CleanOrder
{
    public static readonly Identifier Identifier = "bloat_crewexpanded_cleanstains".ToIdentifier();

    /// <summary>Identifier of the order's objective (vanilla renames an objective made from an order to the order's).</summary>
    public static readonly Identifier ObjectiveIdentifier = "bloat_crewexpanded_cleanstains".ToIdentifier();
}
