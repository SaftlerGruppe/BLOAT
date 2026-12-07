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
    /// else has room.
    /// </summary>
    public static ContainerSlot? FindStorage(Item item, Character character, IReadOnlyCollection<Item>? exclude = null)
    {
        return FindNearest(item, character, exclude, candidate =>
        {
            if (!ItemQueries.IsPlainStorage(candidate)) { return 0; }
            if (ItemQueries.IsHeldByCharacter(candidate) || ItemQueries.IsInNoTakeContainer(candidate)) { return 0; }
            if (candidate.HasTag(Tags.DontTakeItems) || candidate.HasTag(Tags.DontTakeItemsUnlessEmergency)) { return 0; }
            Item root = candidate.RootContainer ?? candidate;
            if (root.GetComponent<Fabricator>() != null || root.GetComponent<Deconstructor>() != null) { return 0; }
            if (!candidate.HasAccess(character) || !ItemQueries.IsInUsableSub(candidate, character)) { return 0; }

            ItemContainer container = candidate.GetComponent<ItemContainer>()!;
            int rank = StorageRank(item, container);
            // Shifted by one so crates stay usable as a last resort; refused and disfavoured containers never are.
            if (rank > 0) { return rank + 1; }
            return rank == 0 && IsCrate(candidate) && !IsDisfavoured(item, container) ? 1 : 0;
        });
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

    private static readonly Identifier CrateTag = "crate".ToIdentifier();

    private static bool IsCrate(Item container) => container.HasTag(CrateTag);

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
