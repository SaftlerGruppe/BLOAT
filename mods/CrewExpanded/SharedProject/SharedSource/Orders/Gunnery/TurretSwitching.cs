using Barotrauma;
using Barotrauma.Items.Components;
using Barotrauma.Networking;
using CrewExpanded.Core;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Gunnery;

/// <summary>
/// Lets a bot on vanilla's Operate Weapons order change to another turret when its own can't reach anything
/// (docs/GUNNERY_AND_HELM.md, G1 to G6). Runs from the plugin's post-update hook.
/// </summary>
/// <remarks>
/// <para>
/// Vanilla ties the order to one turret: <c>Turret.CrewAIOperate</c> only looks for targets inside that turret's range
/// and arc, and does nothing when there are none, even while something chews on the other side of the hull. A player
/// has to give the order again on another turret. This does exactly that for them: it gives the bot the same order on
/// the turret that can shoot, so the crew list shows where the gunner is, and vanilla's own objective does the rest
/// (walking over, loading, charging, aiming).
/// </para>
/// <para>
/// The mod doesn't take the order over: there is no objective of ours, so nothing to remove when the plugin unloads
/// or the round ends beyond the notes kept here.
/// </para>
/// </remarks>
public static class TurretSwitching
{
    private static readonly Identifier OrderIdentifier = "operateweapons".ToIdentifier();

    private static readonly Identifier SlowTurretTag = "slowturret".ToIdentifier();

    private const double CheckIntervalSeconds = 0.5;
    /// <summary>
    /// What a turret has to shoot at is a number: anything alive counts <see cref="CreatureValue"/> or more, a spire
    /// less. As in vanilla, where a turret only aims at a spire with no creature in reach.
    /// </summary>
    private const float CreatureValue = 1f;
    private const float IceSpireValue = 0.5f;
    /// <summary>
    /// Seconds a gunner stays at a turret it moved to, whatever else comes into reach elsewhere: it has to walk there
    /// and get shots off, and a creature circling the sub would otherwise keep it walking.
    /// </summary>
    private const double MinStaySeconds = 8.0;
    /// <summary>Seconds between two looks through the item list for turrets; they change rarely (a gun installed on a hardpoint).</summary>
    private const double TurretListSeconds = 5.0;
    /// <summary>Vanilla's numbers for ice spires: one this close counts wherever the sub is heading, and heading for one adds up to this much reach.</summary>
    private const float SpireCloseDistance = 1000f;
    private const float SpireMinHeadingDot = 0.5f;

    private sealed class Gunner
    {
        /// <summary>The turret the bot was ordered to; it goes back there once things are quiet.</summary>
        public Item Home = null!;
        /// <summary>The turret of the order as we last saw or gave it; a different one means someone gave a new order.</summary>
        public Item Current = null!;
        /// <summary>
        /// The objective the game built for the order as we last saw or gave it. Every order given builds a new one,
        /// so a different one on the same turret means someone gave the order again there.
        /// </summary>
        public AIObjective? Objective;
        /// <summary>The last time the current turret had something in reach.</summary>
        public double LastInReach;
        /// <summary>The last time any turret the bot could use had something in reach.</summary>
        public double LastThreat;
        public double LastSwitch = double.NegativeInfinity;
    }

    private static readonly Dictionary<Character, Gunner> gunners = new();
    private static readonly List<Character> enemies = new();
    private static readonly List<Turret> turrets = new();
    /// <summary>The damaging edges of ice spires around <see cref="spireSub"/>, listed at most once per check.</summary>
    private static readonly List<(Vector2 Start, Vector2 End)> spireEdges = new();
    private static Submarine? spireSub;
    private static double nextCheckTime;
    private static double nextTurretListTime;

    /// <summary>The plugin's post-update hook (PluginOnPostUpdateDelegate).</summary>
    public static void Update()
    {
        if (Timing.TotalTime < nextCheckTime) { return; }
        nextCheckTime = Timing.TotalTime + CheckIntervalSeconds;

        // The server runs the bots; a client only shows them.
        if (GameMain.NetworkMember is { IsClient: true } || GameMain.GameSession is not { IsRunning: true })
        {
            gunners.Clear();
            return;
        }
        if (!ModSettings.Gunnery.SwitchTurrets.Value)
        {
            // Switched off while a gunner is away from its post: it goes back, so the setting takes effect at once
            // and the player finds every gunner where they ordered it.
            ReturnAllToPost();
            gunners.Clear();
            return;
        }

        foreach (Character character in gunners.Keys.ToList())
        {
            if (character.Removed || character.IsDead || FindOrder(character) == null) { gunners.Remove(character); }
        }

        bool enemiesListed = false;
        spireSub = null;
        foreach (Character character in Character.CharacterList)
        {
            if (character.Removed || character.IsDead || !character.IsBot || !character.IsOnPlayerTeam || character.IsIncapacitated) { continue; }
            if (FindOrder(character) is not { TargetItemComponent: Turret turret } order) { continue; }
            if (!enemiesListed)
            {
                ListEnemies();
                enemiesListed = true;
            }
            Check(character, order, turret);
        }
    }

    /// <summary>Operate Weapons, when it is the order the bot is following (its top one) and names a turret.</summary>
    private static Order? FindOrder(Character character)
    {
        Order? top = character.GetCurrentOrderWithTopPriority();
        return top != null && top.Identifier == OrderIdentifier && top.TargetItemComponent is Turret ? top : null;
    }

    private static void Check(Character character, Order order, Turret turret)
    {
        double now = Timing.TotalTime;
        AIObjective? objective = OrderObjective(character, turret.Item);
        if (!gunners.TryGetValue(character, out Gunner? gunner))
        {
            gunners[character] = gunner = new Gunner { Home = turret.Item, Current = turret.Item, LastInReach = now, LastThreat = now };
        }
        else if (GivenAnew(gunner, turret.Item, objective))
        {
            // Not our doing: a player (or a tool) ordered the bot to this turret, which is its post from now on.
            // That includes the turret the bot had changed to by itself: the order was given again there.
            gunner.Home = gunner.Current = turret.Item;
            gunner.LastInReach = gunner.LastThreat = now;
            gunner.LastSwitch = double.NegativeInfinity;
        }
        if (objective != null) { gunner.Objective = objective; }

        float current = ThreatValue(turret, character);
        if (current > 0f) { gunner.LastThreat = now; }
        if (current >= CreatureValue)
        {
            gunner.LastInReach = now;
            return;
        }
        // Nothing alive in reach of the bot's turret. Give it a moment: a creature circling the sub is back soon, and
        // a bot that walks off at once spends the fight in the corridor.
        if (now - gunner.LastInReach < ModSettings.Gunnery.SwitchDelay.Value) { return; }
        if (now - gunner.LastSwitch < MinStaySeconds) { return; }

        // Another turret has to have more to shoot at: a creature beats a spire, a spire beats nothing.
        Turret? best = null;
        float bestValue = current;
        foreach (Turret candidate in UsableTurrets(character, order, turret))
        {
            float value = ThreatValue(candidate, character);
            if (value <= bestValue) { continue; }
            best = candidate;
            bestValue = value;
        }
        if (best != null)
        {
            gunner.LastThreat = now;
            Switch(character, order, best, gunner, announce: true);
            return;
        }
        // Busy with a spire: stay.
        if (current > 0f) { return; }

        // Quiet everywhere: back to the turret the bot was ordered to, so the player finds it where they put it.
        if (turret.Item != gunner.Home && now - gunner.LastThreat >= ModSettings.Gunnery.ReturnDelay.Value)
        {
            if (gunner.Home.Removed || gunner.Home.GetComponent<Turret>() is not Turret home || !IsUsable(home, character, order))
            {
                // Gone or taken: the turret the bot is at becomes its post.
                gunner.Home = turret.Item;
                return;
            }
            Switch(character, order, home, gunner, announce: false);
        }
    }

    /// <summary>
    /// Whether the order the bot follows is one somebody else gave since we last looked: on another turret than the one
    /// we know, or on the same turret with a new objective.
    /// </summary>
    private static bool GivenAnew(Gunner gunner, Item turretItem, AIObjective? objective)
    {
        return gunner.Current != turretItem || (objective != null && gunner.Objective != null && objective != gunner.Objective);
    }

    /// <summary>The objective the game built for the bot's Operate Weapons order on <paramref name="turretItem"/>, if it has one yet.</summary>
    private static AIObjective? OrderObjective(Character character, Item turretItem)
    {
        if (character.AIController is not HumanAIController { ObjectiveManager: { } manager }) { return null; }
        foreach (Order order in manager.CurrentOrders)
        {
            if (order.Identifier == OrderIdentifier && order.TargetEntity == turretItem) { return order.Objective; }
        }
        return null;
    }

    /// <summary>Sends every gunner that is away from its post back to it; for when turret switching is switched off.</summary>
    private static void ReturnAllToPost()
    {
        foreach (var (character, gunner) in gunners.ToList())
        {
            if (gunner.Current == gunner.Home || character.Removed || character.IsDead) { continue; }
            if (FindOrder(character) is not { TargetItemComponent: Turret turret } order) { continue; }
            // An order somebody gave meanwhile stays as it is.
            if (GivenAnew(gunner, turret.Item, OrderObjective(character, turret.Item))) { continue; }
            if (gunner.Home.Removed || gunner.Home.GetComponent<Turret>() is not Turret home || !IsUsable(home, character, order)) { continue; }
            Switch(character, order, home, gunner, announce: false);
        }
    }

    /// <summary>
    /// For the test command: makes <paramref name="character"/> change to <paramref name="turret"/> as if that turret
    /// had something in reach, so what follows a change can be tested where no creature is active (a server without
    /// players). Returns what happened.
    /// </summary>
    public static string ForceSwitch(Character character, Turret turret)
    {
        if (FindOrder(character) is not { TargetItemComponent: Turret current } order) { return $"{character.Name} is not following an Operate Weapons order."; }
        if (!gunners.TryGetValue(character, out Gunner? gunner)) { return $"{character.Name} is not watched yet (or turret switching is off); try again in a second."; }
        if (current == turret) { return $"{character.Name} is already at {turret.Item.Name} ({turret.Item.ID})."; }
        if (!IsUsable(turret, character, order)) { return $"{turret.Item.Name} ({turret.Item.ID}) is not usable for {character.Name}."; }
        gunner.LastThreat = Timing.TotalTime;
        Switch(character, order, turret, gunner, announce: true);
        return gunner.Current == turret.Item
            ? $"{character.Name} changes to {turret.Item.Name} ({turret.Item.ID})."
            : $"{character.Name} could not be ordered to {turret.Item.Name} ({turret.Item.ID}).";
    }

    /// <summary>The same order on another turret, as if the order's giver had given it there.</summary>
    private static void Switch(Character character, Order order, Turret turret, Gunner gunner, bool announce)
    {
        Order newOrder = order.WithItemComponent(turret.Item, turret).WithManualPriority(order.ManualPriority);
        // The order needs a periscope; a turret without one was skipped (IsUsable), this guards the order's own check.
        if (newOrder.UseController && newOrder.ConnectedController == null) { return; }

        gunner.Current = turret.Item;
        gunner.LastSwitch = gunner.LastInReach = Timing.TotalTime;
        character.SetOrder(newOrder, isNewOrder: true, speak: false, force: true);
        // Our own order: its objective is the one to compare later ones with.
        gunner.Objective = OrderObjective(character, turret.Item);

        if (GameMain.NetworkMember is { IsServer: true })
        {
            SendToClients(newOrder, character, announce);
        }
        else if (announce)
        {
            // Vanilla's own line for a bot taking an order by itself ("I'll man the guns!"), in the game's language.
            string line = newOrder.GetChatMessage(character.Name, character.CurrentHull?.DisplayName?.Value, givingOrderToSelf: true);
            if (!string.IsNullOrWhiteSpace(line))
            {
                character.Speak(line, identifier: "bloat_crewexpanded_gunnery_switch".ToIdentifier(), minDurationBetweenSimilar: 5f);
            }
        }
    }

    /// <summary>
    /// Tells the clients, so their crew list shows the turret the gunner is at. The game only sends an order that has
    /// a speaker, and the gunner is the honest one: it then says vanilla's line for taking an order by itself.
    /// </summary>
    private static void SendToClients(Order order, Character character, bool announce)
    {
#if SERVER
        var message = announce
            ? new OrderChatMessage(order, character, character)
            : new OrderChatMessage(order, string.Empty, character, character);
        GameMain.Server?.SendOrderChatMessage(message);
#endif
    }

    private static IEnumerable<Turret> UsableTurrets(Character character, Order order, Turret current)
    {
        Submarine? sub = current.Item.Submarine;
        if (sub == null) { yield break; }
        if (Timing.TotalTime >= nextTurretListTime)
        {
            nextTurretListTime = Timing.TotalTime + TurretListSeconds;
            turrets.Clear();
            foreach (Item item in Item.ItemList)
            {
                if (item.Submarine != null && item.GetComponent<Turret>() is Turret turret) { turrets.Add(turret); }
            }
        }
        foreach (Turret turret in turrets)
        {
            Item item = turret.Item;
            if (turret == current || item.Removed || item.Submarine == null) { continue; }
            // The gunner's own sub and what is docked to it (a shuttle), never an outpost's or a wreck's guns.
            if (item.Submarine != sub && !(item.Submarine.TeamID == sub.TeamID && sub.DockedTo.Contains(item.Submarine))) { continue; }
            if (IsUsable(turret, character, order)) { yield return turret; }
        }
    }

    /// <summary>A working turret the bot may operate, with a periscope, that nobody else is at or ordered to.</summary>
    private static bool IsUsable(Turret turret, Character character, Order order)
    {
        Item item = turret.Item;
        if (item.Condition <= 0f || item.NonInteractable || !item.IsInteractable(character)) { return false; }
        // A turret that runs itself needs no gunner.
        if (turret.AutoOperate) { return false; }
        if (!item.TryFindController(out Controller controller, tags: order.ControllerTags)) { return false; }

        foreach (Character other in Character.CharacterList)
        {
            if (other == character || other.Removed || other.IsDead) { continue; }
            if (other.SelectedItem == controller.Item || other.SelectedSecondaryItem == controller.Item) { return false; }
            if (other.TeamID != character.TeamID || other.CurrentOrders == null) { continue; }
            if (other.CurrentOrders.Any(o => o.Identifier == OrderIdentifier && o.TargetEntity == item)) { return false; }
        }
        return true;
    }

    /// <summary>
    /// How much <paramref name="turret"/> has to shoot at right now: <see cref="CreatureValue"/> or more when a creature it
    /// may shoot is inside its range and arc, <see cref="IceSpireValue"/> for an ice spire in the way, zero for nothing.
    /// Follows <c>Turret.CrewAIOperate</c>'s own choice of targets, so a turret we send a bot to is one vanilla's
    /// objective then fires.
    /// </summary>
    private static float ThreatValue(Turret turret, Character character)
    {
        Item item = turret.Item;
        float range = turret.AIRange * item.OffsetOnSelectedMultiplier;
        // Railguns and the like have their own priorities (they are wasted on small, fast creatures).
        bool slow = item.HasTag(SlowTurretTag);
        float best = 0f;
        foreach (Character enemy in enemies)
        {
            if (enemy.Removed || enemy.IsDead) { continue; }
            float priority = slow ? enemy.Params.AISlowTurretPriority : enemy.Params.AITurretPriority;
            if (priority <= 0f) { continue; }
            if (enemy.IsUnconscious) { priority *= 0.5f; }
            float distance = Vector2.Distance(enemy.WorldPosition, item.WorldPosition);
            if (distance > range || !turret.IsWithinAimingRadius(enemy.WorldPosition)) { continue; }
            if (HumanAIController.IsFriendly(character, enemy, ignoreHuskDisguising: true)) { continue; }
            // Nearer and more dangerous first, as vanilla picks its target (distance by priority).
            best = Math.Max(best, CreatureValue + priority * 1000f / Math.Max(distance, 1f));
        }
        if (best <= 0f && SpireAhead(turret, range)) { best = IceSpireValue; }
        return best;
    }

    /// <summary>What a turret of the crew may shoot at all: outside every hull, not captured.</summary>
    private static void ListEnemies()
    {
        enemies.Clear();
        foreach (Character enemy in Character.CharacterList)
        {
            // The game switches creatures off that are far from every player; a turret doesn't see those either.
            if (enemy.Removed || enemy.IsDead || !enemy.Enabled || enemy.IsOnPlayerTeam) { continue; }
            // Inside a sub (ours, an outpost, a wreck) the turrets are the wrong tool; vanilla leaves monsters there
            // alone and decides about people in enemy subs with rules we don't repeat here.
            if (enemy.Submarine != null || enemy.CurrentHull != null) { continue; }
            if (enemy.LockHands) { continue; }
            enemies.Add(enemy);
        }
    }

    /// <summary>
    /// An ice spire the turret would aim at: inside its range and arc, and either close or where the sub is heading
    /// (vanilla's test in <c>Turret.CrewAIOperate</c>).
    /// </summary>
    private static bool SpireAhead(Turret turret, float range)
    {
        Item item = turret.Item;
        Submarine? sub = item.Submarine;
        if (Level.Loaded == null || sub == null) { return false; }
        if (spireSub != sub) { ListSpireEdges(sub, range); }
        if (spireEdges.Count == 0) { return false; }

        bool moving = !MathUtils.NearlyEqual(sub.Velocity, Vector2.Zero);
        Vector2 heading = moving ? Vector2.Normalize(sub.Velocity) : Vector2.Zero;
        foreach ((Vector2 start, Vector2 end) in spireEdges)
        {
            Vector2 point = MathUtils.GetClosestPointOnLineSegment(start, end, item.WorldPosition);
            if (!turret.IsWithinAimingRadius(point)) { continue; }
            float distance = Vector2.Distance(point, item.WorldPosition);
            Vector2 toPoint = point - sub.WorldPosition;
            float dot = moving && toPoint.LengthSquared() > 1f ? Vector2.Dot(heading, Vector2.Normalize(toPoint)) : 0f;
            if (dot < SpireMinHeadingDot && distance > SpireCloseDistance) { continue; }
            distance -= MathHelper.Lerp(0f, SpireCloseDistance, MathUtils.InverseLerp(SpireMinHeadingDot, 1f, dot));
            if (distance <= range) { return true; }
        }
        return false;
    }

    /// <summary>The spire edges near enough to matter to any turret of <paramref name="sub"/>, so each turret checks a handful instead of the level's.</summary>
    private static void ListSpireEdges(Submarine sub, float range)
    {
        spireSub = sub;
        spireEdges.Clear();
        float reach = range + SpireCloseDistance + Math.Max(sub.Borders.Width, sub.Borders.Height);
        foreach (LevelWall wall in Level.Loaded.ExtraWalls)
        {
            if (wall is not DestructibleLevelWall { Destroyed: false }) { continue; }
            foreach (var cell in wall.Cells)
            {
                if (!cell.DoesDamage) { continue; }
                foreach (var edge in cell.Edges)
                {
                    Vector2 start = edge.Point1 + cell.Translation;
                    Vector2 end = edge.Point2 + cell.Translation;
                    Vector2 closest = MathUtils.GetClosestPointOnLineSegment(start, end, sub.WorldPosition);
                    if (Vector2.DistanceSquared(closest, sub.WorldPosition) <= reach * reach) { spireEdges.Add((start, end)); }
                }
            }
        }
    }

    /// <summary>Forgets every gunner; called at round end and when the plugin unloads.</summary>
    public static void Clear()
    {
        gunners.Clear();
        enemies.Clear();
        turrets.Clear();
        spireEdges.Clear();
        spireSub = null;
        nextCheckTime = 0.0;
        nextTurretListTime = 0.0;
    }

    /// <summary>For the debug command: the number of gunners watched, each with its post and the turret it is at.</summary>
    public static IEnumerable<string> Describe()
    {
        yield return $"Gunners: {gunners.Count}";
        foreach (var (character, gunner) in gunners)
        {
            yield return $"{character.Name}: at {gunner.Current.Name} ({gunner.Current.ID}), post {gunner.Home.Name} ({gunner.Home.ID})";
        }
    }
}
