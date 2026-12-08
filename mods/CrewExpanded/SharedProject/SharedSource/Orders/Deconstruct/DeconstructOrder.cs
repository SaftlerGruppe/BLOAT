using Barotrauma;
using CrewExpanded.Core;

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

    /// <summary>
    /// Idle deconstructing of the items the players marked, off by default. Vanilla has no idle deconstructing (X4): the
    /// entry is the mod's, and the factory always answers it with the mod's objective, also while the order is switched off.
    /// </summary>
    public static readonly IdleWork Idle = new(() => ModSettings.Deconstruct.Idle, Identifier, Identifier.Empty, 0.18f);
}
