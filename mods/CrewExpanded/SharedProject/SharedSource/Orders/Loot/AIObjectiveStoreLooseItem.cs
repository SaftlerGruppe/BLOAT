using Barotrauma;
using Barotrauma.Items.Components;
using CrewExpanded.Core;

namespace CrewExpanded.Orders.Loot;

/// <summary>
/// Vanilla's way of putting one loose item away, which doesn't give up when the containers vanilla would use are missing
/// or full: the item then goes into any storage with room (<see cref="Destinations.FindStorageAnywhere"/>).
/// </summary>
/// <remarks>
/// <para>
/// Vanilla searches first, so an item whose own storage has room always goes there. Failing that, vanilla only takes
/// steel cabinets (HumanAIController.FindSuitableContainer: containers tagged <c>locker</c>, never a medical or supply
/// cabinet). Once those are full, or restricted by a player, the item would stay on the floor.
/// </para>
/// <para>
/// Items without any preferred container (<see cref="LooseItems"/>) skip vanilla's search, which would take any
/// container there is, crew cabinets included.
/// </para>
/// <para>
/// Only for items on the floor or in the bot's hands: what lies in a loose crate is stored already, and only moves
/// where vanilla finds it a proper place. Sort Storage later moves an item to its own storage once that has room.
/// </para>
/// </remarks>
public sealed class AIObjectiveStoreLooseItem : AIObjectiveCleanupItem
{
    /// <summary>A path search is slow; with this many containers out of reach the item waits for the next try.</summary>
    private const int MaxPathSearches = 5;

    /// <summary>Storage this objective picked itself; each is tried once.</summary>
    private readonly HashSet<Item> tried = new();
    /// <summary>Inside vanilla's Act, where giving up means that no container suits the item.</summary>
    private bool searching;
    /// <summary>The bot set out with or for the item, towards vanilla's container or one this objective picked.</summary>
    private bool moving;
    /// <summary>The bot had the item in hand, so the item is in reach and a failed move is the container's fault.</summary>
    private bool carried;
    /// <summary>Inside vanilla's check whether the item still needs cleaning up; giving up there is final.</summary>
    private bool checking;

    public AIObjectiveStoreLooseItem(Item item, Character character, AIObjectiveManager objectiveManager, float priorityModifier)
        : base(item, character, objectiveManager, priorityModifier)
    {
        // A failed move is dealt with in Act.
        AbandonWhenCannotCompleteSubObjectives = false;
    }

    private bool MayGoAnywhere => ModSettings.Loot.StoreAnywhere.Value && (item.ParentInventory == null || character.HasItem(item));

    public override void Update(float deltaTime)
    {
        base.Update(deltaTime);
        if (!carried && character.HasItem(item)) { carried = true; }
    }

    protected override bool CheckObjectiveState()
    {
        checking = true;
        bool completed = base.CheckObjectiveState();
        checking = false;
        return completed;
    }

    protected override void Act(float deltaTime)
    {
        if (!SubObjectives.Any())
        {
            // Back here with the item not stored: the container filled up or is out of reach. Not left to vanilla's
            // search, which doesn't start over once it has finished.
            bool failed = moving || (PreferredContainer != null && !PreferredContainer.Inventory.CanBePut(item));
            if (moving && !carried)
            {
                // Couldn't even get the item.
                Abandon = true;
                return;
            }
            bool unplaced = PreferredContainer == null && !item.Prefab.PreferredContainers.Any();
            if ((failed || unplaced) && !(MayGoAnywhere && TryPickStorage()))
            {
                Abandon = true;
                return;
            }
        }
        searching = true;
        base.Act(deltaTime);
        searching = false;
        moving = SubObjectives.Any();
    }

    protected override void OnAbandon()
    {
        if (moving && carried && !checking && IsAllowed && SubObjectives.Any())
        {
            // Vanilla's reaction to a container it couldn't put the item into: Act looks for another one once the failed
            // move is gone. (When Act itself gives up, no sub-objective is left.)
            Abandon = false;
            return;
        }
        if (searching && MayGoAnywhere && TryPickStorage())
        {
            // Not giving up after all: the next Act heads for the container just picked.
            Abandon = false;
            return;
        }
        base.OnAbandon();
    }

    private bool TryPickStorage()
    {
        moving = false;
        PreferredContainer = null;
        ContainerSlot? storage = null;
        for (int i = 0; i < MaxPathSearches && storage == null; i++)
        {
            if (Destinations.FindStorageAnywhere(item, character, exclude: tried) is not ContainerSlot found) { break; }
            tried.Add(found.Item);
            // Vanilla gives up on the item, not on the container, when the way there is blocked.
            if (IsReachable(found.Item)) { storage = found; }
            else { LootTrace.Log(character, $"no way to {found.Item.Prefab.Identifier} ({found.Item.ID})"); }
        }
        if (storage == null)
        {
            LootTrace.Log(character, $"no room anywhere for loose {item.Prefab.Identifier} ({item.ID})");
            return false;
        }
        PreferredContainer = storage.Container;
        LootTrace.Log(character, $"no proper storage for loose {item.Prefab.Identifier} ({item.ID}), using {storage.Item.Prefab.Identifier} ({storage.Item.ID})");
        return true;
    }

    /// <summary>Vanilla's check in HumanAIController.FindSuitableContainer.</summary>
    private bool IsReachable(Item container)
    {
        if (character.AIController is not HumanAIController ai) { return false; }
        return !ai.PathSteering.PathFinder.FindPath(character.SimPosition, Submarine.GetRelativeSimPosition(character, container),
            character.Submarine, $"{nameof(AIObjectiveStoreLooseItem)} ({character.DisplayName})",
            nodeFilter: static node => node.Waypoint.CurrentHull != null, startHull: character.CurrentHull).Unreachable;
    }

    public override void Reset()
    {
        base.Reset();
        PreferredContainer = null;
        tried.Clear();
        moving = false;
        carried = false;
    }
}
