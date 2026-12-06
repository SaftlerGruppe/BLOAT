using Barotrauma;

namespace CrewExpanded.Orders.Mine;

/// <summary>
/// Notices when a Mine Nearby order is dismissed and makes sure the bot puts away what it collected, and the cutter it
/// fetched (docs/MINE_NEARBY.md, M8). Runs from the plugin's post-update hook.
/// </summary>
/// <remarks>
/// <para>
/// Vanilla gives an order objective no callback when the order is dismissed: AIObjectiveManager.SetOrder just drops it,
/// and with no orders left CreateAutonomousObjectives clears the bot's other objectives too. So the watcher checks every
/// half second whether each order it knows is still among the bot's orders, and if not, calls
/// <see cref="AIObjectiveMineNearby.OnDismissed"/>.
/// </para>
/// <para>
/// What's left to put away is kept here, per bot, not in the put-away objective: vanilla may clear that objective at any
/// time (CreateAutonomousObjectives), and the watcher simply adds a new one. If the bot gets a Mine Nearby order again,
/// that order takes the items over instead.
/// </para>
/// </remarks>
public static class MiningWatcher
{
    private const double CheckIntervalSeconds = 0.5;

    private static readonly List<(Character Character, AIObjectiveMineNearby Order)> watched = new();
    private static readonly Dictionary<Character, List<Item>> pending = new();
    private static double nextCheckTime;

    public static void Register(Character character, AIObjectiveMineNearby order) => watched.Add((character, order));

    /// <summary>What the bot still has to put away; empty if nothing.</summary>
    public static IReadOnlyList<Item> PendingItems(Character character)
    {
        if (!pending.TryGetValue(character, out List<Item>? items)) { return Array.Empty<Item>(); }
        items.RemoveAll(item => item.Removed || !character.HasItem(item));
        return items;
    }

    public static void Done(Character character, Item item)
    {
        if (pending.TryGetValue(character, out List<Item>? items)) { items.Remove(item); }
    }

    /// <summary>The plugin's post-update hook (PluginOnPostUpdateDelegate).</summary>
    public static void Update(float deltaTime)
    {
        if (watched.Count == 0 && pending.Count == 0) { return; }
        if (Timing.TotalTime < nextCheckTime) { return; }
        nextCheckTime = Timing.TotalTime + CheckIntervalSeconds;
        MiningSafety.Prune();

        for (int i = watched.Count - 1; i >= 0; i--)
        {
            var (character, order) = watched[i];
            if (character.Removed || character.IsDead || character.AIController is not HumanAIController ai)
            {
                // A dead bot's claims lapse by themselves (TargetReservations.IsActive).
                watched.RemoveAt(i);
                continue;
            }
            if (IsCurrentOrder(ai.ObjectiveManager, order)) { continue; }
            watched.RemoveAt(i);
            Dismissed(character, ai.ObjectiveManager, order);
        }

        foreach (Character character in pending.Keys.ToList())
        {
            if (character.Removed || character.IsDead || character.AIController is not HumanAIController ai || PendingItems(character).Count == 0)
            {
                pending.Remove(character);
                continue;
            }
            // Mining again: that order unloads the haul.
            if (FindMineOrder(ai.ObjectiveManager, except: null) is AIObjectiveMineNearby order)
            {
                // The cutter isn't haul: the order keeps using it.
                foreach (Item cutter in pending[character].Where(PlasmaCutter.IsCutter)) { order.AdoptCutter(cutter); }
                order.AdoptHaul(pending[character].Where(item => !PlasmaCutter.IsCutter(item)));
                pending.Remove(character);
                continue;
            }
            // Vanilla may have cleared it (CreateAutonomousObjectives): add it back.
            if (!ai.ObjectiveManager.Objectives.Any(objective => objective is AIObjectiveMinePutAway))
            {
                ai.ObjectiveManager.AddObjective(new AIObjectiveMinePutAway(character, ai.ObjectiveManager));
            }
        }
    }

    private static void Dismissed(Character character, AIObjectiveManager manager, AIObjectiveMineNearby order)
    {
        order.OnDismissed();
        List<Item> items = order.Haul.ToList();
        Item? cutter = order.FetchedCutter;
        MiningTrace.Log(character, $"order dismissed: {items.Count} item(s) to put away{(cutter != null ? " and the cutter" : "")}");

        // Another Mine Nearby order (e.g. a new option) carries on with the haul and the cutter.
        if (FindMineOrder(manager, except: order) is AIObjectiveMineNearby other)
        {
            other.AdoptHaul(items);
            if (cutter != null) { other.AdoptCutter(cutter); }
            return;
        }
        if (cutter != null && !cutter.Removed && character.HasItem(cutter)) { items.Add(cutter); }
        if (items.Count == 0) { return; }
        if (!pending.TryGetValue(character, out List<Item>? list)) { pending[character] = list = new(); }
        list.AddRange(items.Where(item => !list.Contains(item)));
        // The put-away objective is added on the next check.
        nextCheckTime = 0.0;
    }

    private static bool IsCurrentOrder(AIObjectiveManager manager, AIObjective order)
    {
        return manager.ForcedOrder == order || manager.CurrentOrders.Any(current => current.Objective == order);
    }

    private static AIObjectiveMineNearby? FindMineOrder(AIObjectiveManager manager, AIObjectiveMineNearby? except)
    {
        if (manager.ForcedOrder is AIObjectiveMineNearby forced && forced != except) { return forced; }
        return manager.CurrentOrders.Select(order => order.Objective).OfType<AIObjectiveMineNearby>().FirstOrDefault(order => order != except);
    }

    /// <summary>Forgets everything; called before the mod's objectives are removed (round end, unload).</summary>
    public static void Clear()
    {
        watched.Clear();
        pending.Clear();
        nextCheckTime = 0.0;
    }
}
