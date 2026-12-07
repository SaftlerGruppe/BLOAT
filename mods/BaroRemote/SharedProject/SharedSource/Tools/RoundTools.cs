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
            "Fails if a round is already running: call round_end first.",
            """
            {"type":"object","properties":{
              "mode":{"type":"string","default":"sandbox","description":"Game mode identifier."},
              "submarine":{"type":"string","description":"Submarine name, e.g. Dugong. Default: the currently selected one (server) or Dugong (client)."},
              "level_seed":{"type":"string","description":"Level seed. The same seed gives the same level. Default: random."},
              "bots":{"type":"integer","minimum":0,"maximum":16,"default":3,"description":"Number of AI crew members."},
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

    private static partial void BeginStart(JsonObject args);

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

        long started = Stopwatch.GetTimestamp();
        BeginStart(args);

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

        JsonObject state = GameState.Capture();
        var crew = new JsonArray();
        foreach (Character character in Character.CharacterList.Where(c => c.TeamID == CharacterTeamType.Team1 && c.IsHuman))
        {
            crew.Add(Entities.Summary(character));
        }
        state["crew"] = crew;
        state["load_seconds"] = JsonUtil.R(Stopwatch.GetElapsedTime(started).TotalSeconds, 1);
        yield return new ToolResult(state);
    }

    public static IEnumerator<ToolResult?> End(JsonObject args)
    {
        if (!GameState.RoundRunning)
        {
            throw new ToolException("No round is running.");
        }

        long started = Stopwatch.GetTimestamp();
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
