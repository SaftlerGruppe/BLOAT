using Barotrauma;
using Barotrauma.Items.Components;

namespace CrewExpanded.Core;

/// <summary>
/// Small item checks shared by the orders and the test commands.
/// </summary>
public static class ItemQueries
{
    /// <summary>
    /// Tags of plain storage: cabinets and shelves ("container"), crates ("crate"), cargo shelves ("cargocontainer")
    /// and toolboxes ("mobilecontainer"). Diving gear and devices have none of these.
    /// </summary>
    public static readonly IReadOnlyList<Identifier> StorageTags =
        new[] { "container", "crate", "cargocontainer", "mobilecontainer" }.Select(static tag => tag.ToIdentifier()).ToArray();

    /// <summary>A crate that belongs to a mission.</summary>
    public static readonly Identifier SecureCrateTag = "securecrate".ToIdentifier();

    /// <summary>Carried or worn by a character, directly or inside something they carry.</summary>
    public static bool IsHeldByCharacter(Item item) => item.GetRootInventoryOwner() is Character;

    public static bool IsPlainStorage(Item container) => StorageTags.Any(tag => container.HasTag(tag));

    private static readonly Identifier PersonalLockerTag = "crewcab".ToIdentifier();

    /// <summary>A crew member's personal locker (container tag <c>crewcab</c>, set per container in the sub editor).</summary>
    public static bool IsPersonalLocker(Item container) => container.HasTag(PersonalLockerTag);

    /// <summary>
    /// Whether one of the item's containers has a slot that explicitly asks for <paramref name="tag"/>, such as the
    /// battery slot of a flashlight or of an artifact case. Plain cabinets and crates don't name what they hold.
    /// </summary>
    public static bool HasSlotFor(Item item, Identifier tag)
    {
        return item.GetComponents<ItemContainer>().Any(container => ContainerAsksFor(container, tag));
    }

    public static bool ContainerAsksFor(ItemContainer container, Identifier tag)
    {
        return AsksFor(container.ContainableItems, tag) || AsksFor(container.AllSubContainableItems, tag);
    }

    // Both lists are null when the container has no restrictions of that kind.
    private static bool AsksFor(List<RelatedItem>? relatedItems, Identifier tag)
    {
        return relatedItems != null
            && relatedItems.Any(related => related.Identifiers.Contains(tag) && !related.ExcludedIdentifiers.Contains(tag));
    }

    /// <summary>Some container around the item tells bots not to take things out of it.</summary>
    public static bool IsInNoTakeContainer(Item item)
    {
        for (Item? container = item.Container; container != null; container = container.Container)
        {
            if (container.HasTag(Tags.DontTakeItems) || container.HasTag(Tags.DontTakeItemsUnlessEmergency)) { return true; }
        }
        return false;
    }

    /// <summary>
    /// In a sub the bot may use items from: its own sub and subs docked to it, never wrecks or outposts. Vanilla counts
    /// the players' own outposts as home, so outposts are excluded explicitly: restocking never takes anything from a
    /// station or carries anything into one.
    /// Checked on the outermost container, because contained items don't always have a hull or submarine of their own.
    /// </summary>
    public static bool IsInUsableSub(Item item, Character character)
    {
        Item root = item.RootContainer ?? item;
        return AIObjectiveCleanupItems.IsItemInsideValidSubmarine(root, character) && !IsInOutpost(root);
    }

    /// <summary>The character's home: its team's main sub, else the main sub.</summary>
    public static Submarine? HomeSub(Character? character)
    {
        if (character != null && Submarine.MainSubs.FirstOrDefault(sub => sub?.TeamID == character.TeamID) is Submarine own)
        {
            return own;
        }
        return Submarine.MainSub;
    }

    public static bool IsInOutpost(Item item) => (item.RootContainer ?? item).Submarine?.Info?.IsOutpost ?? false;

    /// <summary>The character stands in an outpost (friendly or the players' own), not aboard a sub.</summary>
    public static bool IsInOutpost(Character character) => character.Submarine?.Info?.IsOutpost ?? false;
}
