using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Barotrauma;
using Microsoft.Xna.Framework;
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
            "client it starts a singleplayer round from the main menu. Supported modes: sandbox (default), mission and, " +
            "on a server, pvp. Campaigns are not supported. In mission and pvp mode, \"mission\" picks the " +
            "mission by prefab identifier (e.g. killhammerhead, crawlernest, quartzcollection, beacon) and \"mission_type\" " +
            "lets the game choose among one type (Monster, Nest, Mineral, Beacon, ...); without them the game picks from the " +
            "server's mission types (a client has none and needs one of the two). The result lists the round's missions. " +
            "Loading takes 5 to 30 s. " +
            "On both, the whole crew are bots unless a client is asked for \"control\": \"first\". " +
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
              "difficulty":{"type":"number","minimum":0,"maximum":100,"description":"Level difficulty. 0 keeps monsters away from most tests."},
              "mission":{"type":"string","description":"Mission mode (and pvp on a server): mission prefab identifier. The round has exactly this mission, whatever the difficulty. The same level_seed with the same mission gives the same round."},
              "mission_type":{"type":"string","description":"Mission mode (and pvp on a server), instead of mission: a mission type (Monster, Nest, Mineral, Beacon, Salvage, Cargo, ...). The game picks a mission of this type from the level seed and the difficulty, as it does from the server's mission types."},
              "level_data":{"type":"string","description":"Sandbox only. A <Level .../> element as level_snapshot returns it or a campaign save stores it (seed, biome, type, difficulty, size, generationparams, initialdepth): builds that exact level instead of a random one from level_seed. Not with level_seed or difficulty."},
              "mirror":{"type":"boolean","default":false,"description":"With level_data: build the level mirrored, as a campaign does when it travels a connection backwards (level_snapshot reports it)."},
              "control":{"type":"string","enum":["none","first"],"default":"none","description":"Client only. none: nobody is player-controlled, the whole crew are bots and the camera is free (what the console command freecam does), like a round on a server. first: the first crew member is the player's character, as in the game's own quick start; it does not act by itself and ignores orders."},
              "sub_position":{"type":"object","properties":{"x":{"type":"number"},"y":{"type":"number"}},"required":["x","y"],"description":"World position to move the main submarine to once the round is loaded, e.g. the one level_snapshot reported. Combine with lock_sub to keep it there."}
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
        LevelData? level = ParseLevelData(args);
        Vector2? subPosition = ParsePosition(args, "sub_position");
        (MissionPrefab? mission, Identifier missionType) = ParseMission(args);

        long started = Stopwatch.GetTimestamp();
        requestedLevel = level;
        requestedMirror = level != null && (Args.Bool(args, "mirror") ?? false);
        requestedMission = mission;
        requestedMissionType = missionType;
        try
        {
            // On a client the whole round loads inside this call; on a server it only starts the loading.
            MainThread.BlockingUntilNextUpdate("round_start is loading a round");
            BeginStart(args, jobs);
        }
        catch
        {
            ClearRequests();
            throw;
        }

        while (!GameState.RoundRunning)
        {
            if (StartFailure() is { } failure)
            {
                ClearRequests();
                throw new ToolException("The round did not start: " + failure + " See logs_tail with min_level=error.");
            }
            if (Stopwatch.GetElapsedTime(started).TotalSeconds > StartTimeoutSeconds)
            {
                ClearRequests();
                throw new ToolException($"The round did not start within {StartTimeoutSeconds:0} s. See logs_tail.");
            }
            yield return null;
        }

        // One more update, so everything created at round start (crew, their items) is in place.
        yield return null;

        ClearRequests();
        if (subPosition is { } position)
        {
            if (Submarine.MainSub is not { } mainSub)
            {
                throw new ToolException("The round started without a main submarine, so sub_position could not be applied. Call round_end.");
            }
            mainSub.SetPosition(position);
            mainSub.Velocity = Vector2.Zero;
        }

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
        List<Mission> missions = GameMain.GameSession?.GameMode?.Missions.ToList() ?? [];
        if (mission != null && missions.All(m => m.Prefab != mission))
        {
            throw new ToolException($"The round started, but its missions are [{string.Join(", ", missions.Select(m => m.Prefab.Identifier))}] instead of {mission.Identifier}. Call round_end.");
        }
        if (!missionType.IsEmpty && missions.All(m => m.Prefab.Type != missionType))
        {
            throw new ToolException($"The round started, but no mission is of the type {missionType} (missions: [{string.Join(", ", missions.Select(m => $"{m.Prefab.Identifier} ({m.Prefab.Type})"))}]). Call round_end.");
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
        MainThread.BlockingUntilNextUpdate("round_end is ending the round");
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

    /// <summary>
    /// The level round_start is building from "level_data", until the round has loaded. The game has no setting for a
    /// whole level: the server only takes a seed and a difficulty and picks biome, size and generation parameters from
    /// the seed. Both start paths therefore hand this LevelData to <c>GameSession.StartRound(LevelData, bool)</c>
    /// themselves (on a server through a patch of the seed overload).
    /// </summary>
    private static LevelData? requestedLevel;

    /// <summary>Whether <see cref="requestedLevel"/> is built mirrored.</summary>
    private static bool requestedMirror;

    /// <summary>
    /// The mission round_start asked for, until the round has loaded. The server has no setting for one mission, only for
    /// the mission types it picks from; <c>LoadRandomMissionPatch</c> (server) hands this prefab to the game instead.
    /// </summary>
    private static MissionPrefab? requestedMission;

    /// <summary>The one mission type round_start asked for, until the round has loaded. Empty: the server's own types.</summary>
    private static Identifier requestedMissionType = Identifier.Empty;

    private static void ClearRequests()
    {
        requestedLevel = null;
        requestedMission = null;
        requestedMissionType = Identifier.Empty;
    }

    /// <summary>
    /// Reads "mission" and "mission_type" and checks them against what the game mode can play, so a wrong name fails
    /// here instead of the game falling back to a random mission (MissionMode only warns).
    /// </summary>
    private static (MissionPrefab? Mission, Identifier Type) ParseMission(JsonObject args)
    {
        string? missionName = Args.Str(args, "mission");
        string? typeName = Args.Str(args, "mission_type");
        if (missionName == null && typeName == null) { return (null, Identifier.Empty); }
        if (missionName != null && typeName != null) { throw new ToolException("Pass \"mission\" or \"mission_type\", not both."); }

        Identifier mode = (Args.Str(args, "mode") ?? "sandbox").ToIdentifier();
        Dictionary<Identifier, Type>? classes =
            GameModePreset.List.Find(p => p.Identifier == mode)?.GameModeType is { } modeType
                ? modeType == typeof(CoOpMode) ? MissionPrefab.CoOpMissionClasses
                : modeType == typeof(PvPMode) ? MissionPrefab.PvPMissionClasses
                : null
                : null;
        if (classes == null)
        {
            throw new ToolException($"\"mission\" and \"mission_type\" need \"mode\": \"mission\" (or \"pvp\"), not \"{mode}\".");
        }

        bool Playable(MissionPrefab p) => IsPlayableHere(p, classes);
        string PlayableList() => string.Join(", ", MissionPrefab.Prefabs.Where(Playable).Select(p => p.Identifier.Value).Order());

        if (missionName != null)
        {
            if (!MissionPrefab.Prefabs.TryGet(missionName.ToIdentifier(), out MissionPrefab? prefab))
            {
                throw new ToolException($"No mission \"{missionName}\". Missions of this mode: {PlayableList()}.");
            }
            if (!Playable(prefab))
            {
                string why = prefab.CampaignOnly ? "a campaign mission"
                    : prefab.SingleplayerOnly && GameState.Target == "server" ? "a singleplayer mission"
                    : prefab.MultiplayerOnly && GameState.Target == "client" ? "a multiplayer mission"
                    : $"a {prefab.MissionClass.Name}, which the {mode} mode does not play";
                throw new ToolException($"Mission {prefab.Identifier} is {why}. Missions of this mode: {PlayableList()}.");
            }
            return (prefab, Identifier.Empty);
        }

        Identifier type = typeName!.ToIdentifier();
        if (!MissionPrefab.Prefabs.Any(p => p.Type == type && Playable(p)))
        {
            throw new ToolException($"No mission of the type \"{typeName}\" in this mode. Types: {string.Join(", ", MissionPrefab.Prefabs.Where(Playable).Select(p => p.Type.Value).Distinct().Order())}.");
        }
        return (null, type);
    }

    /// <summary>
    /// Reads "level_data", the &lt;Level&gt; element a campaign save stores per connection and LevelData.Save writes.
    /// Unknown biomes and generation parameters fail here: the game would quietly fall back to the first ones it
    /// knows and build a different level.
    /// </summary>
    private static LevelData? ParseLevelData(JsonObject args)
    {
        if (Args.Str(args, "level_data") is not { Length: > 0 } xml)
        {
            if (Args.Bool(args, "mirror") == true) { throw new ToolException("\"mirror\" needs \"level_data\"."); }
            return null;
        }
        if (Args.Has(args, "level_seed") || Args.Has(args, "difficulty"))
        {
            throw new ToolException("\"level_data\" already holds the seed and the difficulty: leave out \"level_seed\" and \"difficulty\".");
        }
        if (!string.Equals(Args.Str(args, "mode") ?? "sandbox", "sandbox", StringComparison.OrdinalIgnoreCase))
        {
            throw new ToolException("\"level_data\" works in the sandbox mode only: missions build their own level around the mission.");
        }

        XElement element;
        try
        {
            element = XElement.Parse(xml);
        }
        catch (System.Xml.XmlException e)
        {
            throw new ToolException($"\"level_data\" is not valid XML: {e.Message}");
        }
        if (!element.Name.LocalName.Equals("level", StringComparison.OrdinalIgnoreCase))
        {
            throw new ToolException($"\"level_data\" must be a <Level> element, not <{element.Name.LocalName}>.");
        }
        if (string.IsNullOrEmpty(element.GetAttributeString("seed", "")))
        {
            throw new ToolException("\"level_data\" has no seed attribute.");
        }

        Identifier biome = element.GetAttributeIdentifier("biome", Identifier.Empty);
        if (!Biome.Prefabs.Any(b => b.Identifier == biome || (!b.OldIdentifier.IsEmpty && b.OldIdentifier == biome)))
        {
            throw new ToolException($"Unknown biome \"{biome}\" in \"level_data\". Is the content package that adds it enabled?");
        }
        Identifier generationParams = element.GetAttributeIdentifier("generationparams", Identifier.Empty);
        if (!LevelGenerationParams.LevelParams.Any(l => l.Identifier == generationParams || (!l.OldIdentifier.IsEmpty && l.OldIdentifier == generationParams)))
        {
            throw new ToolException($"Unknown level generation parameters \"{generationParams}\" in \"level_data\". Is the content package that adds them enabled?");
        }
        return new LevelData(element);
    }

    /// <summary>Whether this side can play the mission outside a campaign: a server no singleplayer ones, a client no multiplayer ones.</summary>
    private static bool IsPlayableHere(MissionPrefab prefab, Dictionary<Identifier, Type> classes)
        => !prefab.CampaignOnly
#if SERVER
            && !prefab.SingleplayerOnly
#else
            && !prefab.MultiplayerOnly
#endif
            && classes.ContainsValue(prefab.MissionClass);

    private static Vector2? ParsePosition(JsonObject args, string name)
    {
        if (Args.Obj(args, name) is not { } obj) { return null; }
        if (Args.Num(obj, "x") is not { } x || Args.Num(obj, "y") is not { } y)
        {
            throw new ToolException($"\"{name}\" needs numbers \"x\" and \"y\".");
        }
        return new Vector2((float)x, (float)y);
    }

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
