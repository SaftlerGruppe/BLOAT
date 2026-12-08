using Barotrauma;
using CrewExpanded.Core;

namespace CrewExpanded.Orders.Loot;

/// <summary>
/// The looting half of a loop objective over items (docs/LOOT_BODIES.md 4.2, 4.4), shared by the Cleanup Items order
/// (<see cref="AIObjectiveCleanupAndLoot"/>) and the idle entry (<see cref="AIObjectiveLootBodies"/>).
/// </summary>
/// <remarks>
/// <para>
/// Vanilla's loop (<c>AIObjectiveLoop</c>) rebuilds its targets from <c>GetList</c> and <c>IsValidTarget</c> every few
/// seconds and drops the sub-objective of any target that's gone. An item stops being on the body the moment the bot
/// takes it, so items with a running <see cref="AIObjectiveLootItem"/> stay listed and valid until it ends.
/// </para>
/// <para>
/// The loop never forgets an abandoned target by itself (its ignore list is cleared only on reset), so loot items are
/// taken off it again after <see cref="RetrySeconds"/>. An item with nowhere to go gets no objective at all and is
/// skipped for the same time.
/// </para>
/// </remarks>
public sealed class LootWork
{
    /// <summary>How long an item with no storage, or one the bot gave up on, is left on the body before trying again.</summary>
    public static double RetrySeconds => ModSettings.Loot.RetryDelay.Value;

    private readonly Character character;
    private readonly AIObjectiveManager objectiveManager;
    private readonly Func<Character, bool> mayLoot;
    private readonly float priorityModifier;

    /// <summary>Items left on the body until then (no storage, or given up).</summary>
    private readonly Dictionary<Item, double> skippedUntil = new();
    /// <summary>Loot items this loop built an objective for, so its ignore list entries can be retried.</summary>
    private readonly HashSet<Item> known = new();
    /// <summary>When a known item that landed on the loop's ignore list (abandoned) may be tried again.</summary>
    private readonly Dictionary<Item, double> ignoredUntil = new();
    /// <summary>Carried items taken over from a dismissed objective of the same type (<see cref="IWatchedOrder.Adopt"/>).</summary>
    private readonly HashSet<Item> adopted = new();
    /// <summary>Items a loot objective has started on and not yet stored or given up (see <see cref="Start"/>).</summary>
    private readonly HashSet<Item> started = new();
    private readonly List<Item> list = new();
    private readonly HashSet<Item> listed = new();
    private bool? lastMayLoot;

    public LootWork(Character character, AIObjectiveManager objectiveManager, Func<Character, bool> mayLoot, float priorityModifier)
    {
        this.character = character;
        this.objectiveManager = objectiveManager;
        this.mayLoot = mayLoot;
        this.priorityModifier = priorityModifier;
    }

    /// <summary>
    /// The loot items to consider: those in flight first (so <c>MaxTargets</c> never cuts them off), then everything
    /// on lootable bodies. Empty for a bot that may not loot.
    /// </summary>
    public IReadOnlyList<Item> GetList(Dictionary<Item, AIObjective> objectives)
    {
        InFlight(objectives);
        bool may = mayLoot(character);
        if (may != lastMayLoot)
        {
            if (lastMayLoot != null || may) { LootTrace.Log(character, may ? "may loot" : "may not loot"); }
            lastMayLoot = may;
        }
        if (!may) { return list; }
        foreach (Character body in LootTargets.FindBodies(character))
        {
            foreach (Item item in LootTargets.FindItems(body, character))
            {
                if (listed.Add(item)) { list.Add(item); }
            }
        }
        return list;
    }

    /// <summary>Only the loot items already being worked on (taken, or with a running objective).</summary>
    public IReadOnlyList<Item> InFlight(Dictionary<Item, AIObjective> objectives)
    {
        list.Clear();
        listed.Clear();
        foreach (var (item, objective) in objectives)
        {
            if (objective is AIObjectiveLootItem && listed.Add(item)) { list.Add(item); }
        }
        foreach (Item item in adopted)
        {
            if (listed.Add(item)) { list.Add(item); }
        }
        foreach (Item item in known)
        {
            if (IsHeld(item) && listed.Add(item)) { list.Add(item); }
        }
        return list;
    }

    /// <summary>Whether this item is the looting half's business (on another character, or carried loot).</summary>
    public bool IsLootItem(Item item, Dictionary<Item, AIObjective> objectives)
    {
        if (objectives.TryGetValue(item, out AIObjective? objective) && objective is AIObjectiveLootItem) { return true; }
        if (adopted.Contains(item) || (known.Contains(item) && IsHeld(item))) { return true; }
        return LootTargets.BodyOf(item) is Character body && body != character;
    }

    /// <summary>
    /// The looting half's answer for <c>IsValidTarget</c>, or <c>null</c> if the item isn't loot (the caller decides,
    /// e.g. vanilla's rules for floor items).
    /// </summary>
    public bool? IsValidTarget(Item item, Dictionary<Item, AIObjective> objectives)
    {
        // Like vanilla, a target that has an objective stays valid: it changes when the bot picks the item up.
        if (objectives.TryGetValue(item, out AIObjective? objective) && objective is AIObjectiveLootItem) { return !item.Removed; }
        if (adopted.Contains(item))
        {
            if (IsHeld(item)) { return true; }
            adopted.Remove(item);
            return false;
        }
        // Loot the bot holds stays a target even if vanilla's loop dropped its objective (see Construct).
        if (known.Contains(item) && IsHeld(item)) { return true; }
        if (LootTargets.BodyOf(item) is not Character body || body == character) { return null; }
        // Items on characters are never vanilla's business, so a refusal here changes nothing for other bots.
        if (!mayLoot(character)) { return false; }
        if (skippedUntil.TryGetValue(item, out double until))
        {
            if (Timing.TotalTime < until) { return false; }
            skippedUntil.Remove(item);
        }
        if (TargetReservations.IsReservedByOther(item, character)) { return false; }
        return LootTargets.IsLootableBody(body, character, out _)
            && LootTargets.IsLootableItemOn(item, body, character, out _)
            && LootTargets.IsHullSafe(body, character);
    }

    /// <summary>
    /// The objective for one loot item, or <c>null</c> if it has nowhere to go: it then stays on the body and is skipped
    /// for a while (rule 3).
    /// </summary>
    public AIObjective? Construct(Item item)
    {
        bool carried = character.HasItem(item);
        if (LootTargets.FindDestination(item, character) is not ContainerSlot destination)
        {
            if (carried && character.AIController is HumanAIController ai)
            {
                // Carried, and nowhere left to put it: vanilla's put-away is better than keeping it in hand.
                LootTrace.Log(character, $"nowhere to store carried {item.Prefab.Identifier} ({item.ID})");
                ai.StoreItem(item);
                adopted.Remove(item);
                known.Remove(item);
                return null;
            }
            LootTrace.Log(character, $"no room for {item.Prefab.Identifier} ({item.ID})");
            skippedUntil[item] = Timing.TotalTime + RetrySeconds;
            return null;
        }
        // Not taken off `adopted`, and remembered in `known`: vanilla drops a loop's sub-objectives without any event
        // whenever the loop is selected again (OnSelected resets it, see Start), and an item the bot holds is on no
        // body, so only these sets keep it listed until it's stored.
        known.Add(item);
        return new AIObjectiveLootItem(character, objectiveManager, this, item, destination, priorityModifier);
    }

    /// <summary>
    /// Call from the loop's <c>Update</c>: retries loot items on its ignore list after a while, and forgets loot that's
    /// been put somewhere (so an item the bot later takes out of a cabinet for its own use isn't "loot" again).
    /// </summary>
    public void Update(HashSet<Item> ignoreList)
    {
        if (known.Count == 0) { return; }
        foreach (Item item in known.ToList())
        {
            if (item.Removed)
            {
                known.Remove(item);
                started.Remove(item);
                ignoredUntil.Remove(item);
                ignoreList.Remove(item);
                continue;
            }
            if (ignoreList.Contains(item))
            {
                if (!ignoredUntil.TryGetValue(item, out double until))
                {
                    // Just abandoned: leave it alone for a while, then let the loop try again.
                    ignoredUntil[item] = Timing.TotalTime + RetrySeconds;
                }
                else if (Timing.TotalTime >= until)
                {
                    ignoreList.Remove(item);
                    ignoredUntil.Remove(item);
                }
                continue;
            }
            // Neither on a body nor held: stored (or dropped, which vanilla's Cleanup Items handles).
            if (!IsHeld(item) && LootTargets.BodyOf(item) == null) { known.Remove(item); }
        }
    }

    /// <summary>The loot the bot carries right now (for <see cref="IWatchedOrder.OnDismissed"/>).</summary>
    public IReadOnlyCollection<Item> Carried(Dictionary<Item, AIObjective> objectives)
    {
        var carried = objectives.Values.OfType<AIObjectiveLootItem>().Where(loot => loot.IsCarrying).Select(loot => loot.Item)
            .Concat(adopted.Where(IsHeld)).Concat(known.Where(IsHeld)).Distinct().ToList();
        LootTrace.Log(character, $"dismissed, carrying {Describe(carried)}");
        return carried;
    }

    public void Adopt(IReadOnlyCollection<Item> items)
    {
        LootTrace.Log(character, $"took over {Describe(items)}");
        adopted.UnionWith(items);
    }

    /// <summary>
    /// Whether this is the first start on <paramref name="item"/> since it was last stored or given up. Vanilla resets an
    /// objective every time it's selected (AIObjective.OnSelected), and AIObjectiveLoop.Reset leaves the old
    /// sub-objectives in its target map, where the next sync removes them and the next target update builds them anew;
    /// so one item may be started more than once while the bot switches between objectives. Lets the trace say
    /// "looting" once per item.
    /// </summary>
    public bool Start(Item item) => started.Add(item);

    public void Finish(Item item) => started.Remove(item);

    private bool IsHeld(Item item) => !item.Removed && character.HasItem(item);

    private static string Describe(IEnumerable<Item> items)
    {
        string text = string.Join(", ", items.Select(static item => $"{item.Prefab.Identifier} ({item.ID})"));
        return text.Length > 0 ? text : "nothing";
    }
}
