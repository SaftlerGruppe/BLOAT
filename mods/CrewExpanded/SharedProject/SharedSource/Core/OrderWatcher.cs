using Barotrauma;

namespace CrewExpanded.Core;

/// <summary>
/// An order objective that wants to know when its order is dismissed, so the bot puts away what the order made it carry
/// (a haul, a tool it fetched). Registered with <see cref="OrderWatcher.Register"/>. Also works for an idle (autonomous)
/// objective: it counts as dismissed once vanilla drops it from the bot's objectives.
/// </summary>
public interface IWatchedOrder
{
    /// <summary>
    /// The order was dismissed: drop every step and claim, and return what the bot should put away. Items the bot no
    /// longer has are skipped by the watcher.
    /// </summary>
    IReadOnlyCollection<Item> OnDismissed();

    /// <summary>
    /// Takes over what a dismissed order of the same type left to put away (the bot got the order again, or a new
    /// option of it), so this order carries on with it.
    /// </summary>
    void Adopt(IReadOnlyCollection<Item> items);

    /// <summary>
    /// Whether this objective may take over what a dismissed order left (<see cref="Adopt"/>). The idle entries of the
    /// orders that gained an idle mode in 1.8.0 never do: every bot carries one, and the shared put-away stores the items.
    /// </summary>
    bool CanAdopt => true;
}

/// <summary>
/// Notices when one of the mod's orders is dismissed and makes sure the bot puts away what that order made it carry
/// (docs/MINE_NEARBY.md M8, docs/CLEAN_STAINS.md 4.4). Runs from the plugin's post-update hook.
/// </summary>
/// <remarks>
/// <para>
/// Vanilla gives an order objective no callback when the order is dismissed: AIObjectiveManager.SetOrder just drops it,
/// and with no orders left CreateAutonomousObjectives clears the bot's other objectives too. So the watcher checks every
/// half second whether each order it knows is still among the bot's orders, and if not, calls
/// <see cref="IWatchedOrder.OnDismissed"/>. Idle objectives built from the same order (the job's autonomous entries) live
/// in the bot's objectives instead, first delayed for up to half a second (AIObjectiveManager.CreateAutonomousObjectives),
/// so those count as current too.
/// </para>
/// <para>
/// What's left to put away is kept here, per bot, not in the put-away objective: vanilla may clear that objective at any
/// time (CreateAutonomousObjectives), and the watcher simply adds a new one. Each item remembers the type of order that
/// left it; if the bot gets an order of that type again, that order takes the items over instead.
/// </para>
/// </remarks>
public static class OrderWatcher
{
    private const double CheckIntervalSeconds = 0.5;

    private static readonly List<(Character Character, AIObjective Order)> watched = new();
    /// <summary>Per bot: what to put away, with the type of order that left it.</summary>
    private static readonly Dictionary<Character, List<(Item Item, Type OrderType)>> pending = new();
    /// <summary>
    /// Items a dismissed order was still picking up (a timed pick vanilla finishes on its own): they become
    /// <see cref="pending"/> if they reach the bot's inventory before the time is up.
    /// </summary>
    private static readonly List<(Character Character, Item Item, Type OrderType, double Until)> late = new();
    /// <summary>Longer than any timed pick takes.</summary>
    private const double LateSeconds = 15.0;
    private static double nextCheckTime;

    /// <summary>Watches <paramref name="order"/>, an order objective implementing <see cref="IWatchedOrder"/>.</summary>
    public static void Register<T>(Character character, T order) where T : AIObjective, IWatchedOrder => watched.Add((character, order));

    /// <summary>What the bot still has to put away; empty if nothing.</summary>
    public static IReadOnlyList<Item> PendingItems(Character character)
    {
        if (!pending.TryGetValue(character, out var entries)) { return Array.Empty<Item>(); }
        entries.RemoveAll(entry => !Holds(character, entry.Item));
        return entries.Select(entry => entry.Item).ToList();
    }

    /// <summary>
    /// Call from <see cref="IWatchedOrder.OnDismissed"/> for an item the bot doesn't hold yet but is about to get from
    /// a pick that is already running: once it arrives it is put away (or taken over) like the rest.
    /// </summary>
    public static void ExpectLate(Character character, Item item, Type orderType)
    {
        late.Add((character, item, orderType, Timing.TotalTime + LateSeconds));
    }

    public static void Done(Character character, Item item)
    {
        if (pending.TryGetValue(character, out var entries)) { entries.RemoveAll(entry => entry.Item == item); }
    }

    /// <summary>The plugin's post-update hook (PluginOnPostUpdateDelegate).</summary>
    public static void Update(float deltaTime)
    {
        if (watched.Count == 0 && pending.Count == 0 && late.Count == 0) { return; }
        if (Timing.TotalTime < nextCheckTime) { return; }
        nextCheckTime = Timing.TotalTime + CheckIntervalSeconds;

        for (int i = watched.Count - 1; i >= 0; i--)
        {
            var (character, order) = watched[i];
            if (character.Removed || character.IsDead || character.AIController is not HumanAIController ai)
            {
                // A dead bot's claims lapse by themselves (TargetReservations.IsActive).
                watched.RemoveAt(i);
                continue;
            }
            if (IsCurrent(ai.ObjectiveManager, order)) { continue; }
            watched.RemoveAt(i);
            Dismissed(character, ai.ObjectiveManager, order);
        }

        for (int i = late.Count - 1; i >= 0; i--)
        {
            var (character, item, orderType, until) = late[i];
            bool arrived = !character.Removed && !character.IsDead && Holds(character, item);
            if (!arrived && Timing.TotalTime < until && !character.Removed && !character.IsDead && !item.Removed) { continue; }
            late.RemoveAt(i);
            if (!arrived) { continue; }
            if (!pending.TryGetValue(character, out var arrivedEntries)) { pending[character] = arrivedEntries = new(); }
            if (!arrivedEntries.Any(entry => entry.Item == item)) { arrivedEntries.Add((item, orderType)); }
        }

        foreach (Character character in pending.Keys.ToList())
        {
            if (character.Removed || character.IsDead || character.AIController is not HumanAIController ai || PendingItems(character).Count == 0)
            {
                pending.Remove(character);
                continue;
            }
            var entries = pending[character];
            // Given an order of the same type again: that order carries on with what its predecessor left.
            foreach (var group in entries.GroupBy(entry => entry.OrderType).ToList())
            {
                if (FindOrder(ai.ObjectiveManager, group.Key, except: null) is not IWatchedOrder order) { continue; }
                order.Adopt(group.Select(entry => entry.Item).ToList());
                entries.RemoveAll(entry => entry.OrderType == group.Key);
            }
            if (entries.Count == 0)
            {
                pending.Remove(character);
                continue;
            }
            // An idle objective of the same type is scheduled (vanilla adds rebuilt idle entries after up to half a
            // second) and will take its items over on a later check. Putting them away meanwhile would be a race: a
            // bot next to the right cabinet can store a sprayer before the idle entry is there to keep it.
            if (entries.All(entry => IsScheduled(ai.ObjectiveManager, entry.OrderType))) { continue; }
            // Vanilla may have cleared it (CreateAutonomousObjectives): add it back.
            if (!ai.ObjectiveManager.Objectives.Any(objective => objective is AIObjectivePutAway))
            {
                ai.ObjectiveManager.AddObjective(new AIObjectivePutAway(character, ai.ObjectiveManager));
            }
        }
    }

    private static void Dismissed(Character character, AIObjectiveManager manager, AIObjective order)
    {
        Type orderType = order.GetType();
        List<Item> items = ((IWatchedOrder)order).OnDismissed().Where(item => Holds(character, item)).Distinct().ToList();

        // Another order of the same type (e.g. a new option) carries on with the items.
        if (FindOrder(manager, orderType, except: order) is IWatchedOrder other)
        {
            if (items.Count > 0) { other.Adopt(items); }
            return;
        }
        if (items.Count == 0) { return; }
        if (!pending.TryGetValue(character, out var entries)) { pending[character] = entries = new(); }
        entries.AddRange(items.Where(item => !entries.Any(entry => entry.Item == item)).Select(item => (item, orderType)));
        // The put-away objective is added on the next check.
        nextCheckTime = 0.0;
    }

    private static bool Holds(Character character, Item item) => !item.Removed && character.HasItem(item);

    /// <summary>Still one of the bot's orders, or (idle) still one of its objectives, scheduled or active.</summary>
    private static bool IsCurrent(AIObjectiveManager manager, AIObjective order)
    {
        return manager.ForcedOrder == order
            || manager.CurrentOrders.Any(current => current.Objective == order)
            || manager.Objectives.Contains(order)
            || manager.DelayedObjectives.ContainsKey(order);
    }

    /// <summary>
    /// The bot's current order (or active idle objective) of exactly <paramref name="orderType"/>, other than
    /// <paramref name="except"/>.
    /// </summary>
    private static AIObjective? FindOrder(AIObjectiveManager manager, Type orderType, AIObjective? except)
    {
        if (manager.ForcedOrder is AIObjective forced && forced.GetType() == orderType && forced != except) { return forced; }
        return manager.CurrentOrders
            .Select(order => order.Objective)
            .Concat(manager.Objectives)
            .FirstOrDefault(objective => objective != null && objective.GetType() == orderType && objective != except
                && objective is IWatchedOrder { CanAdopt: true });
    }

    /// <summary>An objective of this type that may adopt is waiting in the bot's delayed objectives.</summary>
    private static bool IsScheduled(AIObjectiveManager manager, Type orderType)
    {
        return manager.DelayedObjectives.Keys.Any(objective => objective.GetType() == orderType && objective is IWatchedOrder { CanAdopt: true });
    }

    /// <summary>Forgets everything; called before the mod's objectives are removed (round end, unload).</summary>
    public static void Clear()
    {
        watched.Clear();
        pending.Clear();
        late.Clear();
        nextCheckTime = 0.0;
    }
}
