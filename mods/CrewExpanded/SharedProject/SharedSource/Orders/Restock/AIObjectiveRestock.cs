using Barotrauma;
using Barotrauma.Extensions;
using CrewExpanded.Core;

namespace CrewExpanded.Orders.Restock;

/// <summary>
/// Bot objective for vanilla's Load Items order, which this mod takes over: one loop over every target the chosen
/// option covers. Also runs as an autonomous objective of every job (see <see cref="AutonomousRestock"/>).
/// </summary>
/// <remarks>
/// <para>
/// Targets come from the option's <see cref="RestockKind"/>s: vanilla Load Items containers
/// (<see cref="RestockCategory"/>: refillers and chargers handled by the mod's <see cref="AIObjectiveDeliver"/>, ammo
/// loaders by vanilla's <see cref="AIObjectiveLoadItem"/>) and stored diving gear and
/// devices (<see cref="GearRestock"/>). This class mirrors vanilla's <see cref="AIObjectiveLoadItems"/> (target
/// checks, priority, timings) and adds:
/// </para>
/// <list type="bullet">
/// <item>one loop across several kinds for the "all" option (vanilla needs one order per category);</item>
/// <item>reservations, so two bots never work on the same target (<see cref="TargetReservations"/>);</item>
/// <item>a supply check, so bots skip gear for which there's no fuller tank or cell (plan rule 5).</item>
/// </list>
/// <para>
/// Like vanilla's loop it never completes on its own; the order stays active until it's dismissed. As in vanilla,
/// bots may fetch diving gear to cross flooded rooms only under an explicit order.
/// </para>
/// </remarks>
public sealed class AIObjectiveRestock : AIObjectiveLoop<Item>
{
    public override Identifier Identifier { get; set; } = RestockOrder.ObjectiveIdentifier;

    // Same values as vanilla's AIObjectiveLoadItems.
    protected override float IgnoreListClearInterval => 20.0f;
    protected override bool ResetWhenClearingIgnoreList => false;
    protected override bool RequireReports => false;
    protected override bool RequireBothHandsAvailable => true;
    /// <summary>
    /// Bots standing in a friendly outpost may still work (plan Q10): they walk over to the docked sub. Targets and
    /// supplies are only ever in the sub (<see cref="ItemQueries.IsInUsableSub"/>).
    /// </summary>
    protected override bool AllowInFriendlySubs => true;
    private static float CandidateSearchInterval => ModSettings.Restock.SearchInterval.Value;

    private readonly IReadOnlyList<RestockKind> kinds;
    /// <summary>Items that may become targets, found every few seconds; <see cref="IsValidTarget"/> decides.</summary>
    private readonly Dictionary<Item, RestockKind> candidates = new();
    /// <summary>Spare supply per gear kind, refreshed once per target search.</summary>
    private readonly Dictionary<GearRestock, List<Item>> supply = new();
    /// <summary>Used spares per refiller/charger category, refreshed once per target search.</summary>
    private readonly Dictionary<RestockCategory, List<Item>> spares = new();
    private double nextCandidateSearchTime;

    /// <summary>The target the bot is working on right now, if any.</summary>
    public Item? CurrentTarget { get; private set; }

    /// <summary>A single container or piece of gear the order was given for (the order's context menu), if any.</summary>
    private readonly Item? onlyTarget;

    /// <param name="neverRuns">
    /// Created only to be discarded (an autonomous entry on a bot that may never restock, see the factory in Plugin).
    /// </param>
    public AIObjectiveRestock(Character character, AIObjectiveManager objectiveManager, Identifier option,
        Item? onlyTarget, float priorityModifier, bool neverRuns = false)
        : base(character, objectiveManager, priorityModifier, option)
    {
        // Before any early return: even a discarded order objective may sit in the bot's orders until cleanup.
        ObjectiveTracker.Track(objectiveManager, character);
        kinds = RestockKind.ForOption(option);
        // A target the order doesn't cover (or an option we don't know) does nothing, like vanilla.
        if (neverRuns || kinds.Count == 0 || (onlyTarget != null && !kinds.Any(kind => kind.Matches(onlyTarget))))
        {
            Abandon = true;
            return;
        }
        this.onlyTarget = onlyTarget;
        FindCandidates();
    }

    /// <summary>
    /// Vanilla loops are always completable; ours reports abandonment, so vanilla doesn't add a discarded autonomous
    /// objective (it checks this before adding).
    /// </summary>
    public override bool CanBeCompleted => !Abandon;

    /// <summary>Running as an autonomous objective, not as an order.</summary>
    private bool IsAutonomous => !objectiveManager.IsOrder(this);

    /// <summary>Some subobjective carries an item; it must be allowed to put it down properly.</summary>
    private bool HasItemInHand => Objectives.Values.Any(IsInProgress);

    private static bool IsInProgress(AIObjective objective)
    {
        return objective is AIObjectiveDeliver { IsCarrying: true } or AIObjectiveSwapSupply { IsInProgress: true };
    }

    public RestockKind? GetKind(Item target) => candidates.GetValueOrDefault(target);

    public override void Update(float deltaTime)
    {
        base.Update(deltaTime);
        UpdateReservation();
    }

    /// <summary>
    /// Reserves the target the bot is actually working on. If another bot got there first, this bot gives
    /// the target up; it's retried after the ignore list clears, by which time the other bot is done.
    /// </summary>
    private void UpdateReservation()
    {
        Item? previousTarget = CurrentTarget;
        CurrentTarget = null;

        if (objectiveManager.CurrentObjective == this && CurrentSubObjective is AIObjective current)
        {
            Item? target = Objectives.FirstOrDefault(entry => entry.Value == current).Key;
            if (target != null)
            {
                if (TargetReservations.TryReserve(target, character))
                {
                    CurrentTarget = target;
                }
                else
                {
                    // Abandoning runs the loop's handler right away (it removes the target from Objectives and
                    // ignores it for a while), so this must not happen while enumerating Objectives.
                    current.Abandon = true;
                }
            }
        }

        if (previousTarget != null && previousTarget != CurrentTarget)
        {
            TargetReservations.Release(previousTarget, character);
        }
    }

    private void FindCandidates()
    {
        candidates.Clear();
        IEnumerable<Item> items = onlyTarget != null ? [onlyTarget] : Item.ItemList;
        foreach (Item item in items)
        {
            foreach (RestockKind kind in kinds)
            {
                if (!kind.IsEnabled || !kind.Matches(item)) { continue; }
                candidates[item] = kind;
                break;
            }
        }
    }

    protected override void FindTargets()
    {
        // Idle bots that may not restock right now (settings, job) skip the search; the loop then has no targets.
        if (IsAutonomous && !AutonomousRestock.MayRestock(character))
        {
            // Vanilla has just cleared the targets; keep those a bot is carrying something for, or the loop would
            // drop their objectives with the item still in the bot's hands.
            foreach (var (target, objective) in Objectives)
            {
                if (IsInProgress(objective)) { Targets.Add(target); }
            }
            return;
        }
        if (Timing.TotalTime > nextCandidateSearchTime)
        {
            FindCandidates();
            nextCandidateSearchTime = Timing.TotalTime + CandidateSearchInterval;
        }
        supply.Clear();
        foreach (GearRestock gear in kinds.OfType<GearRestock>())
        {
            if (gear.IsEnabled) { supply[gear] = gear.FindSupply(character); }
        }
        spares.Clear();
        foreach (RestockCategory category in kinds.OfType<RestockCategory>())
        {
            if (category.UsesDelivery) { spares[category] = category.FindSpares(character); }
        }
        base.FindTargets();
    }

    protected override IEnumerable<Item> GetList() => candidates.Keys;

    protected override bool IsValidTarget(Item target)
    {
        if (!candidates.TryGetValue(target, out RestockKind? kind)) { return false; }
        // While the bot carries something for this target it stays a target, even if the condition that made it
        // one is gone (the gear got its tank, the last spare is in the bot's hands); the loop would otherwise drop
        // the objective halfway and leave the item in the bot's hands.
        if (Objectives.TryGetValue(target, out AIObjective? running) && IsInProgress(running))
        {
            return true;
        }
        if (!kind.IsEnabled || !kind.IsValidTarget(target, character)) { return false; }
        if (kind is GearRestock gear && !(supply.TryGetValue(gear, out List<Item>? spare) && gear.HasSupplyFor(target, spare)))
        {
            return false;
        }
        if (kind is RestockCategory { UsesDelivery: true } category
            && !(spares.TryGetValue(category, out List<Item>? used) && RestockCategory.HasSpareFor(target, used)))
        {
            return false;
        }
        // Same as vanilla's loop: stay away from fires and enemies.
        Hull? hull = (target.RootContainer ?? target).CurrentHull;
        if (hull == null || hull.FireSources.Count > 0) { return false; }
        if (Character.CharacterList.Any(c => c.CurrentHull == hull && !HumanAIController.IsFriendly(c) && HumanAIController.IsActive(c))) { return false; }
        if (TargetReservations.IsReservedByOther(target, character)) { return false; }
        return true;
    }

    protected override AIObjective ObjectiveConstructor(Item target)
    {
        // The candidate list may have been refreshed since the target was picked; the kind doesn't change.
        RestockKind kind = candidates.GetValueOrDefault(target) ?? kinds.First(kind => kind.Matches(target));
        return kind.CreateObjective(target, character, objectiveManager, PriorityModifier, isOrder: !IsAutonomous);
    }

    protected override void OnObjectiveCompleted(AIObjective objective, Item target)
    {
        TargetReservations.Release(target, character);
        HumanAIController.RemoveTargets<AIObjectiveRestock, Item>(character, target);
    }

    /// <summary>Same as vanilla's Load Items, except idle bots that may not restock right now.</summary>
    protected override float GetTargetPriority()
    {
        if (Targets.None()) { return 0; }
        if (IsAutonomous && !HasItemInHand && !AutonomousRestock.MayRestock(character)) { return 0; }
        if (objectiveManager.IsOrder(this))
        {
            float priority = objectiveManager.GetOrderPriority(this);
            if (subObjectives.All(so => so.SubObjectives.None() || so.Priority <= 0))
            {
                ForceWalkTemporarily = true;
            }
            return priority;
        }
        return AIObjectiveManager.RunPriority - 0.5f;
    }
}
