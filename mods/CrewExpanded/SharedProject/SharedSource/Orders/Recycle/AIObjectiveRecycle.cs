using Barotrauma;
using Barotrauma.Items.Components;
using CrewExpanded.Core;
using CrewExpanded.Core.Fabrication;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Recycle;

/// <summary>
/// The Recycle order (docs/RECYCLE.md 4.2): find empty items the option covers, refill each with its fabricator recipe
/// (<see cref="AIObjectiveFabricate"/>), and put the result into storage, or a tank back into the tool it came from (R7).
/// </summary>
/// <remarks>
/// <para>One job at a time. Whenever the bot has no job it works out the next step from the world:</para>
/// <list type="number">
/// <item><b>Store</b> what it still carries (a job's leftovers, items taken over from a dismissed order).</item>
/// <item><b>Pick a job</b>: the nearest empty item the option covers, in storage, lying loose or in a stored tool (2.3),
/// with a refill recipe whose other ingredients are aboard (the first such recipe, R3), and the nearest fabricator that
/// runs it and is free (powered, idle, not open on anyone's screen, not claimed by another bot).</item>
/// <item><b>Nothing to do</b>: say why (no empties, what's missing, no fabricator, no power), at most every half
/// minute, and wait.</item>
/// </list>
/// <para>Also every job's idle entry when the idle mode is on (off by default, see <see cref="IsAutonomous"/>). Dismissed, what the bot carries goes to
/// the shared put-away (<see cref="OrderWatcher"/>); what's in a fabricator's input stays there.</para>
/// </remarks>
public sealed class AIObjectiveRecycle : AIObjective, IWatchedOrder
{
    public override Identifier Identifier { get; set; } = RecycleOrder.Identifier;
    protected override bool RequireOneHandAvailable => true;

    /// <summary>Like vanilla's looping orders it never completes on its own; it stays until dismissed.</summary>
    public override bool CanBeCompleted => !Abandon;

    private const double PlanIntervalSeconds = 1.0;
    private const double WorkCheckIntervalSeconds = 1.0;
    /// <summary>How long an empty item or fabricator whose job failed is left alone.</summary>
    private static double IgnoreSeconds => ModSettings.Recycle.RetryDelay.Value;
    private static float SpeechIntervalSeconds => ModSettings.Recycle.SpeechInterval.Value;
    /// <summary>Only this many of the nearest empty items are checked per plan.</summary>
    private const int MaxEmptyCandidates = 10;

    private const string NothingText = "bloat_crewexpanded_recycle_nothing";
    private const string DoneText = "bloat_crewexpanded_recycle_done";
    private const string MissingText = "bloat_crewexpanded_recycle_missing";
    private const string NoFabricatorText = "bloat_crewexpanded_recycle_nofabricator";
    private const string NoPowerText = "bloat_crewexpanded_recycle_nopower";
    private const string BusyText = "bloat_crewexpanded_recycle_busy";
    private const string LastOneText = "bloat_crewexpanded_recycle_lastone";
    private const string KeepLastText = "bloat_crewexpanded_recycle_keeplast";
    private const string UnsupportedText = "bloat_crewexpanded_recycle_unsupported";

    private readonly RecycleKind kind;
    private readonly List<Item> carried = new();
    private readonly Dictionary<Item, double> ignoredUntil = new();
    private readonly Dictionary<Identifier, double> lastSaid = new();

    private AIObjectiveFabricate? fabricate;
    private AIObjectiveDeliver? store;
    private Item? collecting;
    private Job? job;

    private double nextPlanTime;
    private double nextWorkCheckTime;
    private bool hasWork;
    private bool saidWhyIdle;

    /// <summary>A refill under way: the empty item, its recipe, the fabricator, and the tool it came from (R7).</summary>
    private sealed record Job(Item Empty, RefillRecipes.Refill Refill, Fabricator Fabricator, List<Item> Ingredients,
        Item? Tool, ItemContainer? ToolContainer, int ToolSlot, List<string> LastOnes);

    /// <summary>Why the last plan found nothing to do, for what the bot says.</summary>
    private readonly record struct Idle(string TextTag, string? Missing = null, string? ItemName = null);

    /// <param name="neverRuns">An idle entry on a bot that may never recycle, created only to be discarded (see the factory in Plugin).</param>
    public AIObjectiveRecycle(Character character, AIObjectiveManager objectiveManager, Identifier option, float priorityModifier, bool idle = false, bool neverRuns = false)
        : base(character, objectiveManager, priorityModifier)
    {
        kind = RecycleOrder.KindOf(option);
        this.idle = idle;
        // Before any early return: even a discarded order objective may sit in the bot's orders until cleanup.
        ObjectiveTracker.Track(objectiveManager, character);
        if (neverRuns)
        {
            Abandon = true;
            return;
        }
        OrderWatcher.Register(character, this);
        AbandonWhenCannotCompleteSubObjectives = false;
    }

    protected override bool CheckObjectiveState() => false;

    protected override float GetPriority()
    {
        LatchOrder();
        if (!IsAllowed)
        {
            HandleDisallowed();
            return Priority;
        }
        if (IsAutonomous)
        {
            // A job under way (and what it made the bot carry) is finished whatever the settings say now. A new one
            // starts only while the idle mode allows it; idle bots stay silent.
            if (Timing.TotalTime >= nextWorkCheckTime)
            {
                nextWorkCheckTime = Timing.TotalTime + WorkCheckIntervalSeconds;
                hasWork = IsBusy || (RecycleOrder.Idle.MayWork(character) && HasWork(out _));
            }
            Priority = IdleWork.Priority(PriorityModifier, hasWork || IsBusy);
            return Priority;
        }
        if (Timing.TotalTime >= nextWorkCheckTime)
        {
            nextWorkCheckTime = Timing.TotalTime + WorkCheckIntervalSeconds;
            bool had = hasWork;
            hasWork = HasWork(out Idle? idle);
            if (!hasWork && idle is Idle why)
            {
                // "Done" when the work runs out; otherwise the reason, once at the start and whenever it is due again.
                if (had && why.TextTag == NothingText) { Say(DoneText); }
                else if (why.TextTag != NothingText || !saidWhyIdle) { Say(why); }
                saidWhyIdle = true;
            }
        }
        Priority = hasWork ? objectiveManager.GetOrderPriority(this) : 0.0f;
        return Priority;
    }

    /// <summary>
    /// Running as the job's idle entry (off by default; <see cref="RecycleOrder.Idle"/>, docs/SETTINGS.md), not as an
    /// order. Before the idle mode existed Recycle was order-only (R4), because it uses up materials: idle bots never use
    /// the last of an ingredient aboard, whatever the setting for the order says.
    /// </summary>
    private bool IsAutonomous => idle;
    /// <summary>
    /// Built for the job's idle entry (the bot gave itself the order). Only ever turns into an order, never back: a
    /// dismissed order is no longer among the bot's orders, but must not start acting as an idle entry. A player who
    /// orders their own character also gives the order to themselves; that objective becomes an order the first time
    /// it is among the bot's orders (<see cref="LatchOrder"/>).
    /// </summary>
    private bool idle;

    private void LatchOrder()
    {
        if (idle && objectiveManager.IsOrder(this)) { idle = false; }
    }

    /// <summary>The idle entry never takes over a dismissed order's items: the shared put-away stores them.</summary>
    public bool CanAdopt => !IsAutonomous;

    /// <summary>A job or its storing is under way, or the bot still carries what a job made it take.</summary>
    private bool IsBusy => fabricate != null || store != null || carried.Any(item => !item.Removed && character.HasItem(item));

    /// <summary>Set by <see cref="OnDismissed"/>; the objective is inert from then on.</summary>
    private bool dismissed;

    protected override void Act(float deltaTime)
    {
        // Dismissed, but vanilla keeps running its current objective until it sorts again: do nothing more, or what
        // this objective picked up now would belong to nobody (OrderWatcher already has what it carried).
        if (dismissed) { return; }
        if (character.AIController is not HumanAIController ai) { return; }
        if (store != null && !SubObjectives.Contains(store)) { store = null; }
        if (fabricate != null && !SubObjectives.Contains(fabricate)) { EndJob(); }
        carried.RemoveAll(item => item.Removed || !character.HasItem(item));

        if (fabricate != null || store != null) { return; }
        if (carried.FirstOrDefault() is Item held)
        {
            Store(ai, held);
            return;
        }
        if (Timing.TotalTime < nextPlanTime) { return; }
        nextPlanTime = Timing.TotalTime + PlanIntervalSeconds;
        // Nothing under way: an idle bot only starts something new while the idle mode allows it.
        if (IsAutonomous && !RecycleOrder.Idle.MayWork(character)) { return; }
        if (FindOutputToCollect() is Item output)
        {
            CollectOutput(output);
            return;
        }
        if (FindJob(out _) is Job next) { StartJob(next); }
    }

    public override void Update(float deltaTime)
    {
        base.Update(deltaTime);
        // Claims run out after a few seconds; Act doesn't run while a step does, so they're refreshed here.
        if (collecting != null && store != null) { TargetReservations.TryReserve(collecting, character); }
    }

    // ---- Planning ----

    private bool HasWork(out Idle? idle)
    {
        idle = null;
        if (fabricate != null || store != null || carried.Any(item => !item.Removed && character.HasItem(item))) { return true; }
        if (FindOutputToCollect() != null) { return true; }
        return FindJob(out idle) != null;
    }

    /// <summary>The next job (see the class remarks), or <c>null</c> with the reason in <paramref name="idle"/>.</summary>
    private Job? FindJob(out Idle? idle)
    {
        idle = null;
        if (!FabricatorAccess.IsAvailable)
        {
            idle = new Idle(UnsupportedText);
            return null;
        }
        List<Item> empties = EmptyCandidates();
        if (empties.Count == 0)
        {
            idle = new Idle(NothingText);
            return null;
        }
        List<Fabricator> fabricators = Recipes.FindFabricators(character)
            .Where(fabricator => !IsIgnored(fabricator.Item))
            .ToList();
        if (fabricators.Count == 0)
        {
            idle = new Idle(NoFabricatorText);
            return null;
        }

        Idle? firstProblem = null;
        foreach (Item empty in empties)
        {
            foreach (RefillRecipes.Refill refill in RefillRecipes.For(empty.Prefab))
            {
                if (!refill.Empty.IsConditionSuitable(empty.ConditionPercentage)) { continue; }
                Job? found = FindJobFor(empty, refill, fabricators, ref firstProblem);
                if (found != null) { return found; }
            }
        }
        idle = firstProblem ?? new Idle(NoFabricatorText);
        return null;
    }

    /// <summary>A fabricator that runs <paramref name="refill"/> and the ingredients for it, nearest to the empty item first.</summary>
    private Job? FindJobFor(Item empty, RefillRecipes.Refill refill, List<Fabricator> fabricators, ref Idle? firstProblem)
    {
        FabricationRecipe recipe = refill.Recipe;
        foreach (Fabricator fabricator in fabricators
            .Where(fabricator => Recipes.CanRun(fabricator, recipe, character))
            .OrderBy(fabricator => Vector2.DistanceSquared(fabricator.Item.WorldPosition, (empty.RootContainer ?? empty).WorldPosition)))
        {
            Recipes.FabricatorProblem problem = Recipes.CheckFree(fabricator, character);
            if (problem != Recipes.FabricatorProblem.None)
            {
                // Mid-job waits (a player at the screen) are the fabricate step's; here a busy fabricator is just skipped.
                if (firstProblem == null || firstProblem.Value.TextTag == NoFabricatorText)
                {
                    firstProblem = new Idle(problem == Recipes.FabricatorProblem.NoPower ? NoPowerText : BusyText);
                }
                RecycleTrace.Log(character, $"{Describe(fabricator.Item)} can't be used now: {problem}");
                continue;
            }
            if (!Recipes.OutputHasRoom(fabricator, recipe))
            {
                RecycleTrace.Log(character, $"no room in the output of {Describe(fabricator.Item)}");
                firstProblem ??= new Idle(BusyText);
                continue;
            }
            List<Item> candidates = Recipes.IngredientCandidates(recipe, fabricator, character)
                .Where(item => item != empty && !IsIgnored(item))
                .ToList();
            List<Item>? ingredients = Recipes.PickIngredients(recipe, candidates, [refill.Empty], [empty], out var missing);
            if (ingredients == null)
            {
                string names = string.Join(", ", missing.Select(Recipes.Describe));
                RecycleTrace.Log(character, $"missing for {empty.Name} ({empty.ID}): {names}");
                if (firstProblem == null || firstProblem.Value.TextTag is NoFabricatorText or BusyText or NoPowerText)
                {
                    firstProblem = new Idle(MissingText, names, empty.Name);
                }
                // The ingredients are the same for every fabricator.
                return null;
            }
            List<string> lastOnes = LastOnes(recipe, ingredients, candidates);
            if (lastOnes.Count > 0 && (IsAutonomous || !ModSettings.Recycle.UseLastIngredient.Value))
            {
                // The players keep the last of an ingredient aboard: this refill waits until there's more.
                string names = string.Join(", ", lastOnes);
                RecycleTrace.Log(character, $"keeping the last {names} aboard, skipping {empty.Name} ({empty.ID})");
                if (firstProblem == null || firstProblem.Value.TextTag is NoFabricatorText or BusyText or NoPowerText)
                {
                    firstProblem = new Idle(KeepLastText, ItemName: names);
                }
                // The ingredients are the same for every fabricator.
                return null;
            }
            (Item? tool, ItemContainer? toolContainer, int slot) = FindTool(empty);
            return new Job(empty, refill, fabricator, ingredients, tool, toolContainer, slot, lastOnes);
        }
        return null;
    }

    /// <summary>Empty items the option covers that the bot may take, the nearest first.</summary>
    private List<Item> EmptyCandidates()
    {
        return Item.ItemList
            .Where(item => !item.Removed && RefillRecipes.Covers(kind, item.Prefab) && RefillRecipes.IsEmpty(item))
            .Where(item => !IsIgnored(item))
            .Where(item => Recipes.IsTakeable(item, character) || IsInStoredTool(item))
            .OrderBy(item => Vector2.DistanceSquared((item.RootContainer ?? item).WorldPosition, character.WorldPosition))
            .Take(MaxEmptyCandidates)
            .ToList();
    }

    /// <summary>
    /// An empty item inside a tool (a welding tool's fuel tank) that lies in storage or loose in the sub, not held by
    /// anyone (2.3). Never in a turret's loader: loaders aren't tools.
    /// </summary>
    private bool IsInStoredTool(Item item)
    {
        if (item.Container is not Item tool || tool.GetComponent<Holdable>() == null || ItemQueries.IsPlainStorage(tool)) { return false; }
        if (item.IgnoreByAI(character) || TargetReservations.IsReservedByOther(item, character)) { return false; }
        if (ItemQueries.IsHeldByCharacter(tool) || !ItemQueries.IsInUsableSub(tool, character)) { return false; }
        if (character.IsOnPlayerTeam && (item.Illegitimate || tool.Illegitimate)) { return false; }
        return tool.Container is Item storage ? Recipes.IsInStorage(storage) : tool.CurrentHull != null;
    }

    /// <summary>The tool and slot an empty item sits in, to put it back after refilling (R7).</summary>
    private static (Item?, ItemContainer?, int) FindTool(Item empty)
    {
        if (empty.Container is not Item tool || tool.GetComponent<Holdable>() == null) { return (null, null, -1); }
        if (empty.ParentInventory is not ItemInventory inventory) { return (null, null, -1); }
        return (tool, inventory.Container, inventory.FindIndex(empty));
    }

    /// <summary>The ingredients the job uses the last of aboard, by name (said when the job starts).</summary>
    private static List<string> LastOnes(FabricationRecipe recipe, List<Item> ingredients, List<Item> candidates)
    {
        var names = new List<string>();
        foreach (FabricationRecipe.RequiredItem required in recipe.RequiredItems)
        {
            if (ingredients.FirstOrDefault(item => Recipes.Matches(required, item)) is not Item used) { continue; }
            if (candidates.Any(item => !ingredients.Contains(item) && Recipes.Matches(required, item))) { continue; }
            if (!names.Contains(used.Name)) { names.Add(used.Name); }
        }
        return names;
    }

    private bool IsIgnored(Item item) => ignoredUntil.TryGetValue(item, out double until) && Timing.TotalTime < until;

    // ---- Steps ----

    private void StartJob(Job next)
    {
        // Claimed right away, so another bot planning in the same moment picks something else.
        if (!TargetReservations.TryReserve(next.Fabricator.Item, character)
            || !next.Ingredients.Prepend(next.Empty).All(item => TargetReservations.TryReserve(item, character)))
        {
            TargetReservations.Release(next.Fabricator.Item, character);
            foreach (Item item in next.Ingredients.Prepend(next.Empty)) { TargetReservations.Release(item, character); }
            return;
        }
        job = next;
        // Decided: when it's the last of something aboard, say so, then use it.
        foreach (string name in next.LastOnes)
        {
            RecycleTrace.Log(character, $"using the last {name} aboard");
            Say(new Idle(LastOneText, ItemName: name));
        }
        RecycleTrace.Log(character, $"job: {next.Empty.Name} ({next.Empty.ID}) with {next.Refill.Recipe.TargetItem.Identifier} "
            + $"on {Describe(next.Fabricator.Item)}, ingredients {string.Join(", ", next.Ingredients.Select(Describe))}"
            + (next.Tool != null ? $", from {Describe(next.Tool)}" : ""));
        TryAddSubObjective(ref fabricate,
            constructor: () => new AIObjectiveFabricate(character, objectiveManager, PriorityModifier, next.Fabricator,
                next.Refill.Recipe, next.Ingredients.Prepend(next.Empty))
            {
                ChooseDestination = made => BackIntoTool(next, made),
                Log = message => RecycleTrace.Log(character, message),
            },
            onCompleted: () =>
            {
                RecycleTrace.Log(character, $"refilled {next.Empty.Name}");
                RemoveSubObjective(ref fabricate);
                EndJob();
            },
            onAbandon: () => JobFailed(next));
    }

    /// <summary>Where the refilled item goes: back into its tool if that's still there with room, else storage (R7).</summary>
    private ContainerSlot? BackIntoTool(Job done, Item made)
    {
        if (done.Tool is Item tool && done.ToolContainer is ItemContainer container && !tool.Removed
            && !ItemQueries.IsHeldByCharacter(tool) && ItemQueries.IsInUsableSub(tool, character))
        {
            if (done.ToolSlot >= 0 && container.Inventory.CanBePutInSlot(made, done.ToolSlot))
            {
                RecycleTrace.Log(character, $"{made.Name} goes back into {Describe(tool)}");
                return new ContainerSlot(container, done.ToolSlot);
            }
            if (container.Inventory.CanBePut(made))
            {
                RecycleTrace.Log(character, $"{made.Name} goes back into {Describe(tool)}");
                return new ContainerSlot(container, null);
            }
            RecycleTrace.Log(character, $"{Describe(tool)} is full, {made.Name} goes to storage");
        }
        return Destinations.FindStorage(made, character);
    }

    private void JobFailed(Job failed)
    {
        AIObjectiveFabricate.FailureReason reason = fabricate?.Failure ?? AIObjectiveFabricate.FailureReason.None;
        RecycleTrace.Log(character, $"job for {failed.Empty.Name} ({failed.Empty.ID}) failed: {reason}");
        if (fabricate != null) { carried.AddRange(fabricate.CarriedItems().Where(item => !carried.Contains(item))); }
        switch (reason)
        {
            case AIObjectiveFabricate.FailureReason.Unsupported:
                Say(new Idle(UnsupportedText));
                break;
            case AIObjectiveFabricate.FailureReason.FabricatorLost:
                ignoredUntil[failed.Fabricator.Item] = Timing.TotalTime + IgnoreSeconds;
                break;
            default:
                ignoredUntil[failed.Empty] = Timing.TotalTime + IgnoreSeconds;
                break;
        }
        RemoveSubObjective(ref fabricate);
        EndJob();
    }

    private void EndJob()
    {
        fabricate = null;
        job = null;
        nextWorkCheckTime = 0.0;
    }

    private void Store(HumanAIController ai, Item item)
    {
        if (Destinations.FindStorage(item, character) is not ContainerSlot destination)
        {
            RecycleTrace.Log(character, $"no storage left for {item.Name}, handing it to vanilla's put-away");
            ai.StoreItem(item);
            carried.Remove(item);
            return;
        }
        TryAddSubObjective(ref store,
            constructor: () => new AIObjectiveDeliver(character, objectiveManager, PriorityModifier, item, destination)
            {
                FindNewDestination = (held, failed) => Destinations.FindStorage(held, character, exclude: failed),
            },
            onCompleted: () => FinishStore(item),
            onAbandon: () => FinishStore(item));
    }

    private void FinishStore(Item item)
    {
        carried.Remove(item);
        RemoveSubObjective(ref store);
        if (collecting == item)
        {
            TargetReservations.Release(item, character);
            collecting = null;
        }
    }

    // ---- Refilled items left in a fabricator (plan 4.2 step 1) ----

    /// <summary>
    /// A refilled item the option covers, waiting in the output of an idle fabricator nobody else is using: left there
    /// by a job that was interrupted while the fabricator ran (another objective took over, or the order was dismissed),
    /// or refilled by a player. Other fabricated things stay where they are.
    /// </summary>
    private Item? FindOutputToCollect()
    {
        foreach (Fabricator fabricator in Recipes.FindFabricators(character))
        {
            if (fabricator.IsActive || IsIgnored(fabricator.Item)) { continue; }
            if (TargetReservations.IsReservedByOther(fabricator.Item, character)) { continue; }
            if (Recipes.UsedByOther(fabricator, character) != null) { continue; }
            foreach (Item item in fabricator.OutputContainer.Inventory.AllItems)
            {
                if (item.Removed || IsIgnored(item) || TargetReservations.IsReservedByOther(item, character)) { continue; }
                if (RefillRecipes.For(item.Prefab).Count == 0 || !RefillRecipes.Covers(kind, item.Prefab)) { continue; }
                if (RefillRecipes.IsEmpty(item)) { continue; }
                return item;
            }
        }
        return null;
    }

    private void CollectOutput(Item output)
    {
        if (!TargetReservations.TryReserve(output, character)) { return; }
        if (Destinations.FindStorage(output, character) is not ContainerSlot destination)
        {
            // Nowhere to put it: better in the fabricator than in the bot's hands. Look again later.
            RecycleTrace.Log(character, $"no storage for {Describe(output)} in the fabricator's output, leaving it");
            TargetReservations.Release(output, character);
            ignoredUntil[output] = Timing.TotalTime + IgnoreSeconds;
            return;
        }
        RecycleTrace.Log(character, $"collecting {Describe(output)} from a fabricator's output");
        collecting = output;
        TryAddSubObjective(ref store,
            constructor: () => new AIObjectiveDeliver(character, objectiveManager, PriorityModifier, output, destination)
            {
                FindNewDestination = (held, failed) => Destinations.FindStorage(held, character, exclude: failed),
            },
            onCompleted: () => FinishStore(output),
            onAbandon: () =>
            {
                ignoredUntil[output] = Timing.TotalTime + IgnoreSeconds;
                if (character.HasItem(output) && !carried.Contains(output)) { carried.Add(output); }
                FinishStore(output);
            });
    }

    // ---- Talking ----

    private void Say(string textTag) => Say(new Idle(textTag));

    private void Say(Idle what)
    {
        // Idle bots stay silent.
        if (IsAutonomous) { return; }
        LocalizedString text = TextManager.Get(what.TextTag);
        if (what.Missing != null) { text = text.Replace("[items]", what.Missing); }
        if (what.ItemName != null) { text = text.Replace("[item]", what.ItemName); }
        Identifier identifier = (what.TextTag + what.Missing + what.ItemName).ToIdentifier();
        if (lastSaid.TryGetValue(identifier, out double said) && Timing.TotalTime - said < SpeechIntervalSeconds) { return; }
        lastSaid[identifier] = Timing.TotalTime;
        RecycleTrace.Log(character, $"says: {text.Value}");
        character.Speak(text.Value, identifier: identifier, minDurationBetweenSimilar: SpeechIntervalSeconds);
    }

    private static string Describe(Item item) => $"{item.Name} ({item.ID})";

    // ---- Dismissal ----

    public IReadOnlyCollection<Item> OnDismissed()
    {
        dismissed = true;
        var items = new List<Item>(carried);
        if (fabricate != null)
        {
            items.AddRange(fabricate.CarriedItems().Where(item => !items.Contains(item)));
            fabricate.Stop();
        }
        if (store?.Item is Item delivering && character.HasItem(delivering) && !items.Contains(delivering)) { items.Add(delivering); }
        foreach (AIObjective step in SubObjectives.ToList())
        {
            AIObjective removed = step;
            RemoveSubObjective(ref removed);
        }
        fabricate = null;
        store = null;
        job = null;
        carried.Clear();
        if (collecting != null) { TargetReservations.Release(collecting, character); }
        collecting = null;
        RecycleTrace.Log(character, $"{(idle ? "idle entry dropped" : "order dismissed")}: {items.Count} item(s) to put away");
        return items;
    }

    public void Adopt(IReadOnlyCollection<Item> items)
    {
        RecycleTrace.Log(character, $"took over {items.Count} item(s) from a dismissed order");
        foreach (Item item in items)
        {
            if (!item.Removed && character.HasItem(item) && !carried.Contains(item)) { carried.Add(item); }
        }
    }

    protected override void OnAbandon()
    {
        base.OnAbandon();
        fabricate?.Stop();
    }

    public override void Reset()
    {
        // Vanilla resets an objective each time it's selected again, e.g. after a fire or a leak took the bot away.
        // What the bot holds for the dropped steps is put away next (Act); a fabricator left running is emptied by the
        // output step (FindOutputToCollect). The other claims run out by themselves.
        if (fabricate != null)
        {
            carried.AddRange(fabricate.CarriedItems().Where(item => !carried.Contains(item)));
            fabricate.Stop();
            RecycleTrace.Log(character, "job interrupted: putting away what I hold");
        }
        if (store?.Item is Item delivering && character.HasItem(delivering) && !carried.Contains(delivering)) { carried.Add(delivering); }
        base.Reset();
        fabricate = null;
        store = null;
        job = null;
        collecting = null;
    }
}
