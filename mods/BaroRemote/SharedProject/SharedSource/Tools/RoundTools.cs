using System.Diagnostics;
using System.Text.Json.Nodes;
using Barotrauma;
using BaroRemote.Core;

namespace BaroRemote.Tools;

/// <summary>
/// Starts and ends rounds. The server part and the singleplayer part live in the
/// ServerProject and the ClientProject (<c>RoundToolsServer.cs</c>, <c>RoundToolsClient.cs</c>).
/// </summary>
public static partial class RoundTools
{
    /// <summary>Real seconds a round may take to load before round_start gives up.</summary>
    private const double StartTimeoutSeconds = 180;

    public const int DefaultBots = 3;

    public static ToolDef[] Create() =>
    [
        ToolDef.Async(
            "round_start",
            "Starts a new round and returns when it is loaded, with the game state and the crew (entity ids, names, jobs). " +
            "On a dedicated server this starts a multiplayer round from the lobby with AI crew, no players needed; on a " +
            "client it starts a singleplayer sandbox round from the main menu. Supported modes: sandbox (default) and, " +
            "on a server, mission and pvp. Campaigns are not supported. Loading takes 5 to 30 s. " +
            "Bot jobs are random unless \"jobs\" names them. A submarine nobody steers drifts (the Dugong rose about " +
            "100 m in a minute), which breaks tests that depend on positions or on paths outside the hull: pass lock_sub " +
            "for those. Fails if a round is already running: call round_end first.",
            """
            {"type":"object","properties":{
              "mode":{"type":"string","default":"sandbox","description":"Game mode identifier."},
              "submarine":{"type":"string","description":"Submarine name, e.g. Dugong. Default: the currently selected one (server) or Dugong (client)."},
              "level_seed":{"type":"string","description":"Level seed. The same seed gives the same level. Default: random."},
              "bots":{"type":"integer","minimum":0,"maximum":16,"default":3,"description":"Number of AI crew members. Default with \"jobs\": one per job."},
              "jobs":{"type":"array","items":{"type":"string"},"description":"Job identifiers for the bots, in crew order (captain, engineer, mechanic, securityofficer, medicaldoctor, assistant, or a modded job): the first bot gets the first job. Bots beyond the list get the game's own choice."},
              "lock_sub":{"type":"boolean","default":false,"description":"Hold the main submarine in place for the whole round, like the vanilla console cheats lockx and locky. The lock ends with the round."},
              "difficulty":{"type":"number","minimum":0,"maximum":100,"description":"Level difficulty. 0 keeps monsters away from most tests."}
            },"additionalProperties":false}
            """,
            Start, mutating: true, maxSeconds: StartTimeoutSeconds),

        ToolDef.Async(
            "round_end",
            "Ends the running round and returns when the game is back in the lobby (server) or the main menu (client). " +
            "Nothing is saved. Entity ids are invalid afterwards.",
            """{"type":"object","properties":{},"additionalProperties":false}""",
            End, mutating: true, maxSeconds: 60),
    ];

    /// <param name="jobs">Jobs for the first bots, in crew order. Empty: the game chooses.</param>
    private static partial void BeginStart(JsonObject args, IReadOnlyList<JobPrefab> jobs);

    /// <summary>Null while the round is still loading, otherwise why it did not start (empty = it did).</summary>
    private static partial string? StartFailure();

    private static partial void BeginEnd();

    private static partial bool EndFinished();

    public static IEnumerator<ToolResult?> Start(JsonObject args)
    {
        if (GameState.RoundRunning)
        {
            throw new ToolException("A round is already running. Call round_end first.");
        }

        IReadOnlyList<JobPrefab> jobs = ParseJobs(args);
        bool lockSub = Args.Bool(args, "lock_sub") ?? false;
        if (jobs.Count > 0 && !Args.Has(args, "bots")) { args["bots"] = jobs.Count; }

        long started = Stopwatch.GetTimestamp();
        BeginStart(args, jobs);

        while (!GameState.RoundRunning)
        {
            if (StartFailure() is { } failure)
            {
                throw new ToolException("The round did not start: " + failure + " See logs_tail with min_level=error.");
            }
            if (Stopwatch.GetElapsedTime(started).TotalSeconds > StartTimeoutSeconds)
            {
                throw new ToolException($"The round did not start within {StartTimeoutSeconds:0} s. See logs_tail.");
            }
            yield return null;
        }

        // One more update, so everything created at round start (crew, their items) is in place.
        yield return null;

        // GameSession.StartRound clears both locks, so this has to come after loading.
        if (lockSub) { SetSubLock(true); }

        JsonObject state = GameState.Capture();
        var crew = new JsonArray();
        foreach (Character character in Character.CharacterList.Where(c => c.TeamID == CharacterTeamType.Team1 && c.IsHuman))
        {
            crew.Add(Entities.Summary(character));
        }
        state["crew"] = crew;
        state["load_seconds"] = JsonUtil.R(Stopwatch.GetElapsedTime(started).TotalSeconds, 1);
        if (jobs.Count > 0)
        {
            string[] got = crew.Select(c => c?["job"]?.ToString() ?? "").Take(jobs.Count).ToArray();
            string[] wanted = jobs.Select(j => j.Identifier.Value).ToArray();
            if (!got.SequenceEqual(wanted, StringComparer.OrdinalIgnoreCase))
            {
                throw new ToolException($"The round started, but the crew's jobs are [{string.Join(", ", got)}] instead of [{string.Join(", ", wanted)}]. Call round_end.");
            }
        }
        yield return new ToolResult(state);
    }

    public static IEnumerator<ToolResult?> End(JsonObject args)
    {
        if (!GameState.RoundRunning)
        {
            throw new ToolException("No round is running.");
        }

        long started = Stopwatch.GetTimestamp();
        SetSubLock(false);
        BeginEnd();
        while (!EndFinished())
        {
            if (Stopwatch.GetElapsedTime(started).TotalSeconds > 45)
            {
                throw new ToolException("The round did not end within 45 s. See logs_tail.");
            }
            yield return null;
        }
        yield return new ToolResult(GameState.Capture());
    }

    /// <summary>True while this plugin holds the submarine in place.</summary>
    private static bool subLocked;

    /// <summary>
    /// <c>Submarine.LockX</c> and <c>LockY</c> are the static flags behind the vanilla cheats
    /// "lockx" and "locky". They outlive a round unless someone clears them, so the plugin clears
    /// what it set: at round_end, and when it unloads.
    /// </summary>
    private static void SetSubLock(bool locked)
    {
        if (!locked && !subLocked) { return; }
        Submarine.LockX = Submarine.LockY = locked;
        subLocked = locked;
    }

    public static void ReleaseSubLock() => SetSubLock(false);

    private static List<JobPrefab> ParseJobs(JsonObject args)
    {
        var jobs = new List<JobPrefab>();
        foreach (JsonNode? node in Args.Arr(args, "jobs") ?? [])
        {
            string name = node?.ToString() ?? "";
            if (!JobPrefab.Prefabs.TryGet(name.ToIdentifier(), out JobPrefab? job))
            {
                throw new ToolException($"No job \"{name}\". Jobs: {string.Join(", ", JobPrefab.Prefabs.Where(j => !j.HiddenJob).Select(j => j.Identifier.Value))}.");
            }
            jobs.Add(job);
        }
        if (jobs.Count > 16) { throw new ToolException("At most 16 jobs."); }
        return jobs;
    }

    private static SubmarineInfo FindSubmarine(string name)
    {
        SubmarineInfo? sub = SubmarineInfo.SavedSubmarines.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && s.Type == SubmarineType.Player);
        if (sub != null) { return sub; }

        string[] names = SubmarineInfo.SavedSubmarines
            .Where(s => s.Type == SubmarineType.Player && !s.HasTag(SubmarineTag.Shuttle) && !s.HasTag(SubmarineTag.HideInMenus))
            .Select(s => s.Name).Distinct().Order().Take(60).ToArray();
        throw new ToolException($"No submarine named \"{name}\". Available: {string.Join(", ", names)}.");
    }
}
