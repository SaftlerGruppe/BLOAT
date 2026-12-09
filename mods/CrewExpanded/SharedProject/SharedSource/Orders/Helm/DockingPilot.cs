using Barotrauma;
using Barotrauma.Items.Components;
using Barotrauma.Networking;
using CrewExpanded.Core;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Helm;

/// <summary>
/// Lets a bot on vanilla's Steer order finish the trip: at the outpost it was told to navigate to, it lines the sub's
/// docking port up with the outpost's and docks (docs/GUNNERY_AND_HELM.md, H1 to H8). Runs from the plugin's
/// post-update hook.
/// </summary>
/// <remarks>
/// <para>
/// Vanilla's autopilot follows its path to the level's exit and then keeps circling there: <c>Steering.CrewAIOperate</c>
/// can undock but never docks, and the docking mode of the navigation terminal (find a port, show the button) is
/// client interface code. This uses the autopilot's own "maintain position": the position to hold is where the sub has
/// to be for the two ports to meet, first a few metres below, then at it. The docking itself is the signal the
/// terminal's button sends, with the bot as its sender.
/// </para>
/// <para>
/// The bot's order becomes "Steer: maintain position" when the approach starts. That is what the bot then does, and
/// it has to be: a bot on "navigate to destination" undocks whatever is docked, every frame.
/// </para>
/// </remarks>
public static class DockingPilot
{
    private static readonly Identifier OrderIdentifier = "steer".ToIdentifier();
    private static readonly Identifier ToDestination = "navigatetodestination".ToIdentifier();
    private static readonly Identifier Back = "navigateback".ToIdentifier();
    private static readonly Identifier MaintainPosition = "maintainposition".ToIdentifier();

    private static readonly Identifier UseTransducersProperty = "usetransducers".ToIdentifier();

    private const string DockingText = "bloat_crewexpanded_helm_docking";
    private const string ReadyText = "bloat_crewexpanded_helm_readytodock";
    private const string DockedText = "bloat_crewexpanded_helm_docked";
    private const string GaveUpText = "bloat_crewexpanded_helm_gaveup";

    private const double CheckIntervalSeconds = 0.25;
    /// <summary>How far below the docked position the sub lines up before it rises, in game units (100 = 1 m).</summary>
    private const float StandOff = 600f;
    /// <summary>The sub rises once it is this close to being under the port, as a share of the port's own tolerance.</summary>
    private const float AlignedShare = 0.5f;
    /// <summary>Seconds the bot may be away from the terminal (a leak, a fire) before the approach is dropped.</summary>
    private const double AwaySeconds = 30.0;
    /// <summary>Seconds between two docking signals: the port ignores signals for a moment after one.</summary>
    private const double SignalIntervalSeconds = 3.0;

    /// <summary>Seconds after the order change in which the bot's old objective may still set the autopilot.</summary>
    private const double HandOverSeconds = 3.0;

    private enum Phase { LineUp, Rise, Holding }

    private sealed class Approach
    {
        public Character Pilot = null!;
        public DockingPort Source = null!;
        public DockingPort Target = null!;
        /// <summary>The option of the order the approach replaced (navigate to the destination, or back).</summary>
        public Identifier Option;
        public Phase Phase;
        public double Started;
        /// <summary>When the current try began: the start, or the last time the sub was pushed out of its waiting place.</summary>
        public double TryStarted;
        public double LastAtHelm;
        public double LastSignal = double.NegativeInfinity;
        public bool SaidReady;
    }

    private static readonly Dictionary<Steering, Approach> approaches = new();
    private static double nextCheckTime;
    /// <summary>How the last approach ended, for the debug command.</summary>
    private static string? lastEnded;

    /// <summary>The plugin's post-update hook (PluginOnPostUpdateDelegate).</summary>
    public static void Update()
    {
        if (Timing.TotalTime < nextCheckTime) { return; }
        nextCheckTime = Timing.TotalTime + CheckIntervalSeconds;

        // The server steers; a client only shows it.
        if (GameMain.NetworkMember is { IsClient: true }
            || GameMain.GameSession is not { IsRunning: true } || Level.Loaded == null || Level.IsLoadedOutpost)
        {
            approaches.Clear();
            return;
        }

        foreach (Steering steering in approaches.Keys.ToList())
        {
            if (Continue(steering, approaches[steering]) is string ended)
            {
                lastEnded = $"{approaches[steering].Pilot.Name}: {ended}";
                approaches.Remove(steering);
            }
        }

        // Switched off: the approaches under way have just ended (Continue), and none starts.
        if (!ModSettings.Helm.Dock.Value) { return; }

        foreach (Character character in Character.CharacterList)
        {
            if (character.Removed || character.IsDead || !character.IsBot || !character.IsOnPlayerTeam || character.IsIncapacitated) { continue; }
            Order? order = character.GetCurrentOrderWithTopPriority();
            if (order == null || order.Identifier != OrderIdentifier) { continue; }
            if (order.Option != ToDestination && order.Option != Back) { continue; }
            if (order.TargetItemComponent is not Steering steering || approaches.ContainsKey(steering)) { continue; }
            TryStart(character, order, steering);
        }
    }

    private static void TryStart(Character pilot, Order order, Steering steering)
    {
        if (WhyNot(pilot, order, steering, out DockingPort source, out DockingPort target, out Vector2 lineUpPosition) != null) { return; }

        double now = Timing.TotalTime;
        approaches[steering] = new Approach { Pilot = pilot, Source = source, Target = target, Option = order.Option, Phase = Phase.LineUp, Started = now, TryStarted = now, LastAtHelm = now };

        // From here the bot holds positions we name. Its order says so; "navigate" would also undock the sub again.
        Order holdOrder = order.WithOption(MaintainPosition).WithManualPriority(order.ManualPriority);
        pilot.SetOrder(holdOrder, isNewOrder: true, speak: false, force: true);
        SendToClients(holdOrder, pilot);
        Hold(steering, lineUpPosition);
        Say(pilot, DockingText, target.Item.Submarine);
    }

    /// <summary>
    /// Why the bot can't start an approach right now, or null when it can (then with the ports and where to line up).
    /// The text is for the debug command.
    /// </summary>
    private static string? WhyNot(Character pilot, Order order, Steering steering, out DockingPort source, out DockingPort target, out Vector2 lineUpPosition)
    {
        source = target = null!;
        lineUpPosition = default;
        // Only once the bot is at the terminal with the autopilot on its way: before that the terminal still shows
        // whatever it was set to last.
        if (pilot.SelectedItem != steering.Item) { return "not at the terminal"; }
        if (!steering.AutoPilot || steering.MaintainPos) { return "the autopilot isn't navigating"; }
        bool toEnd = order.Option == ToDestination;
        if (steering.LevelEndSelected != toEnd || steering.LevelStartSelected == toEnd) { return "the autopilot is set to the other end"; }

        Submarine? outpost = toEnd ? Level.Loaded.EndOutpost : Level.Loaded.StartOutpost;
        if (outpost == null) { return "no outpost at that end of the level"; }
        Submarine? sub = ControlledSub(steering);
        if (sub == null) { return "the terminal steers another sub"; }
        if (sub.DockedTo.Contains(outpost)) { return "already docked there"; }
        if (!FindPorts(steering, sub, outpost, out source, out target))
        {
            int own = steering.DockingSources.Count(port => !port.Docked && !port.IsHorizontal && port.Item.Submarine == sub);
            int theirs = DockingPort.List.Count(port => !port.Docked && !port.IsHorizontal && port.Item.Submarine == outpost);
            return $"no pair of ports fits: {steering.DockingSources.Count} wired to the terminal's Dock button, {own} of them free hatches of this sub, {theirs} free hatches at {outpost.Info.Name}";
        }
        // Lining up happens below the outpost's port; from above, the outpost itself would be in the way.
        if (target.Item.WorldPosition.Y < source.Item.WorldPosition.Y) { return "the sub is above the outpost's port"; }

        lineUpPosition = LineUpPosition(source, target);
        float range = ModSettings.Helm.DockRange.Value * 100f;
        float distance = Vector2.Distance(sub.WorldPosition, lineUpPosition);
        if (distance > range) { return $"{distance / 100f:0} m from the port, the approach starts at {range / 100f:0} m"; }
        // "Maintain position" steers straight at its position and knows no walls: only with open water in between.
        if (!steering.CanSeePosition(lineUpPosition)) { return $"{distance / 100f:0} m from the port, something is in the way"; }
        return null;
    }

    /// <summary>One step of an approach. Returns why it is over (docked, called off, no longer possible), or null while it goes on.</summary>
    private static string? Continue(Steering steering, Approach approach)
    {
        Character pilot = approach.Pilot;
        DockingPort source = approach.Source;
        DockingPort target = approach.Target;
        double now = Timing.TotalTime;

        if (steering.Item.Removed || source.Item.Removed || target.Item.Removed) { return "the terminal or a port is gone"; }
        Submarine? sub = ControlledSub(steering);
        Submarine? outpost = target.Item.Submarine;
        if (sub == null || outpost == null) { return "the sub or the outpost is gone"; }
        if (source.Docked)
        {
            if (source.DockingTarget == target) { Say(pilot, DockedText, outpost); }
            return "docked";
        }
        if (target.Docked) { return "the outpost's port is taken"; }
        if (pilot.Removed || pilot.IsDead) { return "the pilot is gone"; }
        // A new order, or the autopilot switched off or sent elsewhere at the terminal: the players have taken over.
        Order? order = pilot.GetCurrentOrderWithTopPriority();
        if (order == null || order.Identifier != OrderIdentifier || order.Option != MaintainPosition || order.TargetItemComponent != steering) { return "the pilot has another order"; }
        if (!ModSettings.Helm.Dock.Value)
        {
            // Switched off in the middle of an approach: the bot gets back the order the approach replaced, and the
            // trip goes on as in the unmodded game. Left on "maintain position", the sub would stay where it is.
            Resume(pilot, order, steering, approach);
            return "switched off";
        }
        if (!steering.AutoPilot || !steering.MaintainPos)
        {
            // The bot's AI changes objectives on its own clock: for a moment after the order changed, the old
            // "navigate" objective still runs and sets the autopilot back to the level's end. After that moment a
            // changed autopilot means someone at the terminal.
            if (now - approach.Started > HandOverSeconds) { return "the autopilot was changed at the terminal"; }
            Hold(steering, approach.Phase == Phase.LineUp ? LineUpPosition(source, target) : DockingPort.GetSubPositionForDockingFromBelow(source, target));
            return null;
        }
        if (pilot.SelectedItem == steering.Item)
        {
            approach.LastAtHelm = now;
        }
        else if (now - approach.LastAtHelm > AwaySeconds)
        {
            return "the pilot left the terminal";
        }
        else
        {
            // Away for a moment: the autopilot keeps holding the last position by itself.
            return null;
        }

        bool mayDock = ModSettings.Helm.DockInCampaign.Value || GameMain.GameSession?.Campaign == null;
        if (approach.Phase != Phase.Holding && now - approach.TryStarted > ModSettings.Helm.DockTimeout.Value)
        {
            // Something is in the way, or the current is too strong. The sub stays where it is, on "maintain position".
            Hold(steering, sub.WorldPosition);
            Say(pilot, GaveUpText, outpost);
            return "gave up after the time limit";
        }

        Vector2 dockPosition = DockingPort.GetSubPositionForDockingFromBelow(source, target);
        Vector2 offset = dockPosition - sub.WorldPosition;
        float alignedDistance = Math.Max(source.DistanceTolerance.X * AlignedShare, 8f);

        if (approach.Phase == Phase.LineUp && Math.Abs(offset.X) <= alignedDistance)
        {
            approach.Phase = Phase.Rise;
        }
        else if (approach.Phase != Phase.LineUp && Math.Abs(offset.X) > source.DistanceTolerance.X * 2f)
        {
            // Pushed aside: down and line up again instead of scraping along the outpost. A sub that was waiting
            // for the players gets the full time again.
            if (approach.Phase == Phase.Holding) { approach.TryStarted = now; }
            approach.Phase = Phase.LineUp;
        }
        Hold(steering, approach.Phase == Phase.LineUp ? LineUpPosition(source, target) : dockPosition);

        bool portsMeet = Math.Abs(source.Item.WorldPosition.X - target.Item.WorldPosition.X) < source.DistanceTolerance.X
            && Math.Abs(source.Item.WorldPosition.Y - target.Item.WorldPosition.Y) < source.DistanceTolerance.Y;
        if (!portsMeet) { return null; }

        if (!mayDock)
        {
            // In a campaign docking leaves the level: that stays the players' decision. The sub waits in place, where
            // the terminal's Dock button works.
            approach.Phase = Phase.Holding;
            if (!approach.SaidReady)
            {
                approach.SaidReady = true;
                Say(pilot, ReadyText, outpost);
            }
            return null;
        }
        if (now - approach.LastSignal >= SignalIntervalSeconds)
        {
            approach.LastSignal = now;
            // What the terminal's Dock button sends. With the bot as sender the port takes it as a crew member's
            // decision; without one it asks the players first (vanilla's guard against wiring that docks by itself).
            // (The game's own constructor for this is internal; these are its values.)
            steering.Item.SendSignal(new Signal { value = "1", sender = pilot, strength = 1f }, "toggle_docking");
        }
        return null;
    }

    /// <summary>Undoes what starting the approach did: the order and the autopilot navigate again.</summary>
    private static void Resume(Character pilot, Order order, Steering steering, Approach approach)
    {
        Order navigate = order.WithOption(approach.Option).WithManualPriority(order.ManualPriority);
        pilot.SetOrder(navigate, isNewOrder: true, speak: false, force: true);
        SendToClients(navigate, pilot);
        // The approach set the autopilot to hold a position, so it also sets it back. (Vanilla's objective only
        // does that for an order a player gave.)
        if (approach.Option == Back) { steering.SetDestinationLevelStart(); } else { steering.SetDestinationLevelEnd(); }
        SendToClients(steering);
    }

    /// <summary>
    /// The sub's free docking port and the outpost's that it fits: both vertical, the sub's facing up, the outpost's not.
    /// </summary>
    private static bool FindPorts(Steering steering, Submarine sub, Submarine outpost, out DockingPort source, out DockingPort target)
    {
        source = target = null!;
        float closest = float.MaxValue;
        // Only ports the terminal's docking button reaches: the signal goes through its wiring.
        foreach (DockingPort sourcePort in steering.DockingSources)
        {
            if (sourcePort.Docked || sourcePort.IsHorizontal || sourcePort.Item.Removed || sourcePort.Item.Submarine != sub) { continue; }
            if (sourcePort.Item.Condition <= 0f) { continue; }
            // From below only: the port has to face up (where the game can't tell, one on the sub's upper side).
            int sourceDir = sourcePort.GetDir();
            if (sourceDir < 0 || (sourceDir == 0 && sourcePort.Item.WorldPosition.Y < sub.WorldPosition.Y)) { continue; }
            foreach (DockingPort targetPort in DockingPort.List)
            {
                if (targetPort.Docked || targetPort.IsHorizontal || targetPort.Item.Removed || targetPort.Item.Submarine != outpost) { continue; }
                // (An outpost's port is "non-interactable" like everything there; that says nothing about docking.)
                if (sourceDir == targetPort.GetDir()) { continue; }
                float distance = Vector2.DistanceSquared(sourcePort.Item.WorldPosition, targetPort.Item.WorldPosition);
                if (distance >= closest) { continue; }
                closest = distance;
                source = sourcePort;
                target = targetPort;
            }
        }
        return source != null;
    }

    /// <summary>Where the sub waits below the outpost's port until it is straight under it.</summary>
    private static Vector2 LineUpPosition(DockingPort source, DockingPort target)
    {
        return DockingPort.GetSubPositionForDockingFromBelow(source, target) - Vector2.UnitY * StandOff;
    }

    private static void Hold(Steering steering, Vector2 position)
    {
        if (!steering.MaintainPos || !steering.AutoPilot)
        {
            steering.AutoPilot = true;
            steering.MaintainPos = true;
        }
        if (steering.PosToMaintain is not Vector2 current || Vector2.DistanceSquared(current, position) > 1f)
        {
            steering.PosToMaintain = position;
            SendToClients(steering);
        }
    }

    /// <summary>
    /// The sub the terminal steers: its own. A terminal that steers another sub through sonar transducers (a drone's
    /// remote control) is left alone; which sub that is, is the terminal's private matter.
    /// </summary>
    private static Submarine? ControlledSub(Steering steering)
    {
        // The sonar's type isn't public; its "UseTransducers" property is readable like any other the editor shows.
        foreach (ItemComponent component in steering.Item.Components)
        {
            if (component.SerializableProperties.TryGetValue(UseTransducersProperty, out SerializableProperty? property)
                && property.GetValue(component) is true)
            {
                return null;
            }
        }
        return steering.Item.Submarine;
    }

    /// <summary>Clients draw the autopilot's state and the held position on the terminal.</summary>
    private static void SendToClients(Steering steering)
    {
#if SERVER
        steering.Item.CreateServerEvent(steering);
#endif
    }

    private static void Say(Character pilot, string textTag, Submarine? outpost)
    {
        if (pilot.Removed || pilot.IsDead || outpost == null) { return; }
        string line = TextManager.GetWithVariable(textTag, "[name]", outpost.Info.Name).Value;
        pilot.Speak(line, identifier: textTag.ToIdentifier(), minDurationBetweenSimilar: 30f);
    }

    /// <summary>Tells the clients about the changed order, so their crew list shows it (see TurretSwitching).</summary>
    private static void SendToClients(Order order, Character pilot)
    {
#if SERVER
        GameMain.Server?.SendOrderChatMessage(new OrderChatMessage(order, string.Empty, pilot, pilot));
#endif
    }

    /// <summary>Forgets every approach; called at round end and when the plugin unloads.</summary>
    public static void Clear()
    {
        approaches.Clear();
        nextCheckTime = 0.0;
        lastEnded = null;
    }

    /// <summary>
    /// For the debug command: the number of approaches, each with its phase and how far the ports are apart, how the
    /// last one ended, and for a bot that is navigating why none has started.
    /// </summary>
    public static IEnumerable<string> Describe()
    {
        yield return $"Docking approaches: {approaches.Count}";
        foreach (var (steering, approach) in approaches)
        {
            Vector2 apart = approach.Target.Item.WorldPosition - approach.Source.Item.WorldPosition;
            yield return $"{approach.Pilot.Name}: {approach.Phase} to {approach.Target.Item.Submarine?.Info.Name}, ports apart x {apart.X:0} y {apart.Y:0}";
        }
        if (lastEnded != null) { yield return $"Last ended: {lastEnded}"; }
        if (Level.Loaded == null) { yield break; }
        if (!ModSettings.Helm.Dock.Value)
        {
            yield return "Docking is switched off in the settings.";
            yield break;
        }
        foreach (Character character in Character.CharacterList)
        {
            if (character.Removed || character.IsDead || !character.IsBot || !character.IsOnPlayerTeam) { continue; }
            Order? order = character.GetCurrentOrderWithTopPriority();
            if (order == null || order.Identifier != OrderIdentifier || order.TargetItemComponent is not Steering steering) { continue; }
            if (approaches.ContainsKey(steering) || (order.Option != ToDestination && order.Option != Back)) { continue; }
            yield return $"{character.Name}: waiting, {WhyNot(character, order, steering, out _, out _, out _) ?? "about to start"}";
        }
    }
}
