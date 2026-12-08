using Barotrauma;
using Barotrauma.Items.Components;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Core;

/// <summary>
/// The mod's step machine (plan, decision D7): carry one item into one container or container slot, optionally taking
/// out what it replaces first.
/// </summary>
/// <remarks>
/// <para>
/// It works out its step from the world on every update instead of remembering phases, so resets, interruptions and
/// the loop recreating it are harmless:
/// </para>
/// <list type="number">
/// <item>The item is in place: done.</item>
/// <item>The bot holds it: walk to the destination (re-planned if it can't take the item anymore), take out what it
/// replaces, put it in.</item>
/// <item>Otherwise: walk to the item and take it.</item>
/// </list>
/// <para>
/// Reused from vanilla: walking (<see cref="AIObjectiveGoTo"/>, set up like <c>AIObjectiveGetItem</c> does) and its
/// take-item helper (<see cref="AIController.TakeItem"/>, never wearing the item). Not used: vanilla's item search,
/// contain and put-away objectives, which caused the item juggling in testing. The item is never dropped on purpose:
/// if no destination is left, vanilla's put-away gets it as a last resort.
/// </para>
/// </remarks>
public sealed class AIObjectiveDeliver : AIObjective
{
    public override Identifier Identifier { get; set; } = "bloat_crewexpanded_deliver".ToIdentifier();
    protected override bool RequireOneHandAvailable => true;
    /// <summary>The restock order may run while the bot stands in a friendly outpost (plan Q10).</summary>
    protected override bool AllowInFriendlySubs => true;

    /// <summary>How often a new destination may be picked before handing the item to vanilla's put-away.</summary>
    private const int MaxReplans = 3;

    private readonly Func<Item?>? chooseItem;
    private readonly HashSet<Item> failedDestinations = new();
    private AIObjectiveGoTo? goTo;
    private ISpatialEntity? goToTarget;
    private int replans;
    /// <summary>The destination is a target the calling loop has reserved, so no space claim is needed.</summary>
    private bool destinationReservedByCaller;

    /// <summary>The item to deliver; chosen on the first update when created with a chooser.</summary>
    public Item? Item { get; private set; }

    public ContainerSlot? Destination { get; private set; }

    /// <summary>Items in the destination that are taken out before the item goes in (e.g. the old tank).</summary>
    public Func<Item, bool>? Replace { get; init; }

    /// <summary>
    /// Where else the item can go when the destination can't take it anymore. The second argument lists the
    /// containers that already failed for this delivery; they must not be returned again.
    /// </summary>
    public Func<Item, IReadOnlyCollection<Item>, ContainerSlot?>? FindNewDestination { get; init; }

    /// <summary>
    /// Never hand the item to vanilla's put-away, which may pick any container or drop it: with no destination left the
    /// bot keeps it in its pockets (Sort Storage's strict upgrades, docs/SORT_STORAGE.md 3.4).
    /// </summary>
    public bool KeepIfUndelivered { get; init; }

    /// <summary>Whether walking may fetch diving gear for flooded rooms (vanilla Load Items allows it under an order).</summary>
    public bool AllowFindDivingGear { get; init; }

    /// <summary>
    /// Loot Bodies (docs/LOOT_BODIES.md L8): the item may be fetched from a character's inventory while this returns
    /// <c>true</c> for it. Without it a delivery never takes anything from a character.
    /// </summary>
    public Func<Item, bool>? MayTakeFromBody { get; init; }

    /// <summary>
    /// An item that fits neither the hands nor a pocket (a diving suit, a bag) may be worn to carry it, if the bot's
    /// slot for it is free (docs/LOOT_BODIES.md LQ4). Nothing the bot wears is ever swapped out for it.
    /// </summary>
    public bool MayWearToCarry { get; init; }

    /// <summary>What was taken out of the destination to make room (see <see cref="Replace"/>).</summary>
    public List<Item> RemovedItems { get; } = new();

    /// <summary>The item was handed to vanilla's put-away instead of reaching a destination.</summary>
    public bool HandedOff { get; private set; }

    /// <summary>Why the objective gave up, for traces; empty while it hasn't.</summary>
    public string AbandonReason { get; private set; } = "";

    private void GiveUp(string reason)
    {
        AbandonReason = reason;
        Abandon = true;
    }

    /// <summary>The bot holds the item; the caller must keep this objective alive until it's put somewhere.</summary>
    public bool IsCarrying => Item != null && !IsCompleted && !Abandon && character.HasItem(Item);

    public AIObjectiveDeliver(Character character, AIObjectiveManager objectiveManager, float priorityModifier,
        Func<Item?> chooseItem, ContainerSlot destination, bool destinationReservedByCaller)
        : base(character, objectiveManager, priorityModifier)
    {
        // A failed walk re-plans (see WalkTo) instead of giving up the item.
        AbandonWhenCannotCompleteSubObjectives = false;
        this.chooseItem = chooseItem;
        Destination = destination;
        this.destinationReservedByCaller = destinationReservedByCaller;
    }

    public AIObjectiveDeliver(Character character, AIObjectiveManager objectiveManager, float priorityModifier,
        Item item, ContainerSlot destination)
        : base(character, objectiveManager, priorityModifier)
    {
        AbandonWhenCannotCompleteSubObjectives = false;
        Item = item;
        Destination = destination;
    }

    protected override bool CheckObjectiveState() => IsCompleted;

    public override void Update(float deltaTime)
    {
        base.Update(deltaTime);
        // Act doesn't run while walking (vanilla only acts once the subobjectives are done), so keep the claims
        // alive here; they'd expire on any walk longer than a few seconds otherwise. Only while this walk is what the
        // bot is actually doing: Update also runs for objectives a bot has been pulled away from (an order, a fire),
        // and their claims must run out.
        if (goTo == null || Item == null || IsCompleted || Abandon) { return; }
        if (!IsInActiveChain()) { return; }
        TargetReservations.TryReserve(Item, character);
        if (Destination != null && !destinationReservedByCaller && character.HasItem(Item))
        {
            TargetReservations.TryClaimSpace(Destination.Item, character, Math.Max(Destination.FreeSlotsFor(Item), 1));
        }
    }

    protected override void Act(float deltaTime)
    {
        if (character.AIController is not HumanAIController ai)
        {
            GiveUp("not a human bot");
            return;
        }
        Item ??= chooseItem?.Invoke();
        if (Item == null || Item.Removed)
        {
            GiveUp("item gone");
            return;
        }
        if (Destination != null && Destination.Contains(Item))
        {
            Complete();
            return;
        }

        if (character.HasItem(Item))
        {
            Deliver(ai, Item);
        }
        else
        {
            Fetch(ai, Item);
        }
    }

    /// <summary>Whether this objective is part of what the bot is doing right now (its current objective chain).</summary>
    private bool IsInActiveChain()
    {
        for (AIObjective? current = objectiveManager.CurrentObjective; current != null; current = current.CurrentSubObjective)
        {
            if (current == this) { return true; }
        }
        return false;
    }

    /// <summary>Walk to the item and take it.</summary>
    private void Fetch(HumanAIController ai, Item item)
    {
        // Someone else has it (only a body may be looted, and only when allowed), or another bot is fetching it.
        Character? body = item.GetRootInventoryOwner() as Character;
        if (body != null && (MayTakeFromBody == null || !MayTakeFromBody(item)))
        {
            GiveUp("may not take it from the body");
            return;
        }
        if (!TargetReservations.TryReserve(item, character))
        {
            GiveUp("reserved by someone else");
            return;
        }
        if (body != null)
        {
            if (!IsInReach(body))
            {
                WalkTo(BodyTarget(body), onFail: () => GiveUp("cannot reach the body"));
                return;
            }
        }
        else
        {
            Item source = item.GetRootInventoryOwner() as Item ?? item;
            if (!character.CanInteractWith(source, checkLinked: false))
            {
                WalkTo(source, onFail: () => GiveUp("cannot reach the item"));
                return;
            }
        }
        StopWalking();
        // Into the hands first, like vanilla's item fetching; any free slot if the hands are busy.
        // Never drop what the bot already holds (e.g. an old tank waiting to be put away).
        if (!ai.TakeItem(item, character.Inventory, equip: true, wear: false, dropOtherIfCannotMove: false, storeUnequipped: true)
            && !ai.TakeItem(item, character.Inventory, equip: false, wear: false, dropOtherIfCannotMove: false)
            && !(MayWearToCarry && TryWear(ai, item)))
        {
            GiveUp("cannot take it");
        }
    }

    /// <summary>
    /// Within reach of a body. Not vanilla's <c>CanInteractWith(Character)</c>: that refuses disabled characters, and a
    /// server disables every body no player is near (Character.UpdateAll), even one lying in our sub.
    /// </summary>
    private bool IsInReach(Character body)
    {
        float reachSquared = Character.MaxCharacterInteractionDistance * Character.MaxCharacterInteractionDistance;
        bool near = Vector2.DistanceSquared(character.WorldPosition, body.WorldPosition) <= reachSquared
            || Vector2.DistanceSquared(character.WorldPosition, body.AnimController.MainLimb.WorldPosition) <= reachSquared;
        return near && (character.CurrentHull == body.CurrentHull || character.CanSeeTarget(body));
    }

    private OrderTarget? bodyTarget;
    private Character? bodyTargetOf;

    /// <summary>
    /// Where to walk to reach a body: its spot, not the character. Walking "to a character" only ends once vanilla
    /// lets the bot interact with it, which it never does with a disabled body (see <see cref="IsInReach"/>).
    /// </summary>
    private ISpatialEntity BodyTarget(Character body)
    {
        if (bodyTarget == null || bodyTargetOf != body || Vector2.DistanceSquared(bodyTarget.WorldPosition, body.WorldPosition) > 100.0f * 100.0f)
        {
            // A world position: OrderTarget makes it relative to the hull's sub itself.
            bodyTarget = new OrderTarget(body.WorldPosition, body.CurrentHull);
            bodyTargetOf = body;
        }
        return bodyTarget;
    }

    /// <summary>Wears the item if every slot it needs is free (see <see cref="MayWearToCarry"/>).</summary>
    private bool TryWear(HumanAIController ai, Item item)
    {
        if (item.GetComponent<Wearable>() is not Wearable wearable) { return false; }
        CharacterInventory inventory = character.Inventory;
        foreach (InvSlotType slots in wearable.AllowedSlots)
        {
            if (slots.HasFlag(InvSlotType.Any)) { continue; }
            bool free = true;
            for (int i = 0; i < inventory.Capacity; i++)
            {
                if (slots.HasFlag(inventory.SlotTypes[i]) && inventory.SlotTypes[i] != InvSlotType.None && inventory.GetItemAt(i) != null)
                {
                    free = false;
                    break;
                }
            }
            if (free) { return ai.TakeItem(item, inventory, equip: true, wear: true, dropOtherIfCannotMove: false); }
        }
        return false;
    }

    /// <summary>Walk to the destination, take out what the item replaces, put it in.</summary>
    private void Deliver(HumanAIController ai, Item item)
    {
        TargetReservations.TryReserve(item, character);
        if (!EnsureDestination(ai, item) || Destination is not ContainerSlot destination) { return; }

        Item target = destination.Item;
        if (!character.CanInteractWith(target, checkLinked: false))
        {
            WalkTo(target.RootContainer ?? target, onFail: () => DropDestination(target));
            return;
        }
        StopWalking();

        if (Replace != null)
        {
            foreach (Item old in destination.GetContents().Where(old => old != item && Replace(old)).ToList())
            {
                // Into the bot's inventory; only if that's full does it end up at the bot's feet.
                if (!ai.TakeItem(old, character.Inventory, equip: false, wear: false, dropOtherIfCannotMove: false)) { old.Drop(character); }
                if (!RemovedItems.Contains(old)) { RemovedItems.Add(old); }
            }
        }
        if (destination.TryPut(item, character))
        {
            Complete();
        }
        else
        {
            DropDestination(target);
        }
    }

    /// <summary>Keeps a usable destination with a claimed slot. Returns <c>false</c> while there is none.</summary>
    private bool EnsureDestination(HumanAIController ai, Item item)
    {
        if (Destination is ContainerSlot current && IsUsable(current, item)
            && (destinationReservedByCaller || TargetReservations.TryClaimSpace(current.Item, character, Math.Max(current.FreeSlotsFor(item), 1))))
        {
            return true;
        }

        Item? previous = Destination?.Item;
        if (previous != null) { DropDestination(previous); }
        ContainerSlot? next = replans < MaxReplans ? FindNewDestination?.Invoke(item, failedDestinations) : null;
        replans++;
        if (next == null || failedDestinations.Contains(next.Item))
        {
            HandOff(ai, item);
            return false;
        }
        Destination = next;
        destinationReservedByCaller = false;
        return TargetReservations.TryClaimSpace(next.Item, character, Math.Max(next.FreeSlotsFor(item), 1));
    }

    private bool IsUsable(ContainerSlot destination, Item item)
    {
        Item target = destination.Item;
        if (target.Removed || failedDestinations.Contains(target)) { return false; }
        // Never into a character's inventory (plan rule 3), e.g. a device someone picked up meanwhile.
        if (ItemQueries.IsHeldByCharacter(target) || !target.HasAccess(character)) { return false; }
        if (!destination.Accepts(item)) { return false; }
        return destination.CanPutNow(item) || (Replace != null && destination.GetContents().Any(Replace));
    }

    private void DropDestination(Item target)
    {
        failedDestinations.Add(target);
        TargetReservations.ReleaseSpace(target, character);
        StopWalking();
        Destination = null;
    }

    /// <summary>Last resort: vanilla's put-away. Better than leaving the item in the bot's hands.</summary>
    private void HandOff(HumanAIController ai, Item item)
    {
        if (KeepIfUndelivered) { KeepInPockets(item); }
        else { ai.StoreItem(item); }
        HandedOff = true;
        Complete();
    }

    /// <summary>Moves the item from the bot's hands into a free pocket if there is one; never drops it.</summary>
    private void KeepInPockets(Item item)
    {
        if (!character.HeldItems.Contains(item)) { return; }
        character.Inventory.TryPutItem(item, character, [InvSlotType.Any]);
    }

    private void WalkTo(ISpatialEntity target, Action onFail)
    {
        if (goTo != null && goToTarget != target) { StopWalking(); }
        goToTarget = target;
        TryAddSubObjective(ref goTo,
            constructor: () => new AIObjectiveGoTo(target, character, objectiveManager, repeat: false,
                getDivingGearIfNeeded: AllowFindDivingGear, minimumCloseEnoughDistance: AIObjectiveGetItem.DefaultReach)
            {
                SpeakIfFails = false,
                endNodeFilter = AIObjectiveGetItem.CreateEndNodeFilter(target),
                AbortCondition = _ => Item == null || Item.Removed,
            },
            onCompleted: StopWalking,
            onAbandon: () =>
            {
                StopWalking();
                onFail();
            });
    }

    private void StopWalking()
    {
        if (goTo != null) { RemoveSubObjective(ref goTo); }
        goTo = null;
        goToTarget = null;
    }

    private void Complete()
    {
        IsCompleted = true;
        ReleaseClaims();
    }

    private void ReleaseClaims()
    {
        if (Item != null) { TargetReservations.Release(Item, character); }
        if (Destination != null && !destinationReservedByCaller) { TargetReservations.ReleaseSpace(Destination.Item, character); }
    }

    protected override void OnAbandon()
    {
        base.OnAbandon();
        // Don't leave the item in the bot's hands.
        if (Item != null && !Item.Removed && character.HasItem(Item) && character.AIController is HumanAIController ai)
        {
            if (KeepIfUndelivered) { KeepInPockets(Item); }
            else { ai.StoreItem(Item); }
        }
        ReleaseClaims();
    }

    public override void Reset()
    {
        base.Reset();
        goTo = null;
        goToTarget = null;
    }
}
