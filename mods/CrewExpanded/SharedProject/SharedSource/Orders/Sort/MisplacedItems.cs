using Barotrauma;
using Barotrauma.Items.Components;
using CrewExpanded.Core;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Sort;

/// <summary>
/// One step of sorting: carry <see cref="Item"/> from where it is to a container that ranks strictly higher for it
/// (docs/SORT_STORAGE.md T1).
/// </summary>
/// <param name="Source">The container the item is in, or <c>null</c> for the bot's own pockets and hands (T8).</param>
/// <param name="SourceRank">How the item ranks where it is now (<see cref="Destinations.StorageRank"/>); 0 in pockets.</param>
public sealed record SortMove(Item Item, ItemContainer? Source, int SourceRank, ContainerSlot Destination, int DestinationRank)
{
    public int Gain => DestinationRank - SourceRank;
}

/// <summary>
/// Finds items that have a strictly better container with room (docs/SORT_STORAGE.md 3.2, 3.3): first in the bot's
/// own pockets and hands, then in the sub's fixed storage and in crates standing in a crate rack.
/// </summary>
/// <remarks>
/// Strict upgrades only: the rank of an item depends only on the item and the container, so every move raises it and
/// the order always finishes. Destinations come from <see cref="Destinations.FindStorage"/>, which every order of the mod
/// uses to put things away (T7), so this order never undoes what the others store.
/// </remarks>
public static class MisplacedItems
{
    /// <summary>Containers that rank this high for an item are as good as it gets: a player put it there on purpose.</summary>
    private const int TopRank = 4;

    private static readonly Identifier RespawnContainerTag = "respawncontainer".ToIdentifier();
    private static readonly Identifier SecureCrateTag = "securecrate".ToIdentifier();

    /// <summary>
    /// The next move: something the bot carries but doesn't need first (T8), else the stored item with the biggest
    /// rank gain, nearest first. <c>null</c> when everything is where it belongs.
    /// </summary>
    /// <param name="pockets">
    /// Whether the bot's own pockets count (T8, and the setting). Idle sorting leaves them alone: what an idle bot carries
    /// may belong to work another objective has only paused.
    /// </param>
    public static SortMove? FindNext(Character character, Func<Item, bool> skip, bool pockets = true)
    {
        if (pockets && ModSettings.Sort.Pockets.Value && FindInPockets(character, skip).FirstOrDefault() is SortMove fromPockets) { return fromPockets; }

        SortMove? best = null;
        float bestDistance = float.MaxValue;
        foreach (SortMove move in FindInStorage(character, skip))
        {
            float distance = Vector2.DistanceSquared(SourcePosition(move), character.WorldPosition);
            if (best == null || move.Gain > best.Gain || (move.Gain == best.Gain && distance < bestDistance))
            {
                best = move;
                bestDistance = distance;
            }
        }
        if (best == null) { return null; }
        // The destination may have been found for another item of the same kind (see FindInStorage): ask again for this
        // one, nearest to the bot. If that finds nothing, the delivery re-plans on the way.
        return Destinations.FindStorage(best.Item, character, betterThanRank: best.SourceRank) is ContainerSlot slot
            ? best with { Destination = slot, DestinationRank = Destinations.StorageRank(best.Item, slot.Container) }
            : best;
    }

    /// <summary>Every misplaced item the bot could move now, pockets first (for the test command).</summary>
    public static IEnumerable<SortMove> FindAll(Character character)
        => (ModSettings.Sort.Pockets.Value ? FindInPockets(character, static _ => false) : [])
            .Concat(FindInStorage(character, static _ => false));

    /// <summary>Items in the bot's pockets and hands that it doesn't need, with a container that has room (T8).</summary>
    public static IEnumerable<SortMove> FindInPockets(Character character, Func<Item, bool> skip)
    {
        foreach (Item item in PocketItems(character))
        {
            if (skip(item)) { continue; }
            // Pockets rank 0: any storage that suits the item better than a crate does. No room: it stays in the pocket.
            if (Destinations.FindStorage(item, character, betterThanRank: 0) is not ContainerSlot slot) { continue; }
            yield return new SortMove(item, null, 0, slot, Destinations.StorageRank(item, slot.Container));
        }
    }

    /// <summary>
    /// Stored items with a strictly better container that has room. The destination is looked up once per kind of item
    /// and rank per scan: a sub holds hundreds of stored items, but few kinds.
    /// </summary>
    public static IEnumerable<SortMove> FindInStorage(Character character, Func<Item, bool> skip)
    {
        var destinations = new Dictionary<(Identifier, int), (ContainerSlot? Slot, int Rank)>();
        foreach (Item containerItem in Item.ContainerItems.ToList())
        {
            if (!IsSource(containerItem, character)) { continue; }
            ItemContainer source = containerItem.GetComponent<ItemContainer>()!;
            foreach (Item item in source.Inventory.AllItems.Distinct().ToList())
            {
                if (skip(item) || !IsMovable(item, character)) { continue; }
                int rank = Destinations.StorageRank(item, source);
                if (rank >= TopRank) { continue; }

                var key = (item.Prefab.Identifier, rank);
                if (!destinations.TryGetValue(key, out var destination))
                {
                    ContainerSlot? slot = Destinations.FindStorage(item, character, betterThanRank: rank);
                    destination = (slot, slot == null ? 0 : Destinations.StorageRank(item, slot.Container));
                    destinations[key] = destination;
                }
                if (destination.Slot is ContainerSlot found)
                {
                    yield return new SortMove(item, source, rank, found, destination.Rank);
                }
            }
        }
    }

    /// <summary>
    /// What the bot carries and may put away (T8): items in its free slots and hands and a weapon on its back, not inside
    /// other items. Kept are worn gear (any other slot: clothes, suit, headset, ID card, a backpack), job items (TQ5), a
    /// weapon in its hands or on its back (unless that setting is off), items another order left for the shared put-away,
    /// and items vanilla's cleanup would leave alone too.
    /// </summary>
    public static IEnumerable<Item> PocketItems(Character character)
    {
        return CarriedItems(character).Where(entry => entry.KeptBecause == null).Select(entry => entry.Item);
    }

    /// <summary>
    /// Every item in the bot's free slots and hands and every weapon on its back, with the reason it is kept (<c>null</c>:
    /// it may be put away).
    /// </summary>
    public static IEnumerable<(Item Item, string? KeptBecause)> CarriedItems(Character character)
    {
        if (character.Inventory is not CharacterInventory inventory) { yield break; }
        var seen = new HashSet<Item>();
        IReadOnlyList<Item> pendingPutAway = OrderWatcher.PendingItems(character);
        for (int i = 0; i < inventory.Capacity; i++)
        {
            InvSlotType slotType = inventory.SlotTypes[i];
            bool inHands = slotType is InvSlotType.LeftHand or InvSlotType.RightHand;
            // Vanilla slings a weapon the bot isn't using onto its back (the bag slot): still a carried weapon, not worn gear.
            bool onBack = slotType == InvSlotType.Bag;
            if (slotType != InvSlotType.Any && !inHands && !onBack) { continue; }
            foreach (Item item in inventory.GetItemsAt(i).ToList())
            {
                if (onBack && !IsWeapon(item)) { continue; }
                if (!seen.Add(item) || item.Removed) { continue; }
                // A two-handed item, or one held and also listed in another slot, is judged where the bot holds it.
                bool held = inHands || onBack || character.HeldItems.Contains(item);
                yield return (item, KeptBecause(character, item, held, pendingPutAway));
            }
        }
    }

    private static string? KeptBecause(Character character, Item item, bool held, IReadOnlyList<Item> pendingPutAway)
    {
        if (item.DontCleanUp || item.Illegitimate || item.IgnoreByAI(character)) { return "left alone by cleanup rules"; }
        if (Item.DeconstructItems.Contains(item)) { return "marked for deconstruction"; }
        if (pendingPutAway.Contains(item)) { return "another order's put-away"; }
        if (held && IsWeapon(item) && ModSettings.Sort.KeepHeldWeapon.Value) { return "weapon carried"; }
        return IsJobItem(character, item) ? "job item" : null;
    }

    /// <summary>
    /// Whether the bot's job spawns it with items of this kind (TQ5). Vanilla marks no item as a job item, so every item
    /// with an identifier from the job variant's item set counts, whatever team or game mode it is meant for.
    /// </summary>
    public static bool IsJobItem(Character character, Item item)
    {
        if (character.Info?.Job is not Job job) { return false; }
        Identifier identifier = item.Prefab.Identifier;
        return job.HasJobItem(jobItem => jobItem.ItemIdentifier == identifier || jobItem.ItemIdentifierTeam2 == identifier);
    }

    /// <summary>Guns, harpoons, knives, batons, and tools that double as melee weapons (wrench, crowbar).</summary>
    public static bool IsWeapon(Item item)
    {
        // The MeleeWeapon component isn't public, so the item's definition is asked instead.
        return item.HasTag(Tags.Weapon) || item.GetComponent<RangedWeapon>() != null
            || item.Prefab.ConfigElement.GetChildElement("MeleeWeapon") != null;
    }

    /// <summary>
    /// Containers items are taken out of (3.3): fixed storage in the sub (cabinets, shelves, crate racks), and crates
    /// standing in a crate rack (T2). Not loose crates or toolboxes on the floor (Cleanup Items' job, T5), not containers
    /// inside other items or held by anyone, not personal lockers (T4), machines, secure or sealed crates, cargo mission
    /// crates or the respawn container.
    /// </summary>
    public static bool IsSource(Item container, Character character)
    {
        if (container.Removed || container.GetComponent<ItemContainer>()?.Inventory == null) { return false; }
        if (!Destinations.IsStorageFor(container, character)) { return false; }
        if (container.IgnoreByAI(character)) { return false; }
        if (container.HasTag(RespawnContainerTag) || container.HasTag(SecureCrateTag) || container.HasTag(Tags.CargoMissionItem)) { return false; }
        // Never out of a personal locker, even where the players let orders store things in them.
        if (ItemQueries.IsPersonalLocker(container)) { return false; }
        if (Destinations.IsCrate(container))
        {
            return ModSettings.Sort.RackedCrates.Value && container.Container is Item rack && rack.HasTag(Tags.CargoContainer) && IsFixed(rack);
        }
        return IsFixed(container);
    }

    /// <summary>Part of the sub: not inside anything and without a physics body of its own (loose items have one).</summary>
    private static bool IsFixed(Item container)
    {
        return container.ParentInventory == null && container.body is not { Enabled: true };
    }

    /// <summary>An item in a source that a bot may take out, by vanilla's cleanup rules (not wired, not illegitimate ...).</summary>
    private static bool IsMovable(Item item, Character character)
    {
        if (item.HasTag(Tags.CargoMissionItem) || item.IgnoreByAI(character)) { return false; }
        if (TargetReservations.IsReservedByOther(item, character)) { return false; }
        return AIObjectiveCleanupItems.IsValidTarget(item, character, checkInventory: false, allowUnloading: true, requireValidContainer: false);
    }

    private static Vector2 SourcePosition(SortMove move)
    {
        Item source = move.Source?.Item ?? move.Item;
        return (source.RootContainer ?? source).WorldPosition;
    }

    public static string Describe(Item item) => $"{item.Prefab.Identifier} ({item.ID})";

    public static string Describe(SortMove move, Character character)
    {
        string source = move.Source is ItemContainer container ? Describe(container.Item) : $"the pockets of {character.Name}";
        return $"{Describe(move.Item)} in {source}, rank {move.SourceRank} -> {Describe(move.Destination.Item)}, rank {move.DestinationRank}";
    }
}
