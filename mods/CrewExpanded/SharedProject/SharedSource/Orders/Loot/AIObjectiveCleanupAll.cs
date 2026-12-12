using Barotrauma;
using CrewExpanded.Core;
using CrewExpanded.Orders.Clean;
using CrewExpanded.Orders.Sort;

namespace CrewExpanded.Orders.Loot;

/// <summary>
/// Cleanup Items with the option <i>All</i>: loose items, then Sort Storage, then Clean Stains.
/// </summary>
/// <remarks>
/// <para>
/// A bot can't hold two options of one order: vanilla's <c>Character.SetOrder</c> drops the current order with the same
/// identifier whatever its option. So one order has to do the work of all three.
/// </para>
/// <para>
/// This is the loose-items loop itself, not a wrapper around it: vanilla only lets bots unload loose crates under an
/// order of this type (<c>HasOrder&lt;AIObjectiveCleanupItems&gt;</c>). Sort Storage and Clean Stains are hosted as two
/// more sub-objectives of the loop. They are no orders of their own, so they are told their host
/// (<see cref="HostedWork"/>), and <see cref="OrderWatcher"/> knows only the host, which passes a dismissal on.
/// </para>
/// <para>
/// A hosted objective waits until no loose item is left to fetch, but what it has started (an item being moved, a stain
/// being sprayed) is finished first. An order switched off in the settings is left out.
/// </para>
/// </remarks>
public sealed class AIObjectiveCleanupAll : AIObjectiveCleanupAndLoot
{
    private const string DoneText = "bloat_crewexpanded_cleanupall_done";
    /// <summary>Done, apart from loose items the bot could do nothing about.</summary>
    private const string LeftoversText = "bloat_crewexpanded_cleanupall_leftovers";
    /// <summary>Everything has to be done for this long before the bot says so; loose items turn up with a delay.</summary>
    private const double DoneDelaySeconds = 3.0;

    private readonly AIObjectiveSortStorage? storage;
    private readonly AIObjectiveCleanStains? stains;
    private readonly List<AIObjective> hosted = new();
    private bool dismissed;
    /// <summary>Said, and nothing done since. Trying a leftover item again in vain doesn't count.</summary>
    private bool saidDone;
    private double doneSince = double.MaxValue;

    /// <param name="extended">Loot Bodies is switched on; off, loose items are handled as in the unmodded game.</param>
    public AIObjectiveCleanupAll(Character character, AIObjectiveManager objectiveManager, float priorityModifier, bool extended, bool sort, bool clean)
        : base(character, objectiveManager, prioritizedItem: null, priorityModifier, extended)
    {
        if (sort) { hosted.Add(storage = new AIObjectiveSortStorage(character, objectiveManager, priorityModifier, host: this)); }
        if (clean) { hosted.Add(stains = new AIObjectiveCleanStains(character, objectiveManager, priorityModifier, host: this)); }
    }

    /// <summary>
    /// A loose item (or loot) is being fetched or waits for it. The targets count too: after a Reset the loop needs up to
    /// a second to build their objectives again.
    /// </summary>
    public bool HasLooseItems => Targets.Count > 0 || SubObjectives.Any(objective => !hosted.Contains(objective));

    /// <summary>Fetched to clean stains: Sort Storage leaves it in the bot's pockets.</summary>
    public bool IsCleaningTool(Item item) => stains?.IsTool(item) == true;

    protected override float GetTargetPriority()
    {
        float priority = base.GetTargetPriority();
        if (dismissed || !objectiveManager.IsOrder(this)) { return priority; }
        foreach (AIObjective objective in hosted)
        {
            // Not a sub-objective yet, or cleared by Reset.
            if (!SubObjectives.Contains(objective)) { AddSubObjective(objective); }
            // Looks for work. Vanilla only asks the sub-objectives of what the bot is doing right now.
            if (objective.CalculatePriority() > 0.0f) { priority = Math.Max(priority, objectiveManager.GetOrderPriority(this)); }
        }
        CheckDone();
        return priority;
    }

    private void CheckDone()
    {
        bool partsDone = storage?.IsDone != false && stains?.IsDone != false;
        if (!partsDone) { saidDone = false; }
        if (!partsDone || HasLooseItems)
        {
            doneSince = double.MaxValue;
            return;
        }
        if (doneSince == double.MaxValue) { doneSince = Timing.TotalTime; }
        if (saidDone || Timing.TotalTime - doneSince < DoneDelaySeconds) { return; }
        saidDone = true;
        List<Item> leftovers = ignoreList.Where(static item => !item.Removed && item.ParentInventory == null).ToList();
        LootTrace.Log(character, leftovers.Count == 0 ? "everything is cleaned up"
            : $"everything is cleaned up, except {string.Join(", ", leftovers.Select(static item => $"{item.Prefab.Identifier} ({item.ID})"))}");
        string text = leftovers.Count == 0 ? DoneText : LeftoversText;
        character.Speak(TextManager.Get(text).Value, identifier: text.ToIdentifier(), minDurationBetweenSimilar: ModSettings.Sort.SpeechInterval.Value);
    }

    protected override void OnObjectiveCompleted(AIObjective objective, Item target)
    {
        base.OnObjectiveCompleted(objective, target);
        saidDone = false;
    }

    public override void OnDeselected()
    {
        AIObjective? active = CurrentSubObjective;
        base.OnDeselected();
        // Vanilla only tells the order itself: Clean Stains pockets its sprayer now.
        if (active != null && hosted.Contains(active)) { active.OnDeselected(); }
    }

    public override void Reset()
    {
        base.Reset();
        foreach (AIObjective objective in hosted) { objective.Reset(); }
    }

    public override IReadOnlyCollection<Item> OnDismissed()
    {
        dismissed = true;
        var items = new List<Item>(base.OnDismissed());
        if (storage != null) { items.AddRange(storage.OnDismissed()); }
        if (stains != null) { items.AddRange(stains.OnDismissed()); }
        return items;
    }

    /// <summary>The sprayer goes back to Clean Stains, anything else is stored like loot.</summary>
    public override void Adopt(IReadOnlyCollection<Item> items)
    {
        List<Item> sprayers = stains == null ? new() : items.Where(SprayerTools.IsSprayer).ToList();
        if (sprayers.Count > 0) { stains!.Adopt(sprayers); }
        List<Item> others = items.Except(sprayers).ToList();
        if (others.Count == 0) { return; }
        if (LootsBodies)
        {
            base.Adopt(others);
            return;
        }
        foreach (Item item in others) { (character.AIController as HumanAIController)?.StoreItem(item); }
    }
}
