using Barotrauma;
using Barotrauma.Items.Components;
using CrewExpanded.Core;

namespace CrewExpanded.Orders.Deconstruct;

/// <summary>
/// Which deconstructors a bot may use, which marked items it may feed into them, and what is waiting in their output
/// (docs/DECONSTRUCT.md 2.1, 2.2, 4.2).
/// </summary>
public static class DeconstructorQueries
{
    /// <summary>Vanilla bots never use the genetic research station, which is also a deconstructor (rule 4).</summary>
    private static readonly Identifier ResearchStationTag = "geneticresearchstation".ToIdentifier();

    /// <summary>
    /// Every deconstructor the bot may use: on a friendly sub connected to the bot's (its own sub, a docked outpost),
    /// interactable, accessible, not ignored. The same checks as vanilla's (AIObjectiveDeconstructItems.OnSelected,
    /// AIObjectiveDeconstructItem.FindDeconstructor), plus rule 4.
    /// </summary>
    public static List<Deconstructor> FindUsable(Character character)
    {
        var found = new List<Deconstructor>();
        if (character.Submarine is not Submarine current) { return found; }
        foreach (Item item in Item.ItemList)
        {
            if (item.Removed || item.GetComponent<Deconstructor>() is not Deconstructor deconstructor) { continue; }
            if (deconstructor.InputContainer == null || deconstructor.OutputContainer == null) { continue; }
            if (item.HasTag(ResearchStationTag)) { continue; }
            if (item.Submarine is not Submarine sub || !character.IsOnFriendlyTeam(sub.TeamID) || !current.IsConnectedTo(sub)) { continue; }
            if (item.IgnoreByAI(character) || !item.IsInteractable(character) || !item.HasAccess(character)) { continue; }
            found.Add(deconstructor);
        }
        return found;
    }

    /// <summary>
    /// Linked to a fabricator, which counts the deconstructor's output as available ingredients
    /// (Fabricator.RefreshAvailableIngredients). Links are mirrored on load only when both sides are linkable, so both
    /// directions are checked.
    /// </summary>
    public static bool IsLinkedToFabricator(Deconstructor deconstructor)
    {
        Item item = deconstructor.Item;
        if (item.linkedTo.Any(linked => linked is Item other && other.GetComponent<Fabricator>() != null)) { return true; }
        return Item.ItemList.Any(other => !other.Removed && other.Submarine == item.Submarine
            && other.linkedTo.Contains(item) && other.GetComponent<Fabricator>() != null);
    }

    public static bool IsInOutpost(Deconstructor deconstructor) => deconstructor.Item.Submarine is { Info.IsOutpost: true };

    /// <summary>Whether <paramref name="item"/> is waiting in (or being deconstructed by) some deconstructor's input.</summary>
    public static bool IsInAnyInput(Item item)
    {
        return item.Container?.GetComponent<Deconstructor>() is Deconstructor deconstructor
            && item.ParentInventory == deconstructor.InputContainer.Inventory;
    }

    /// <summary>
    /// A marked item the bot may deconstruct, by vanilla's rules (AIObjectiveDeconstructItems.IsValidTarget): not one
    /// that needs another item to deconstruct, not in a burning room or a room with enemies, not being deconstructed by
    /// another bot. Not one already in a deconstructor's input.
    /// </summary>
    public static bool IsValidTarget(Item item, Character character)
    {
        if (item.Removed || item.IgnoreByAI(character) || IsInAnyInput(item)) { return false; }
        if (item.Prefab.DeconstructItems.Any() && item.Prefab.DeconstructItems.All(output => output.RequiredOtherItem.Length > 0)) { return false; }
        if (TargetReservations.IsReservedByOther(item, character)) { return false; }
        if (character.HasItem(item)) { return true; }
        if (!AIObjectiveCleanupItems.IsValidTarget(item, character, checkInventory: true, allowUnloading: true,
            requireValidContainer: false, ignoreItemsMarkedForDeconstruction: false))
        {
            return false;
        }
        if (item.CurrentHull is Hull hull && hull.FireSources.Count > 0) { return false; }
        foreach (Character other in Character.CharacterList)
        {
            if (other == character || !HumanAIController.IsActive(other)) { continue; }
            if (other.CurrentHull == item.CurrentHull && !HumanAIController.IsFriendly(character, other)) { return false; }
            // A bot running vanilla's own objective, e.g. one created by an event rather than by the order.
            if (other.AIController is HumanAIController otherAi
                && otherAi.ObjectiveManager.CurrentObjective is AIObjectiveDeconstructItem vanilla && vanilla.Item == item)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>Whether <paramref name="deconstructor"/> can deconstruct <paramref name="item"/> at all (e.g. not genetic material).</summary>
    public static bool CanDeconstruct(Deconstructor deconstructor, Item item)
    {
        return !item.Prefab.DeconstructItems.Any()
            || item.Prefab.DeconstructItems.Any(output => output.IsValidDeconstructor(deconstructor.Item));
    }

    /// <summary>
    /// How many more output slots the deconstructor needs to take what its input (plus <paramref name="extra"/>, a load
    /// the bot is bringing) will yield, beyond the slots that are empty now. Positive means the output would spill (rule 3).
    /// </summary>
    /// <remarks>
    /// Counts quantities: an input slot may hold a stack of 32 ores, which yields far more than one output stack. Each
    /// output kind first fills the room left in its stacks in the output, then takes new slots of its stack size.
    /// Conservative: random outputs count as if all came out, and everything inside an input item counts as one slot
    /// each (vanilla drops it into the output, Deconstructor.Update). Talents that multiply the output aren't counted;
    /// a bot then empties the running deconstructor before it spills (AIObjectiveDeconstruct.FindOutputToCollect). A
    /// single item that alone needs more than the whole output counts as fitting, so it never blocks the order forever.
    /// </remarks>
    public static int MissingOutputSlots(Deconstructor deconstructor, IEnumerable<Item>? extra)
    {
        ItemInventory output = deconstructor.OutputContainer.Inventory;
        List<Item> inputs = deconstructor.InputContainer.Inventory.AllItems.ToList();
        if (extra != null) { inputs.AddRange(extra); }

        int needed = 0;
        var amounts = new Dictionary<Identifier, int>();
        foreach (Item input in inputs)
        {
            foreach (DeconstructItem result in input.Prefab.DeconstructItems)
            {
                if (result.RequiredOtherItem.Length > 0 || !result.IsValidDeconstructor(deconstructor.Item)) { continue; }
                amounts[result.ItemIdentifier] = amounts.GetValueOrDefault(result.ItemIdentifier) + Math.Max(result.Amount, 1);
            }
            needed += input.OwnInventory?.AllItems.Count() ?? 0;
        }
        foreach (var (kind, amount) in amounts)
        {
            int stackSize = ItemPrefab.Prefabs.TryGet(kind, out ItemPrefab? prefab) ? Math.Max(prefab.GetMaxStackSize(output), 1) : 1;
            int left = amount - StackRoom(output, kind);
            if (left > 0) { needed += (left + stackSize - 1) / stackSize; }
        }
        if (inputs.Count == 1) { needed = Math.Min(needed, output.Capacity); }
        return needed - EmptySlots(output);
    }

    public static int EmptySlots(ItemInventory inventory)
    {
        int empty = 0;
        for (int i = 0; i < inventory.Capacity; i++)
        {
            if (inventory.GetItemAt(i) == null) { empty++; }
        }
        return empty;
    }

    /// <summary>How many more items of <paramref name="kind"/> fit onto the stacks of it already in the inventory.</summary>
    private static int StackRoom(ItemInventory inventory, Identifier kind)
    {
        int room = 0;
        for (int i = 0; i < inventory.Capacity; i++)
        {
            List<Item> stack = inventory.GetItemsAt(i).ToList();
            if (stack.Count == 0 || stack[0].Prefab.Identifier != kind) { continue; }
            room += Math.Max(stack[0].Prefab.GetMaxStackSize(inventory) - stack.Count, 0);
        }
        return room;
    }

    /// <summary>The items in each output slot, one list per non-empty slot.</summary>
    public static List<List<Item>> OutputStacks(Deconstructor deconstructor)
    {
        ItemInventory output = deconstructor.OutputContainer.Inventory;
        var stacks = new List<List<Item>>();
        for (int i = 0; i < output.Capacity; i++)
        {
            List<Item> stack = output.GetItemsAt(i).ToList();
            if (stack.Count > 0) { stacks.Add(stack); }
        }
        return stacks;
    }

    /// <summary>
    /// Output a bot may carry off: not claimed by another bot, legal to take (vanilla's put-away rules), and with a
    /// storage in the players' sub that takes it.
    /// </summary>
    public static bool IsCollectable(Item item, Character character)
    {
        if (item.Removed || item.IgnoreByAI(character) || TargetReservations.IsReservedByOther(item, character)) { return false; }
        // Never anything that would count as stolen (rule 1); output inherits this from the input (2.2).
        if (character.IsOnPlayerTeam && item.Illegitimate) { return false; }
        return true;
    }
}
