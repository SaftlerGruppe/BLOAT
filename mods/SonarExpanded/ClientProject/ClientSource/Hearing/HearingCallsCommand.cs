using Barotrauma;
using Barotrauma.Items.Components;
using SonarExpanded.Components;

namespace SonarExpanded.Hearing;

/// <summary>
/// Debug console command <c>bloat_sonarexpanded_hearingcalls</c> (local only): where the calls of the last 30 seconds
/// came from, so a test can see that creatures held hidden by an event are heard (D38) without opening the terminal.
/// </summary>
/// <remarks>
/// Hearing only runs while a terminal's panel is open (<see cref="SonarExpandedConsole"/>). A scripted test cannot open
/// it, so <c>drive</c> runs one update of the first nav terminal of the main submarine, the call a panel makes every
/// frame while it is open. Nothing is changed in the game; it only makes the same calls a listening crew member would.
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
        "creatures an event holds hidden. 'drive' first runs one hearing update of the main submarine's nav terminal.";

    public static void Run(string[] args)
    {
        if (args.Length > 0 && args[0] == "drive") { Drive(); }
        else { Report(); }
    }

    private static void Drive()
    {
        foreach (Item item in Item.ItemList)
        {
            if (item.Removed || item.Submarine != Submarine.MainSub) { continue; }
            if (item.GetComponent<SonarExpandedConsole>() is not { } console || item.GetComponent<Sonar>() is not { } sonar) { continue; }
            console.Hearing.Update(sonar, DriveStep);
            return;
        }
        Say("DRIVE: no nav terminal with hydrophones on the main submarine.");
    }

    private static void Report()
    {
        CallCounts counts = SoundEvents.CountRecent(Timing.TotalTime, WindowSeconds);
        Say($"Calls in the last {WindowSeconds:0} s: {counts.Game} from the game, {counts.Frozen} made up for frozen creatures, " +
            $"{counts.Hidden} made up for hidden creatures (from {counts.HiddenEvents} events, {counts.HiddenCreatures} creatures).");
        Say($"Hidden creatures with a spot right now: {HiddenGroups.Spots.Count}.");
        // Fixed markers for scripted tests to look for.
        Say(counts.Hidden > 0 ? "HIDDEN CALLS: YES" : "HIDDEN CALLS: NO");
        Say($"HIDDEN CALLS WITHOUT A SPOT: {counts.HiddenWithoutSpot}");
    }

    private static void Say(string text) => DebugConsole.NewMessage($"[SonarExpanded] {text}");
}
