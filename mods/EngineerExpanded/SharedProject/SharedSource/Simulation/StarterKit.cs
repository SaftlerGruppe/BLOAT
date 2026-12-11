using Barotrauma;
using Barotrauma.Items.Components;
using EngineerExpanded.Core;

namespace EngineerExpanded.Simulation;

/// <summary>
/// Puts a first supply of spare parts and the Field Manual into the crew's submarine, once per submarine and campaign (every
/// round outside a campaign, where the submarine is new each time). The game's own stocking of cabinets is
/// no help here: it runs only when a submarine is outfitted for the first time, so a running campaign would
/// get nothing, and it silently drops an item when the cabinet happens to be full.
/// </summary>
public static class StarterKit
{
    /// <summary>What a submarine gets. The Field Manual lists these amounts (<see cref="Manual.ManualFacts"/>).</summary>
    public static readonly (Identifier Item, int Amount)[] Contents =
    {
        (ItemIds.Fuse, 4),
        (ItemIds.SteelWool, 2),
        (ItemIds.DryingSpray, 1),
        (ItemIds.ElectricalTape, 2),
        (ItemIds.Capacitor, 2),
        (ItemIds.SolderingIron, 1),
        (ItemIds.FieldManual, 1),
    };

    // Where the parts go, best first: the tags submarine builders give their cabinets, then any locker.
    private static readonly Identifier[] ContainerTags =
    {
        "engcab".ToIdentifier(), "reactorcab".ToIdentifier(), "storagecab".ToIdentifier(),
        "supplycab".ToIdentifier(), "locker".ToIdentifier(),
    };

    /// <summary>The submarines (by name) that have had their kit in this campaign.</summary>
    public static HashSet<string> Supplied { get; } = new();

    public static void OnRoundStarted(GameSession gameSession)
    {
        if (GameMain.NetworkMember is { IsClient: true }) { return; }
        if (gameSession?.GameMode is not CampaignMode) { Supplied.Clear(); }
        SupplyMainSubs();
    }

    /// <summary>
    /// Hands the kit out again as the start of a round would, for the console command ee_kit: of a new
    /// campaign (or a round outside one), or of the campaign that is already running.
    /// </summary>
    public static void DebugSupply(bool newCampaign)
    {
        if (GameMain.NetworkMember is { IsClient: true }) { return; }
        if (newCampaign) { Supplied.Clear(); }
        SupplyMainSubs();
    }

    private static void SupplyMainSubs()
    {
        foreach (Submarine sub in Submarine.MainSubs)
        {
            if (sub?.Info == null || !sub.Info.IsPlayer || Supplied.Contains(sub.Info.Name)) { continue; }
            if (Supply(sub)) { Supplied.Add(sub.Info.Name); }
        }
    }

    /// <summary>False if the submarine has no cabinet to put anything in: it is tried again next round.</summary>
    private static bool Supply(Submarine sub)
    {
        List<ItemContainer> cabinets = FindCabinets(sub);
        if (cabinets.Count == 0 || Entity.Spawner == null) { return false; }

        var reservedSlots = new Dictionary<ItemContainer, int>();
        foreach ((Identifier itemId, int amount) in Contents)
        {
            if (MapEntityPrefab.FindByIdentifier(itemId) is not ItemPrefab prefab) { continue; }

            // What is aboard already counts: a submarine that carries fuses needs no more of them.
            int aboard = Item.ItemList.Count(item => item.Prefab == prefab && !item.Removed && item.Submarine == sub);
            int needed = amount - aboard;
            foreach (ItemContainer cabinet in cabinets)
            {
                if (needed <= 0) { break; }

                // The items are only queued here, so the cabinet does not look any fuller yet: each kind
                // takes one of its empty slots, and no more of a kind than stack in one slot.
                int freeSlots = Enumerable.Range(0, cabinet.Inventory.Capacity).Count(cabinet.Inventory.IsSlotEmpty) - reservedSlots.GetValueOrDefault(cabinet);
                if (freeSlots <= 0) { continue; }

                int count = Math.Min(needed, Math.Max(1, prefab.GetMaxStackSize(cabinet.Inventory)));
                reservedSlots[cabinet] = reservedSlots.GetValueOrDefault(cabinet) + 1;
                for (int i = 0; i < count; i++)
                {
                    Entity.Spawner.AddItemToSpawnQueue(prefab, cabinet.Inventory);
                }
                needed -= count;
            }
        }

        return true;
    }

    private static List<ItemContainer> FindCabinets(Submarine sub)
    {
        var found = new List<ItemContainer>();
        foreach (Identifier tag in ContainerTags)
        {
            foreach (Item item in Item.ItemList)
            {
                if (item.Removed || item.Submarine != sub || item.NonInteractable || item.IsHidden || !item.HasTag(tag)) { continue; }
                // A cabinet fixed to the submarine, not a crate or a toolbox someone may carry off.
                if (item.ParentInventory != null || item.GetComponent<Holdable>() is { Attached: false }) { continue; }
                if (item.GetComponent<ItemContainer>() is ItemContainer container && !found.Contains(container)) { found.Add(container); }
            }
        }
        return found;
    }
}
