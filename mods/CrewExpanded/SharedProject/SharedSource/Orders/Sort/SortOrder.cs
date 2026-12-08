using Barotrauma;
using CrewExpanded.Core;

namespace CrewExpanded.Orders.Sort;

/// <summary>
/// Identifiers of the Sort Storage order (docs/SORT_STORAGE.md, decision T6). Must match Content/Orders/Orders.xml.
/// </summary>
public static class SortOrder
{
    public static readonly Identifier Identifier = "bloat_crewexpanded_sortstorage".ToIdentifier();

    /// <summary>Identifier of the order's objective (vanilla renames an objective made from an order to the order's).</summary>
    public static readonly Identifier ObjectiveIdentifier = "bloat_crewexpanded_sortstorage".ToIdentifier();

    /// <summary>Idle sorting, off by default. Lowest of the storage chores: sorting is tidying, never urgent.</summary>
    public static readonly IdleWork Idle = new(() => ModSettings.Sort.Idle, Identifier, Identifier.Empty, 0.12f);
}
