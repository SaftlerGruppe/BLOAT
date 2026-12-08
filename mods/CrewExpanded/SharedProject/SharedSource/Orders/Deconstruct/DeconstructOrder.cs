using Barotrauma;

namespace CrewExpanded.Orders.Deconstruct;

/// <summary>
/// Identifiers of vanilla's Deconstruct order, which this mod takes over (docs/DECONSTRUCT.md, decision X3).
/// No XML override is needed: the order itself stays vanilla's, only the objective it creates is ours.
/// </summary>
public static class DeconstructOrder
{
    /// <summary>Vanilla's order; the objective factory answers it before vanilla does.</summary>
    public static readonly Identifier Identifier = "deconstructitems".ToIdentifier();

    /// <summary>Identifier of the mod's objective (vanilla's own is "deconstruct items").</summary>
    public static readonly Identifier ObjectiveIdentifier = "bloat_crewexpanded_deconstruct".ToIdentifier();
}
