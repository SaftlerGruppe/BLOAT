using Barotrauma;

namespace CrewExpanded.Orders.Loot;

/// <summary>
/// Identifiers of Loot Bodies (docs/LOOT_BODIES.md). Looting has no order of its own in the menu: it extends vanilla's
/// Cleanup Items (L1) and runs idle through a hidden order (L9), which must match Content/Orders/Orders.xml.
/// </summary>
public static class LootOrder
{
    /// <summary>Vanilla's Cleanup Items, answered by the mod's factory with <see cref="AIObjectiveCleanupAndLoot"/>.</summary>
    public static readonly Identifier CleanupIdentifier = "cleanupitems".ToIdentifier();

    // Since 1.9.0 Cleanup Items groups the tidying orders as options (Content/Orders/Orders.xml), so the order menu
    // has one entry instead of three. An order without an option (vanilla's item context menu, saves from before
    // 1.9.0, autonomous entries) is the loose-items cleanup, as before.

    /// <summary>Loose items: vanilla's cleanup, plus looting while Loot Bodies is on.</summary>
    public static readonly Identifier ItemsOption = "items".ToIdentifier();

    /// <summary>Stains: the Clean Stains order.</summary>
    public static readonly Identifier StainsOption = "stains".ToIdentifier();

    /// <summary>Storage: the Sort Storage order.</summary>
    public static readonly Identifier StorageOption = "storage".ToIdentifier();

    /// <summary>All three, one after another (<see cref="AIObjectiveCleanupAll"/>).</summary>
    public static readonly Identifier AllOption = "all".ToIdentifier();

    /// <summary>The hidden order used only as every job's idle (autonomous) looting entry.</summary>
    public static readonly Identifier IdleIdentifier = "bloat_crewexpanded_lootbodies".ToIdentifier();
}
