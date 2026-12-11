using Barotrauma;
using Barotrauma.Items.Components;
using Microsoft.Xna.Framework;
using SonarExpanded.Components;

namespace SonarExpanded.Hearing;

/// <summary>
/// Debug console command <c>bloat_sonarexpanded_hearingcalls</c> (local only): where the calls of the last 30 seconds
/// came from, so a test can see that creatures held hidden by an event are heard (D38) without opening the terminal.
/// Every check is worked out when the report is made, from the game's state and the recorded calls, not from what the
/// rule decided when it made them.
/// </summary>
/// <remarks>
/// Hearing only runs while a terminal's panel is open (<see cref="SonarExpandedConsole"/>). A scripted test cannot open
/// it, so <c>drive</c> runs one update of the first nav terminal of the main submarine, the call a panel makes every
/// frame while it is open, and notes which hidden creatures that terminal hears. Nothing is changed in the game; it only
/// makes the same calls a listening crew member would.
/// </remarks>
internal static class HearingCallsCommand
{
    public const string Name = "bloat_sonarexpanded_hearingcalls";

    /// <summary>The window counted, in seconds.</summary>
    private const double WindowSeconds = 30.0;

    /// <summary>The step of one <c>drive</c>: one refresh of the hearing model.</summary>
    private const float DriveStep = 0.25f;

    public const string Help =
        "Prints where the calls of the last 30 seconds came from: the game, made up for frozen creatures, made up for " +
        "creatures an event holds hidden, with checks on the hidden ones. 'drive' first runs one hearing update of the " +
        "main submarine's nav terminal.";

    /// <summary>The terminal <c>drive</c> updates last, whose contacts the report shows.</summary>
    private static HearingModel? driven;

    /// <summary>Hidden creatures that the driven terminal heard at some drive this round (a call is only heard for a moment).</summary>
    private static readonly HashSet<Character> everHeard = new();

    public static void Run(string[] args)
    {
        if (args.Length > 0 && args[0] == "drive") { Drive(); }
        else { Report(); }
    }

    /// <summary>Forgets the driven terminal and what it heard (a round ended or started).</summary>
    public static void Reset()
    {
        driven = null;
        everHeard.Clear();
    }

    private static void Drive()
    {
        foreach (Item item in Item.ItemList)
        {
            if (item.Removed || item.Submarine != Submarine.MainSub) { continue; }
            if (item.GetComponent<SonarExpandedConsole>() is not { } console || item.GetComponent<Sonar>() is not { } sonar) { continue; }
            console.Hearing.Update(sonar, DriveStep);
            if (driven != console.Hearing) { everHeard.Clear(); }
            driven = console.Hearing;
            double now = Timing.TotalTime;
            foreach (Contact contact in driven.Contacts)
            {
                if (contact.Source is Character character && HiddenGroups.IsHidden(character) && contact.IsHeard(now)) { everHeard.Add(character); }
            }
            return;
        }
        Say("DRIVE: no nav terminal with hydrophones on the main submarine.");
    }

    private static void Report()
    {
        double now = Timing.TotalTime;
        CallCounts counts = SoundEvents.CountRecent(now, WindowSeconds);
        Say($"Calls in the last {WindowSeconds:0} s: {counts.Game} from the game, {counts.Frozen} made up for frozen creatures, " +
            $"{counts.Hidden} made up for hidden creatures (from {counts.HiddenEvents} events, {counts.HiddenCreatures} creatures).");
        Say($"Hidden creatures with a spot right now: {HiddenGroups.Spots.Count}.");
        // Fixed texts for scripted tests to look for; each ends with a full stop so that a value 0 is only ever 0.
        Say(counts.Hidden > 0 ? "HIDDEN CALLS: YES" : "HIDDEN CALLS: NO");
        Say($"HIDDEN CALLS FAR FROM THEIR SPOT: {counts.HiddenFar}.");
        Say($"HIDDEN CALLS WHOSE EVENT HAS NO SPOT NOW: {counts.HiddenNoSpotNow}.");
        Say($"HIDDEN CALLS FROM SWITCHED-OFF OR FINISHED EVENTS: {counts.HiddenSwitchedOff}.");

        int held = 0, heardNow = 0;
        if (driven != null)
        {
            foreach (Contact contact in driven.Contacts)
            {
                if (contact.Source is not Character character || !HiddenGroups.IsHidden(character)) { continue; }
                held++;
                if (contact.IsHeard(now)) { heardNow++; }
            }
        }
        Say($"HIDDEN CONTACTS ON THE DRIVEN TERMINAL: {heardNow} heard now, {held} held, {everHeard.Count} heard at some drive this round.");
        Say(everHeard.Count > 0 ? "HIDDEN CONTACTS HEARD: YES" : "HIDDEN CONTACTS HEARD: NO");

        ReportEvents(now);
    }

    /// <summary>One line per event that had hidden calls in the window.</summary>
    private static void ReportEvents(double now)
    {
        var callsByEvent = new Dictionary<MonsterEvent, int>();
        foreach (CallEvent call in SoundEvents.Events)
        {
            if (!call.IsHidden || now - call.Time > WindowSeconds) { continue; }
            callsByEvent[call.Group!] = callsByEvent.GetValueOrDefault(call.Group!) + 1;
        }

        Vector2? sub = Submarine.MainSub?.WorldPosition;
        foreach ((MonsterEvent group, int calls) in callsByEvent)
        {
            int hiddenNow = 0;
            foreach (Character member in group.Monsters)
            {
                if (member.DisabledByEvent && !member.Removed && !member.IsDead) { hiddenNow++; }
            }
            string spot = group.SpawnPos is Vector2 position
                ? $"spot {position.X / 100:0}, {position.Y / 100:0} m" + (sub is Vector2 s ? $", {Vector2.Distance(position, s) / 100:0} m from the main submarine" : "")
                : "no spot";
            Say($"HIDDEN EVENT: {group.SpawnPosType} {group.SpeciesName}, {spot}, {calls} calls in the window, {hiddenNow} members hidden now.");
        }
    }

    private static void Say(string text) => DebugConsole.NewMessage($"[SonarExpanded] {text}");
}
