using Barotrauma;
using Barotrauma.Extensions;
using Barotrauma.Items.Components;
using CrewExpanded.Core;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Loot;

/// <summary>
/// Which bodies may be looted and which items on them (docs/LOOT_BODIES.md L2–L5, L8, 4.3): the only place where the
/// mod lets a bot take items out of another character's inventory.
/// </summary>
/// <remarks>
/// Every check returns a short reason when it refuses, for the <c>bloat_crewexpanded_lootables</c> test command.
/// </remarks>
public static class LootTargets
{
    /// <summary>Slots whose items always stay on the body: the ID card, the health interface and prosthetics (L4).</summary>
    private const InvSlotType NeverLootedSlots = InvSlotType.Card | CharacterInventory.HealthInterfaceSlots;

    /// <summary>
    /// Whether this bot may loot at all: only the players' crew, and never at an outpost (L5): not while standing in
    /// one, nor while the bot's sub is docked to one.
    /// </summary>
    public static bool MayLoot(Character bot)
    {
        if (!bot.IsOnPlayerTeam || bot.IsDead || bot.Removed) { return false; }
        return !IsAtOutpost(bot);
    }

    public static bool IsAtOutpost(Character bot)
    {
        if (ItemQueries.IsInOutpost(bot)) { return true; }
        Submarine? sub = bot.Submarine ?? ItemQueries.HomeSub(bot);
        return sub != null && sub.GetConnectedSubs().Any(static connected => connected.Info?.IsOutpost ?? false);
    }

    /// <summary>The dead enemies in subs the bot may loot from.</summary>
    public static IEnumerable<Character> FindBodies(Character bot)
    {
        foreach (Character body in Character.CharacterList)
        {
            if (body.IsDead && IsLootableBody(body, bot, out _)) { yield return body; }
        }
    }

    /// <summary>A dead enemy lying in our sub (L2, L3, L6).</summary>
    public static bool IsLootableBody(Character body, Character bot, out string reason)
    {
        reason = "";
        if (body == bot) { reason = "self"; return false; }
        if (body.Removed || body.Inventory == null) { reason = "removed"; return false; }
        // Before the alive check, so the debug command reports a living husk as what it is.
        if (IsHuskedCrewmate(body)) { reason = "husked crewmate"; return false; }
        // Dead only (L3): unconscious or stunned enemies keep their items.
        if (!body.IsDead) { reason = "alive"; return false; }
        if (body.CurrentHull == null || body.Submarine is not Submarine sub) { reason = "outside"; return false; }
        if (sub.Info?.IsOutpost ?? false) { reason = "in an outpost"; return false; }
        if (!bot.IsAllowedToInteractWithItemsOnSub(sub)
            || (bot.Submarine != null && !bot.Submarine.IsConnectedTo(sub)))
        {
            reason = "not in our sub";
            return false;
        }
        // Crew, dead or alive, keep their gear (L8); so do pets and friendly NPCs (L2).
        if (body.TeamID == bot.TeamID) { reason = "crew"; return false; }
        if (body.IsPet) { reason = "pet"; return false; }
        if (HumanAIController.IsFriendly(bot, body)) { reason = "friendly"; return false; }
        // The players choose which kinds of enemies are looted.
        if (body.IsHuman ? !ModSettings.Loot.Humans.Value : !ModSettings.Loot.Monsters.Value)
        {
            reason = body.IsHuman ? "human enemies not looted (setting)" : "monsters not looted (setting)";
            return false;
        }
        return true;
    }

    /// <summary>
    /// A crewmate who turned into a husk (LQ3, decided 2026-12-08: treated as crew). The husk is a new character with
    /// team None and a copy of the crewmate's info (AfflictionHusk), so it's recognised by name and job among the crew's
    /// infos, which keep the original after the crewmate's body is removed.
    /// </summary>
    public static bool IsHuskedCrewmate(Character body)
    {
        if (!body.IsHusk || body.Info is not CharacterInfo info) { return false; }
        if (GameMain.GameSession?.CrewManager is not CrewManager crew) { return false; }
        Identifier job = info.Job?.Prefab.Identifier ?? Identifier.Empty;
        return crew.GetCharacterInfos(includeReserveBench: true).Any(crewInfo =>
            crewInfo != info
            && crewInfo.Name == info.Name
            && (crewInfo.Job?.Prefab.Identifier ?? Identifier.Empty) == job);
    }

    /// <summary>The body the item lies on directly (in one of its inventory slots), or <c>null</c>.</summary>
    public static Character? BodyOf(Item item) => item.ParentInventory?.Owner as Character;

    /// <summary>The top-level items on a body that may be looted (L4, L5); items inside them go along.</summary>
    public static IEnumerable<Item> FindItems(Character body, Character bot)
    {
        var seen = new HashSet<Item>();
        CharacterInventory inventory = body.Inventory;
        for (int i = 0; i < inventory.Capacity; i++)
        {
            foreach (Item item in inventory.GetItemsAt(i))
            {
                if (seen.Add(item) && IsLootableItemOn(item, body, bot, out _)) { yield return item; }
            }
        }
    }

    /// <summary>The item lies on a lootable body and may be taken by this bot right now.</summary>
    public static bool IsLootableItem(Item item, Character bot)
    {
        return BodyOf(item) is Character body && IsLootableBody(body, bot, out _) && IsLootableItemOn(item, body, bot, out _);
    }

    /// <summary>Item rules (L4, L5), the body already checked.</summary>
    public static bool IsLootableItemOn(Item item, Character body, Character bot, out string reason)
    {
        reason = "";
        if (item.Removed || item.ParentInventory != body.Inventory) { reason = "not on the body"; return false; }
        if (IsInNeverLootedSlot(item, body.Inventory)) { reason = "kept slot"; return false; }
        if (item.GetComponent<IdCard>() != null) { reason = "ID card"; return false; }
        if (item.DontCleanUp) { reason = "don't clean up"; return false; }
        // Never theft (L5, rule 2), as vanilla's Cleanup Items.
        if (bot.IsOnPlayerTeam && item.Illegitimate) { reason = "illegitimate"; return false; }
        if (item.GetComponents<Pickable>().None(static pickable => pickable is not Door && pickable.CanBePicked)) { reason = "not pickable"; return false; }
        if (!item.IsInteractable(bot)) { reason = "not interactable"; return false; }
        return true;
    }

    private static bool IsInNeverLootedSlot(Item item, CharacterInventory inventory)
    {
        for (int i = 0; i < inventory.Capacity; i++)
        {
            if (NeverLootedSlots.HasFlag(inventory.SlotTypes[i]) && inventory.SlotTypes[i] != InvSlotType.None
                && inventory.IsInSlot(item, i))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Vanilla's hull rules for cleanup (AIObjectiveCleanupItems.IsValidTarget): no fire in the body's room and no
    /// active hostile there (rule 5).
    /// </summary>
    public static bool IsHullSafe(Character body, Character bot)
    {
        Hull? hull = body.CurrentHull;
        if (hull == null) { return false; }
        if (hull.FireSources.Count > 0) { return false; }
        foreach (Character other in Character.CharacterList)
        {
            if (other == bot || other == body || !HumanAIController.IsActive(other)) { continue; }
            if (other.CurrentHull == hull && !HumanAIController.IsFriendly(bot, other)) { return false; }
        }
        return true;
    }

    /// <summary>
    /// Where a looted item goes (L7): <see cref="Destinations.FindStorage"/> first; for items no plain storage takes
    /// (diving suits, LQ4) the nearest container the item names as preferred, such as a diving suit locker. Every result
    /// has a free slot no other bot has claimed.
    /// </summary>
    public static ContainerSlot? FindDestination(Item item, Character bot, IReadOnlyCollection<Item>? exclude = null)
    {
        return Destinations.FindStorage(item, bot, exclude) ?? FindPreferredContainer(item, bot, exclude);
    }

    private static ContainerSlot? FindPreferredContainer(Item item, Character bot, IReadOnlyCollection<Item>? exclude)
    {
        ContainerSlot? best = null;
        float bestDistance = float.MaxValue;
        foreach (Item candidate in Item.ContainerItems)
        {
            if (candidate.Removed || candidate == item || candidate.IsOwnedBy(item)) { continue; }
            if (exclude != null && exclude.Contains(candidate)) { continue; }
            if (ItemQueries.IsHeldByCharacter(candidate) || ItemQueries.IsInNoTakeContainer(candidate)) { continue; }
            if (candidate.HasTag(Tags.DontTakeItems) || candidate.HasTag(Tags.DontTakeItemsUnlessEmergency)) { continue; }
            // Never machines: their slots are for processing, not storage.
            Item root = candidate.RootContainer ?? candidate;
            if (root.GetComponent<Fabricator>() != null || root.GetComponent<Deconstructor>() != null) { continue; }
            if (!candidate.HasAccess(bot) || !ItemQueries.IsInUsableSub(candidate, bot)) { continue; }
            foreach (ItemContainer container in candidate.GetComponents<ItemContainer>())
            {
                if (container.Inventory == null || !container.Inventory.CanBePut(item)) { continue; }
                if (!item.IsContainerPreferred(container, out bool preferencesDefined, out _) || !preferencesDefined) { continue; }
                if (!container.ShouldBeContained(item, out _)) { continue; }
                var slot = new ContainerSlot(container, null);
                if (TargetReservations.OtherSpaceClaims(candidate, bot) >= slot.FreeSlotsFor(item)) { continue; }
                float distance = Vector2.DistanceSquared((candidate.RootContainer ?? candidate).WorldPosition, bot.WorldPosition);
                if (distance < bestDistance)
                {
                    best = slot;
                    bestDistance = distance;
                }
            }
        }
        return best;
    }
}
