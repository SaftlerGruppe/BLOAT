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

    /// <summary>The hidden order used only as every job's idle (autonomous) looting entry.</summary>
    public static readonly Identifier IdleIdentifier = "bloat_crewexpanded_lootbodies".ToIdentifier();
}
