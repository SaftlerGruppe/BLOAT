using Barotrauma;
using Barotrauma.Items.Components;

namespace CrewExpanded.Orders.Loot;

/// <summary>
/// Loose items that name no preferred container. Vanilla never cleans those up: <c>Item.CheckCleanable</c> leaves them
/// out of <c>Item.CleanableItems</c>. In vanilla only a few are like that (a data pad), in other mods many.
/// </summary>
public static class LooseItems
{
    private const double RefreshSeconds = 2.0;
    /// <summary>
    /// Creature eggs; what traitors plant (a live bomb must not be carried off) and mission cargo; food put down for pets.
    /// </summary>
    private static readonly Identifier[] LeftAloneTags =
    [
        "ignorebyai".ToIdentifier(), Tags.TraitorMissionItem, Tags.CargoMissionItem,
        "petfood1".ToIdentifier(), "petfood2".ToIdentifier(), "petfood3".ToIdentifier(),
    ];

    private static readonly List<Item> cached = new();
    private static double nextRefresh;

    /// <summary>Shared by all bots and refreshed every few seconds: it looks at every item there is.</summary>
    public static IReadOnlyList<Item> WithoutPreferences()
    {
        if (Timing.TotalTime >= nextRefresh)
        {
            nextRefresh = Timing.TotalTime + RefreshSeconds;
            cached.Clear();
            cached.AddRange(Item.ItemList.Where(IsCandidate));
        }
        else
        {
            cached.RemoveAll(static item => item.Removed);
        }
        return cached;
    }

    /// <summary>Whether a bot may take it is checked by vanilla's rules for cleanup targets (<c>IsValidTarget</c>).</summary>
    private static bool IsCandidate(Item item)
    {
        if (item.Removed || item.ParentInventory != null || item.Submarine == null || item.Prefab.PreferredContainers.Any()) { return false; }
        if (item.GetComponent<Pickable>() is not Pickable pickable || pickable.IsAttached || pickable is Door) { return false; }
        // Crates and bags (players put them where they want them) and shots in flight.
        return item.OwnInventory == null && item.GetComponent<Projectile>() == null && !LeftAloneTags.Any(item.HasTag);
    }

    /// <summary>Forgets the items of the last round.</summary>
    public static void Clear()
    {
        cached.Clear();
        nextRefresh = 0.0;
    }
}
