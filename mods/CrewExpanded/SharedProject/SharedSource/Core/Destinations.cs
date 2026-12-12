using Barotrauma;
using Barotrauma.Items.Components;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Core;

/// <summary>
/// Finds where a bot should take an item: our replacement for vanilla's general put-away, which picks a container
/// with room when it looks and drops the item if the slot is gone on arrival.
/// </summary>
/// <remarks>
/// Every result has a free slot that no other bot has claimed (<see cref="TargetReservations.TryClaimSpace"/>).
/// </remarks>
public static class Destinations
{
    /// <summary>
    /// The nearest working container with tag <paramref name="refillerTag"/> (oxygen refiller, battery charger) that
    /// has a free slot for the item.
    /// </summary>
    public static ContainerSlot? FindRefiller(Item item, Character character, Identifier refillerTag, IReadOnlyCollection<Item>? exclude = null)
    {
        return FindNearest(item, character, exclude, candidate =>
            candidate.HasTag(refillerTag)
            // Vanilla's checks: usable sub, access, not held by someone else, powered if it needs power.
            && AIObjectiveLoadItems.IsValidTarget(candidate, character) ? 1 : 0);
    }

    /// <summary>
    /// The nearest plain storage (cabinet, shelf, toolbox, crate) with a free slot that accepts the item, preferring
    /// containers meant for it, like vanilla's put-away does (<see cref="StorageRank"/>). Crates only when nothing
    /// else has room. Never a personal locker (<c>crewcab</c>, docs/SORT_STORAGE.md T4).
    /// </summary>
    /// <param name="betterThanRank">
    /// Only containers that rank strictly higher than this for the item, and never a crate: Sort Storage's strict
    /// upgrades (docs/SORT_STORAGE.md T1). <c>null</c> (the default) for every other order.
    /// </param>
    public static ContainerSlot? FindStorage(Item item, Character character, IReadOnlyCollection<Item>? exclude = null, int? betterThanRank = null)
    {
        return FindNearest(item, character, exclude, candidate =>
        {
            if (!IsStorageFor(candidate, character)) { return 0; }

            ItemContainer container = candidate.GetComponent<ItemContainer>()!;
            int rank = StorageRank(item, container);
            if (betterThanRank is int floor)
            {
                return rank > floor && !IsCrate(candidate) ? rank : 0;
            }
            // Shifted by one so crates stay usable as a last resort; refused and disfavoured containers never are.
            if (rank > 0) { return rank + 1; }
            return rank == 0 && IsCrate(candidate) && !IsDisfavoured(item, container) ? 1 : 0;
        });
    }

    /// <summary>
    /// Any storage with a free slot that takes the item, for loose items whose own storage is missing or full: the best
    /// ranked, then the nearest cabinet or shelf meant for other things, and a crate in a crate rack last. Never storage
    /// a player restricted to other items, a personal locker, a mission's secure crate, or a crate or toolbox lying
    /// around: bots clean those out again.
    /// </summary>
    public static ContainerSlot? FindStorageAnywhere(Item item, Character character, IReadOnlyCollection<Item>? exclude = null)
    {
        return FindNearest(item, character, exclude, candidate =>
        {
            if (!IsStorageFor(candidate, character) || IsLyingAround(candidate)) { return 0; }
            if (candidate.HasTag(ItemQueries.SecureCrateTag) || candidate.HasTag(Tags.CargoMissionItem)) { return 0; }

            int rank = StorageRank(item, candidate.GetComponent<ItemContainer>()!);
            if (rank < 0) { return 0; }
            return rank > 0 ? rank + 2 : IsCrate(candidate) ? 1 : 2;
        });
    }

    /// <summary>Not fixed to the sub and not stored anywhere itself.</summary>
    private static bool IsLyingAround(Item container)
    {
        return container.ParentInventory == null && container.GetComponent<Pickable>() is { IsAttached: false };
    }

    /// <summary>
    /// Whether <paramref name="candidate"/> is storage the bot may put things into: plain storage in a usable sub that
    /// it has access to, not held by anyone, not part of a machine, not a personal locker and not marked as off limits.
    /// </summary>
    public static bool IsStorageFor(Item candidate, Character character)
    {
        if (!ItemQueries.IsPlainStorage(candidate)) { return false; }
        if (ItemQueries.IsHeldByCharacter(candidate) || ItemQueries.IsInNoTakeContainer(candidate)) { return false; }
        if (candidate.HasTag(Tags.DontTakeItems) || candidate.HasTag(Tags.DontTakeItemsUnlessEmergency)) { return false; }
        // Players keep their own things there; bots stay out (docs/SORT_STORAGE.md T4), unless the players allow it.
        if (ModSettings.General.NoCrewCabinets.Value && ItemQueries.IsPersonalLocker(candidate)) { return false; }
        Item root = candidate.RootContainer ?? candidate;
        if (root.GetComponent<Fabricator>() != null || root.GetComponent<Deconstructor>() != null) { return false; }
        return candidate.HasAccess(character) && ItemQueries.IsInUsableSub(candidate, character);
    }

    /// <summary>
    /// How well <paramref name="container"/> suits <paramref name="item"/>, highest first (docs/SORT_STORAGE.md 3.2):
    /// 4 restricted by a player to items like this one, 3 primary, 2 secondary, 1 plain storage the item states no
    /// preference for, 0 crates and storage the item has preferences against, -1 restricted to other items.
    /// </summary>
    /// <remarks>
    /// Only about preference: access, room and which sub are the caller's checks. Shared by <see cref="FindStorage"/>
    /// and Sort Storage, which also ranks the container an item is in now.
    /// </remarks>
    public static int StorageRank(Item item, ItemContainer container)
    {
        // Respects what players have restricted the container to.
        if (!container.ShouldBeContained(item, out bool restrictionsDefined)) { return -1; }
        if (restrictionsDefined) { return 4; }
        // A crate is for transport, even when it's the item's cargo container: anything in one may move up.
        if (IsCrate(container.Item)) { return 0; }
        if (item.IsContainerPreferred(container, out bool preferencesDefined, out bool isSecondary))
        {
            return !preferencesDefined ? 1 : isSecondary ? 2 : 3;
        }
        return preferencesDefined ? 0 : 1;
    }

    /// <summary>A cargo crate (<c>metalcrate</c>, <c>mediccrate</c> ...): for transport, not for keeping things in.</summary>
    public static bool IsCrate(Item container) => container.HasTag(Tags.Crate);

    /// <summary>The item names preferred containers, and this isn't one of them.</summary>
    private static bool IsDisfavoured(Item item, ItemContainer container)
    {
        return !item.IsContainerPreferred(container, out bool preferencesDefined, out _) && preferencesDefined;
    }

    /// <summary>A refiller or charger if there is one with room, else storage.</summary>
    public static ContainerSlot? FindRefillerOrStorage(Item item, Character character, Identifier refillerTag, IReadOnlyCollection<Item>? exclude = null)
    {
        return FindRefiller(item, character, refillerTag, exclude) ?? FindStorage(item, character, exclude);
    }

    /// <summary>
    /// The nearest container among those with the highest score (score 0 rules a container out) that has a free slot
    /// for the item not claimed by another bot.
    /// </summary>
    private static ContainerSlot? FindNearest(Item item, Character character, IReadOnlyCollection<Item>? exclude, Func<Item, int> score)
    {
        ContainerSlot? best = null;
        int bestScore = 0;
        float bestDistance = float.MaxValue;
        foreach (Item candidate in Item.ContainerItems)
        {
            if (candidate.Removed || candidate == item || (exclude != null && exclude.Contains(candidate))) { continue; }
            // Never into the item itself or something it contains.
            if (candidate.IsOwnedBy(item)) { continue; }
            if (candidate.GetComponent<ItemContainer>() is not ItemContainer container || container.Inventory == null) { continue; }
            if (!container.Inventory.CanBePut(item)) { continue; }

            int candidateScore = score(candidate);
            if (candidateScore <= 0 || candidateScore < bestScore) { continue; }

            var slot = new ContainerSlot(container, null);
            if (TargetReservations.OtherSpaceClaims(candidate, character) >= slot.FreeSlotsFor(item)) { continue; }

            Vector2 position = (candidate.RootContainer ?? candidate).WorldPosition;
            float distance = Vector2.DistanceSquared(position, character.WorldPosition);
            if (candidateScore > bestScore || distance < bestDistance)
            {
                best = slot;
                bestScore = candidateScore;
                bestDistance = distance;
            }
        }
        return best;
    }
}
