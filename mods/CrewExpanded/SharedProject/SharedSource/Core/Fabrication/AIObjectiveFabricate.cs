using Barotrauma;
using Barotrauma.Items.Components;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Core.Fabrication;

/// <summary>
/// One fabrication job (docs/RECYCLE.md 4.2, R8): bring the chosen ingredients into a fabricator's input, start it as
/// the player's button does (<see cref="FabricatorAccess"/>), wait next to it, and carry what it made to where the
/// caller says (storage by default).
/// </summary>
/// <remarks>
/// <para>Works out its step from the world whenever it has none:</para>
/// <list type="number">
/// <item><b>Store</b> what it took out of the input to make room (a player's leftovers).</item>
/// <item><b>Gather</b>: each ingredient not yet in the input is delivered there (<see cref="AIObjectiveDeliver"/>). If
/// the input has no free slot, something that isn't part of the job is taken out first.</item>
/// <item><b>Start</b> once everything is in, standing at the fabricator, never while someone else has it open (4.3).</item>
/// <item><b>Wait</b> next to it while it runs.</item>
/// <item><b>Collect</b>: what appeared in the output is delivered to <see cref="ChooseDestination"/>.</item>
/// </list>
/// <para>
/// The ingredients and the fabricator are claimed for the bot (<see cref="TargetReservations"/>) while it works on the
/// job. A job that can't go on (an ingredient gone, the fabricator gone or cancelled) is abandoned with
/// <see cref="Failure"/> set; ingredients already in the input stay there.
/// </para>
/// </remarks>
public sealed class AIObjectiveFabricate : AIObjective
{
    public override Identifier Identifier { get; set; } = "bloat_crewexpanded_fabricate".ToIdentifier();
    protected override bool RequireOneHandAvailable => true;

    public enum FailureReason { None, IngredientLost, FabricatorLost, CantStart, Unsupported, Cancelled }

    /// <summary>How long the output may take to appear after the fabricator stops (it's spawn-queued).</summary>
    private const double OutputWaitSeconds = 3.0;
    /// <summary>How long after starting the fabricator must still run (it cancels on its next update if it can't).</summary>
    private const double StartCheckSeconds = 0.5;

    public Fabricator Fabricator { get; }
    public FabricationRecipe Recipe { get; }
    public IReadOnlyList<Item> Ingredients => ingredients;

    /// <summary>Where an output item goes; <c>null</c> means storage.</summary>
    public Func<Item, ContainerSlot?>? ChooseDestination { get; init; }

    /// <summary>Optional trace of the job's steps.</summary>
    public Action<string>? Log { get; init; }

    public FailureReason Failure { get; private set; }

    /// <summary>The fabricator is waiting for someone else to close it.</summary>
    public Character? WaitingFor { get; private set; }

    /// <summary>Whether the fabricator has been started for this job.</summary>
    public bool Started { get; private set; }

    /// <summary>What the fabricator made, once found in its output.</summary>
    public IReadOnlyList<Item> Output => output;

    private readonly List<Item> ingredients;
    private readonly List<Item> output = new();
    /// <summary>Output that was delivered, handed to vanilla's put-away or left where it is: never picked again.</summary>
    private readonly HashSet<Item> handled = new();
    private readonly List<Item> toStore = new();
    private HashSet<Item>? outputBefore;
    private double startedAt;
    private double stoppedAt = double.NaN;
    private bool madeSomething;

    private AIObjectiveDeliver? deliver;
    private AIObjectiveGoTo? walk;
    private ISpatialEntity? walkTarget;
    private bool waitingForRun;

    public AIObjectiveFabricate(Character character, AIObjectiveManager objectiveManager, float priorityModifier,
        Fabricator fabricator, FabricationRecipe recipe, IEnumerable<Item> ingredients)
        : base(character, objectiveManager, priorityModifier)
    {
        Fabricator = fabricator;
        Recipe = recipe;
        this.ingredients = ingredients.ToList();
        // Failed steps are handled in their callbacks.
        AbandonWhenCannotCompleteSubObjectives = false;
    }

    protected override bool CheckObjectiveState() => IsCompleted;

    public override void Update(float deltaTime)
    {
        base.Update(deltaTime);
        if (IsCompleted || Abandon || !IsInActiveChain()) { return; }
        // Act doesn't run while a step is under way, so the claims are refreshed here, only while the bot works on it.
        TargetReservations.TryReserve(Fabricator.Item, character);
        if (!Started)
        {
            foreach (Item item in ingredients) { TargetReservations.TryReserve(item, character); }
        }
        foreach (Item item in output.Where(item => !handled.Contains(item))) { TargetReservations.TryReserve(item, character); }
    }

    protected override void Act(float deltaTime)
    {
        if (character.AIController is not HumanAIController ai) { return; }
        if (deliver != null && !SubObjectives.Contains(deliver)) { deliver = null; }
        if (walk != null && !SubObjectives.Contains(walk)) { walk = null; }
        if (deliver != null) { return; }
        toStore.RemoveAll(item => item.Removed || !character.HasItem(item));

        if (Fabricator.Item.Removed)
        {
            Fail(FailureReason.FabricatorLost);
            return;
        }
        if (toStore.FirstOrDefault() is Item leftover)
        {
            Deliver(leftover, Destinations.FindStorage(leftover, character), onDone: () => toStore.Remove(leftover));
            return;
        }
        if (!Started)
        {
            Gather(ai);
        }
        else
        {
            Finish();
        }
    }

    // ---- Before the start ----

    private void Gather(HumanAIController ai)
    {
        ItemInventory input = Fabricator.InputContainer.Inventory;
        if (ingredients.FirstOrDefault(item => item.Removed || TargetReservations.IsReservedByOther(item, character)
            || (item.GetRootInventoryOwner() is Character holder && holder != character)) is Item lost)
        {
            Log?.Invoke($"{lost.Name} ({lost.ID}) is gone or taken");
            Fail(FailureReason.IngredientLost);
            return;
        }
        List<Item> pending = ingredients.Where(item => item.ParentInventory != input).ToList();
        // Picks up every ingredient first, nearest first, so the fabricator is loaded in one trip.
        if (pending.Where(item => !character.HasItem(item))
            .OrderBy(item => Vector2.DistanceSquared((item.RootContainer ?? item).WorldPosition, character.WorldPosition))
            .FirstOrDefault() is Item next)
        {
            if (PickUp(ai, next)) { return; }
            if (!pending.Any(item => character.HasItem(item)))
            {
                // No free pocket or hand for even one: one item at a time, carried in the hands.
                Log?.Invoke($"bringing {next.Name} ({next.ID}) to {Describe(Fabricator)}");
                Deliver(next, new ContainerSlot(Fabricator.InputContainer, null), onDone: null, reservedByCaller: true);
                return;
            }
        }
        if (pending.Count > 0)
        {
            if (!AtFabricator() || WaitForUser()) { return; }
            foreach (Item item in pending.Where(item => character.HasItem(item)))
            {
                if (!input.CanBePut(item))
                {
                    MakeRoom(ai, input);
                    return;
                }
                if (!input.TryPutItem(item, character))
                {
                    Log?.Invoke($"couldn't put {item.Name} ({item.ID}) into {Describe(Fabricator)}");
                    Fail(FailureReason.CantStart);
                    return;
                }
                Log?.Invoke($"put {item.Name} ({item.ID}) into {Describe(Fabricator)}");
            }
            return;
        }
        if (!AtFabricator() || WaitForUser()) { return; }
        if (Fabricator.IsActive)
        {
            if (!waitingForRun) { Log?.Invoke($"waiting: {Describe(Fabricator)} is running something else"); }
            waitingForRun = true;
            return;
        }
        waitingForRun = false;
        if (!FabricatorAccess.IsAvailable)
        {
            Fail(FailureReason.Unsupported);
            return;
        }
        if (!Recipes.OutputHasRoom(Fabricator, Recipe))
        {
            Log?.Invoke($"no room in the output of {Describe(Fabricator)}");
            Fail(FailureReason.CantStart);
            return;
        }
        outputBefore = Fabricator.OutputContainer.Inventory.AllItems.ToHashSet();
        if (!FabricatorAccess.TryStart(Fabricator, Recipe, character))
        {
            Log?.Invoke($"couldn't start {Recipe.TargetItem.Identifier} on {Describe(Fabricator)}");
            Fail(FabricatorAccess.IsAvailable ? FailureReason.CantStart : FailureReason.Unsupported);
            return;
        }
        Started = true;
        startedAt = Timing.TotalTime;
        Log?.Invoke($"started {Recipe.TargetItem.Identifier} on {Describe(Fabricator)}");
    }

    /// <summary>
    /// Whether someone else has the fabricator's screen open: then the bot neither loads nor starts it (plan 4.3), and
    /// goes on once they leave.
    /// </summary>
    private bool WaitForUser()
    {
        Character? usedBy = Recipes.UsedByOther(Fabricator, character);
        if (usedBy != WaitingFor && usedBy != null) { Log?.Invoke($"waiting: {usedBy.Name} is using {Describe(Fabricator)}"); }
        WaitingFor = usedBy;
        return WaitingFor != null;
    }

    /// <summary>
    /// Walks to an ingredient and takes it into a free pocket, or else a free hand; never puts down what the bot holds.
    /// Returns <c>false</c> when there's no room for it, so the bot goes on with what it has.
    /// </summary>
    private bool PickUp(HumanAIController ai, Item item)
    {
        ISpatialEntity source = item.GetRootInventoryOwner() as ISpatialEntity ?? item;
        if (!character.CanInteractWith(item.RootContainer ?? item, checkLinked: false))
        {
            WalkTo(source, onFail: () =>
            {
                Log?.Invoke($"can't reach {item.Name} ({item.ID})");
                Fail(FailureReason.IngredientLost);
            });
            return true;
        }
        StopWalking();
        if (ai.TakeItem(item, character.Inventory, equip: false, wear: false, dropOtherIfCannotMove: false))
        {
            Log?.Invoke($"picked up {item.Name} ({item.ID})");
            return true;
        }
        foreach (InvSlotType slots in item.GetComponent<Pickable>()?.AllowedSlots ?? [])
        {
            if (!slots.HasFlag(InvSlotType.RightHand) && !slots.HasFlag(InvSlotType.LeftHand)) { continue; }
            if (character.Inventory.TryPutItem(item, character, [slots & (InvSlotType.RightHand | InvSlotType.LeftHand)]))
            {
                Log?.Invoke($"picked up {item.Name} ({item.ID}) in hand");
                return true;
            }
        }
        return false;
    }

    /// <summary>Takes something that isn't part of the job out of the input, to be stored.</summary>
    private void MakeRoom(HumanAIController ai, ItemInventory input)
    {
        if (!AtFabricator()) { return; }
        Item? other = input.AllItems.FirstOrDefault(item => !ingredients.Contains(item));
        if (other == null || !ai.TakeItem(other, character.Inventory, equip: false, wear: false, dropOtherIfCannotMove: false))
        {
            Log?.Invoke($"no room in the input of {Describe(Fabricator)}");
            Fail(FailureReason.CantStart);
            return;
        }
        Log?.Invoke($"took {other.Name} ({other.ID}) out of {Describe(Fabricator)} to make room");
        toStore.Add(other);
    }

    // ---- After the start ----

    private void Finish()
    {
        if (Fabricator.IsActive)
        {
            stoppedAt = double.NaN;
            AtFabricator();
            return;
        }
        if (double.IsNaN(stoppedAt)) { stoppedAt = Timing.TotalTime; }

        ItemInventory outputInventory = Fabricator.OutputContainer.Inventory;
        foreach (Item item in outputInventory.AllItems)
        {
            if (outputBefore != null && outputBefore.Contains(item)) { continue; }
            if (item.Prefab != Recipe.TargetItem || output.Contains(item)) { continue; }
            output.Add(item);
            madeSomething = true;
            Log?.Invoke($"{Describe(Fabricator)} made {item.Name} ({item.ID})");
        }
        if (output.FirstOrDefault(item => !handled.Contains(item) && !item.Removed && item.ParentInventory == outputInventory) is Item made)
        {
            ContainerSlot? destination = ChooseDestination?.Invoke(made) ?? Destinations.FindStorage(made, character);
            if (destination != null)
            {
                Deliver(made, destination, onDone: () => handled.Add(made));
                return;
            }
            // No plain storage takes it (e.g. an oxygenite tank prefers tank shelves): vanilla's put-away knows the
            // containers an item prefers. It needs the item in hand.
            if (!AtFabricator()) { return; }
            handled.Add(made);
            if (character.AIController is HumanAIController ai
                && ai.TakeItem(made, character.Inventory, equip: false, wear: false, dropOtherIfCannotMove: false))
            {
                Log?.Invoke($"no storage for {made.Name} ({made.ID}), handing it to vanilla's put-away");
                ai.StoreItem(made);
            }
            else
            {
                Log?.Invoke($"no storage for {made.Name} ({made.ID}), left in {Describe(Fabricator)}");
            }
            return;
        }
        if (madeSomething)
        {
            // Everything made has been carried off (or taken by someone).
            IsCompleted = true;
            return;
        }
        if (Timing.TotalTime - stoppedAt < OutputWaitSeconds) { return; }
        // Stopped without output: cancelled (an ingredient taken, a player's button), or it never really started.
        Log?.Invoke(Timing.TotalTime - startedAt < StartCheckSeconds + OutputWaitSeconds
            ? $"{Describe(Fabricator)} stopped right after the start"
            : $"{Describe(Fabricator)} stopped without making anything");
        Fail(FailureReason.Cancelled);
    }

    // ---- Steps ----

    private void Deliver(Item item, ContainerSlot? destination, Action? onDone, bool reservedByCaller = false)
    {
        if (destination == null)
        {
            // Nowhere with room: vanilla's put-away is still better than leaving it.
            if (character.AIController is HumanAIController ai && character.HasItem(item)) { ai.StoreItem(item); }
            onDone?.Invoke();
            return;
        }
        StopWalking();
        TryAddSubObjective(ref deliver,
            constructor: () => new AIObjectiveDeliver(character, objectiveManager, PriorityModifier, () => item, destination, reservedByCaller)
            {
                FindNewDestination = (held, failed) => Destinations.FindStorage(held, character, exclude: failed),
            },
            onCompleted: () =>
            {
                Log?.Invoke($"put {item.Name} ({item.ID}) into {deliver?.Destination?.Item.Name ?? "storage"}");
                RemoveSubObjective(ref deliver);
                onDone?.Invoke();
            },
            onAbandon: () =>
            {
                RemoveSubObjective(ref deliver);
                // Output: the delivery handed it to vanilla's put-away itself (onDone marks it handled).
                onDone?.Invoke();
                if (!Started && ingredients.Contains(item))
                {
                    Log?.Invoke($"couldn't bring {item.Name} ({item.ID})");
                    Fail(FailureReason.IngredientLost);
                }
            });
    }

    /// <summary>Walks to the fabricator; <c>true</c> once the bot can work it.</summary>
    private bool AtFabricator()
    {
        Item target = Fabricator.Item;
        if (character.CanInteractWith(target, checkLinked: false))
        {
            StopWalking();
            return true;
        }
        WalkTo(target, onFail: () =>
        {
            Log?.Invoke($"can't reach {Describe(Fabricator)}");
            Fail(FailureReason.FabricatorLost);
        });
        return false;
    }

    private void WalkTo(ISpatialEntity target, Action onFail)
    {
        if (walk != null && walkTarget != target) { StopWalking(); }
        walkTarget = target;
        TryAddSubObjective(ref walk,
            constructor: () => new AIObjectiveGoTo(target, character, objectiveManager, repeat: false,
                minimumCloseEnoughDistance: AIObjectiveGetItem.DefaultReach)
            {
                SpeakIfFails = false,
                endNodeFilter = AIObjectiveGetItem.CreateEndNodeFilter(target),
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
        if (walk != null) { RemoveSubObjective(ref walk); }
        walk = null;
        walkTarget = null;
    }

    private void Fail(FailureReason reason)
    {
        Failure = reason;
        ReleaseClaims();
        Abandon = true;
    }

    private void ReleaseClaims()
    {
        TargetReservations.Release(Fabricator.Item, character);
        foreach (Item item in ingredients) { TargetReservations.Release(item, character); }
        foreach (Item item in output) { TargetReservations.Release(item, character); }
    }

    /// <summary>What the bot carries for this job and must not keep: taken-out leftovers and undelivered output.</summary>
    public IEnumerable<Item> CarriedItems()
    {
        IEnumerable<Item> carried = toStore.Concat(output).Concat(ingredients);
        // An output item handed to vanilla's put-away is vanilla's now.
        carried = carried.Where(item => !handled.Contains(item) || !output.Contains(item));
        if (deliver?.Item is Item delivering) { carried = carried.Append(delivering); }
        return carried.Where(item => !item.Removed && character.HasItem(item)).Distinct();
    }

    /// <summary>Drops every step and claim (the order was dismissed or the job is dropped).</summary>
    public void Stop()
    {
        foreach (AIObjective step in SubObjectives.ToList())
        {
            AIObjective removed = step;
            RemoveSubObjective(ref removed);
        }
        deliver = null;
        walk = null;
        ReleaseClaims();
    }

    protected override void OnCompleted()
    {
        base.OnCompleted();
        ReleaseClaims();
    }

    protected override void OnAbandon()
    {
        base.OnAbandon();
        ReleaseClaims();
    }

    public override void Reset()
    {
        base.Reset();
        deliver = null;
        walk = null;
    }

    private bool IsInActiveChain()
    {
        for (AIObjective? current = objectiveManager.CurrentObjective; current != null; current = current.CurrentSubObjective)
        {
            if (current == this) { return true; }
        }
        return false;
    }

    private static string Describe(Fabricator fabricator) => $"{fabricator.Item.Name} ({fabricator.Item.ID})";
}
