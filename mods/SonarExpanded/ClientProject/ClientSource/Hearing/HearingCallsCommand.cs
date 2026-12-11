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
/// <para>
/// Hearing only runs while a terminal's panel is open (<see cref="SonarExpandedConsole"/>). A scripted test that does
/// not open it can use <c>drive</c>: one update of the first nav terminal of the main submarine, the call a panel makes
/// every frame while it is open, noting which hidden creatures that terminal hears. Nothing is changed in the game; it
/// only makes the same calls a listening crew member would.
/// </para>
/// <para>
/// Issue 52 (the annotation follows the waterfall): <c>aim &lt;species&gt;</c> turns the sonar's ring onto the nearest
/// contact of that species (local UI state, as a drag on the ring does), and the report ends with the <c>TRUTH</c>
/// lines, which check that what the mod marks and names is what the waterfall draws. A scenario that opens the nav
/// terminal for real lets the panel drive the hearing and the waterfall every frame.
/// </para>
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
        "main submarine's nav terminal. 'aim <species>' turns the sonar's ring onto the nearest contact of that species. " +
        "The report ends with the TRUTH lines: what the hydrophones mark and name against what the waterfall draws.";

    /// <summary>The terminal <c>drive</c> updates last, whose contacts the report shows.</summary>
    private static HearingModel? driven;

    /// <summary>Hidden creatures that the driven terminal heard at some drive this round (a call is only heard for a moment).</summary>
    private static readonly HashSet<Character> everHeard = new();

    public static void Run(string[] args)
    {
        if (args.Length > 0 && args[0] == "drive") { Drive(); }
        else if (args.Length > 0 && args[0] == "aim") { Aim(string.Join(' ', args.Skip(1))); }
        else { Report(); }
    }

    /// <summary>Forgets the driven terminal and what it heard (a round ended or started).</summary>
    public static void Reset()
    {
        driven = null;
        everHeard.Clear();
        TruthRecords.Clear();
    }

    /// <summary>The first nav terminal of the main submarine that has the hydrophones.</summary>
    private static bool FindTerminal(out SonarExpandedConsole console, out Sonar sonar)
    {
        foreach (Item item in Item.ItemList)
        {
            if (item.Removed || item.Submarine != Submarine.MainSub) { continue; }
            if (item.GetComponent<SonarExpandedConsole>() is { } foundConsole && item.GetComponent<Sonar>() is { } foundSonar)
            {
                console = foundConsole;
                sonar = foundSonar;
                return true;
            }
        }
        console = null!;
        sonar = null!;
        return false;
    }

    private static void Drive()
    {
        if (!FindTerminal(out SonarExpandedConsole console, out Sonar sonar))
        {
            Say("DRIVE: no nav terminal with hydrophones on the main submarine.");
            return;
        }
        console.Hearing.Update(sonar, DriveStep);
        if (driven != console.Hearing) { everHeard.Clear(); }
        driven = console.Hearing;
        double now = Timing.TotalTime;
        foreach (Contact contact in driven.Contacts)
        {
            if (contact.Source is Character character && HiddenGroups.IsHidden(character) && contact.IsHeard(now)) { everHeard.Add(character); }
        }
    }

    /// <summary>
    /// Turns the ring onto the nearest creature of the species, by its true position: the living creatures of the
    /// character list and the creatures an event holds hidden at a spot, whether or not the hydrophones have a contact for
    /// it now (a creature that is never heard has a contact only for the length of one call).
    /// </summary>
    private static void Aim(string species)
    {
        if (!FindTerminal(out SonarExpandedConsole console, out Sonar sonar))
        {
            Say("AIM: no nav terminal with hydrophones on the main submarine.");
            return;
        }
        Vector2 origin = sonar.GetTransducerPos();
        Character? nearest = null;
        float nearestDistance = float.MaxValue;
        foreach (Character character in Character.CharacterList)
        {
            if (character.Removed || character.IsDead || character.IsHuman) { continue; }
            Consider(character, species, origin, ref nearest, ref nearestDistance);
        }
        foreach ((Character character, HiddenGroups.Spot _) in HiddenGroups.Spots)
        {
            if (character.Removed || character.IsDead) { continue; }
            Consider(character, species, origin, ref nearest, ref nearestDistance);
        }
        if (nearest == null)
        {
            Say($"AIM: no living or hidden creature of species '{species}' in the round.");
            return;
        }
        Vector2 diff = HiddenGroups.PositionOf(nearest) - origin;
        float bearing = MathF.Atan2(diff.Y, diff.X);
        // The ring is in screen orientation (Y down); the bearing is a world angle (Y up).
        sonar.SetPingDirection(new Vector2(MathF.Cos(bearing), -MathF.Sin(bearing)));
        bool hasContact = console.Hearing.Contacts.Any(contact => contact.Source == nearest);
        Say($"AIM: ring turned to {nearest.SpeciesName.Value} at {MathHelper.ToDegrees(bearing):0} degrees, {nearestDistance / 100:0} m, " +
            $"contact {(hasContact ? "yes" : "no")}, hidden {(HiddenGroups.IsHidden(nearest) ? "yes" : "no")}.");
    }

    private static void Consider(Character character, string species, Vector2 origin, ref Character? nearest, ref float nearestDistance)
    {
        if (!character.SpeciesName.Value.Equals(species, StringComparison.OrdinalIgnoreCase)) { return; }
        float distance = Vector2.Distance(HiddenGroups.PositionOf(character), origin);
        if (distance < nearestDistance)
        {
            nearest = character;
            nearestDistance = distance;
        }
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
        ReportTruth(now);
    }

    /// <summary>
    /// Issue 52: does what the hydrophones mark and name follow what the waterfall draws? The label counter is counted
    /// from what the waterfall really drew on the beam's rows (it only runs while the panel is open), not from the
    /// model's own flags, so it can fail. One <c>TRUTH SOURCE</c> line per source that had a contact this round, read from
    /// <see cref="TruthRecords"/> (a contact that is never heard exists only for the length of a call, so the live list
    /// cannot be relied on at the instant of the report). Every counted line ends with a full stop so that a test's
    /// value 0 only matches zero.
    /// </summary>
    private static void ReportTruth(double now)
    {
        bool found = FindTerminal(out SonarExpandedConsole console, out _);
        HearingModel? model = driven ?? (found ? console.Hearing : null);
        if (model == null)
        {
            Say("TRUTH: no nav terminal with hydrophones on the main submarine.");
            return;
        }
        Waterfall? waterfall = found ? console.Waterfall : null;

        Say($"TRUTH JUDGED WITH UNKNOWN ROCK: {model.UnknownRockJudged}.");
        Say($"TRUTH LABEL FRAMES: {waterfall?.LabelFrames ?? 0}.");
        Say($"TRUTH LABEL WITHOUT TRACE: {waterfall?.LabelWithoutTrace ?? 0}.");
        int lines = 0;
        foreach (TruthRecord record in TruthRecords.All)
        {
            if (++lines > 40) { break; }
            Say($"TRUTH SOURCE: {record.Species}, last {record.Distance / 100:0} m, " +
                $"rock {record.RockDb:0} dB ({record.RockCells} cells), hidden {(record.Hidden ? "yes" : "no")}, would show {(record.EverWouldShow ? "yes" : "no")}, " +
                $"showed {(record.EverShown ? "yes" : "no")}, marked {(record.EverMarked ? "yes" : "no")}, " +
                $"labelled {(record.EverLabelled ? "yes" : "no")}.");
        }
        Say(TruthRecords.AnyShownMarkedAndLabelled() ? "TRUTH SHOWN, MARKED AND LABELLED: YES" : "TRUTH SHOWN, MARKED AND LABELLED: NO");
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
