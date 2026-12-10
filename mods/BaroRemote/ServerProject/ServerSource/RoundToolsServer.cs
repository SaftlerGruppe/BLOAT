using System.Text.Json.Nodes;
using Barotrauma;
using Barotrauma.Networking;
using HarmonyLib;

namespace BaroRemote.Tools;

public static partial class RoundTools
{
    /// <summary>
    /// True after round_start: the round is a test round that must not end by itself.
    /// </summary>
    /// <remarks>
    /// The server ends a round when "the whole crew is down", and with no player connected that is
    /// always true: in sandbox mode the round would stop after two minutes. While a test round runs
    /// on an empty server, <see cref="KeepEmptyRoundAlive"/> holds the server's end-round timer back.
    /// </remarks>
    private static bool holdEmptyRound;

    /// <summary>Jobs the next crew's first bots get, set by round_start for the round it starts.</summary>
    private static IReadOnlyList<JobPrefab> requestedJobs = [];

    /// <summary>
    /// The server gives its bots jobs in <c>GameServer.AssignBotJobs</c>, inside the coroutine that
    /// loads the round, and offers no setting or hook to choose them. This runs right after it and
    /// replaces the jobs of the first bots the same way vanilla set them.
    /// </summary>
    [HarmonyPatch(typeof(GameServer), nameof(GameServer.AssignBotJobs))]
    private static class AssignBotJobsPatch
    {
        private static void Postfix(List<CharacterInfo> bots, bool isPvP)
        {
            // Only for a round that round_start is starting, never for one a host starts by hand.
            if (!holdEmptyRound || requestedJobs.Count == 0) { return; }

            for (int i = 0; i < bots.Count && i < requestedJobs.Count; i++)
            {
                JobPrefab job = requestedJobs[i];
                bots[i].Job = new Job(job, isPvP, Rand.RandSync.Unsynced, Rand.Range(0, job.Variants));
            }
        }
    }

    /// <summary>
    /// The server starts a sandbox round with <c>GameSession.StartRound(levelSeed, difficulty, forceBiome: ...)</c>, which
    /// builds a random LevelData from the seed. For round_start with "level_data" this builds the requested level
    /// instead, through the game's own overload for a given LevelData (the one campaigns use).
    /// </summary>
    [HarmonyPatch(typeof(GameSession), nameof(GameSession.StartRound),
        [typeof(string), typeof(float?), typeof(LevelGenerationParams), typeof(Identifier)])]
    private static class StartRoundWithLevelDataPatch
    {
        private static bool Prefix(GameSession __instance)
        {
            // Only for a round that round_start is starting, never for one a host starts by hand.
            if (!holdEmptyRound || requestedLevel is not { } level) { return true; }

            requestedLevel = null;
            __instance.StartRound(level, requestedMirror);
            return false;
        }
    }

    /// <summary>
    /// A mission round on a server gets its mission from <c>Mission.LoadRandom</c>, picked from the lobby's mission
    /// types by the level seed (<c>MissionMode</c>, through <c>GameSession.InstantiateGameMode</c>). For round_start
    /// with "mission" this returns that prefab instead, the way the game's constructor for given mission prefabs does
    /// (<c>MissionPrefab.Instantiate</c>); with "mission_type" it narrows the types to that one, and the game still picks.
    /// The lobby's own mission types, a saved server setting, stay untouched.
    /// </summary>
    /// <remarks>
    /// MissionMode may call this twice in a row (again without the difficulty when nothing fits), so the request is
    /// cleared by round_start once the round has loaded, not here.
    /// </remarks>
    [HarmonyPatch(typeof(Mission), nameof(Mission.LoadRandom),
        [typeof(Location[]), typeof(MTRandom), typeof(bool), typeof(IEnumerable<Identifier>), typeof(bool), typeof(bool), typeof(float?)])]
    private static class LoadRandomMissionPatch
    {
        private static bool Prefix(Location[] locations, ref IEnumerable<Identifier> missionTypes, ref Mission? __result)
        {
            // Only for a round that round_start is starting, never for one a host starts by hand.
            if (!holdEmptyRound) { return true; }

            if (requestedMission is { } prefab)
            {
                __result = prefab.Instantiate(locations, Submarine.MainSub);
                return false;
            }
            if (!requestedMissionType.IsEmpty) { missionTypes = [requestedMissionType]; }
            return true;
        }
    }

    private static partial void BeginStart(JsonObject args, IReadOnlyList<JobPrefab> jobs)
    {
        if (GameMain.Server is not { } server || GameMain.NetLobbyScreen is not { } lobby)
        {
            throw new ToolException("game not ready: the server has not started yet.");
        }
        if (server.GameStarted || server.initiatedStartGame)
        {
            throw new ToolException("A round is already running or starting. Call round_end first.");
        }

        if (Args.Str(args, "control") is { } control && !control.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            throw new ToolException($"\"control\": \"{control}\" applies to a client only. On a server the whole crew are bots.");
        }

        Identifier mode = (Args.Str(args, "mode") ?? "sandbox").ToIdentifier();
        if (mode == GameModePreset.MultiPlayerCampaign.Identifier)
        {
            throw new ToolException("Campaign rounds are not supported by round_start. Use sandbox, mission or pvp.");
        }
        if (lobby.GameModes.All(m => m.Identifier != mode))
        {
            throw new ToolException($"No game mode \"{mode}\". Available: {string.Join(", ", lobby.GameModes.Select(m => m.Identifier.Value))}.");
        }

        if (Args.Str(args, "submarine") is { } subName) { lobby.SelectedSub = FindSubmarine(subName); }
        if (lobby.SelectedSub == null) { throw new ToolException("No submarine is selected. Pass \"submarine\"."); }

        lobby.SelectedModeIdentifier = mode;
        if (Args.Str(args, "level_seed") is { Length: > 0 } seed) { lobby.LevelSeed = seed; }
        // With level_data the seed only shows in the server log; StartRoundWithLevelDataPatch builds the level.
        if (requestedLevel != null) { lobby.LevelSeed = requestedLevel.Seed; }

        ServerSettings settings = server.ServerSettings;
        settings.BotCount = Math.Clamp(Args.Int(args, "bots", DefaultBots), 0, settings.MaxBotCount);
        settings.BotSpawnMode = BotSpawnMode.Normal;
        if (Args.Num(args, "difficulty") is { } difficulty) { settings.SelectedLevelDifficulty = (float)Math.Clamp(difficulty, 0, 100); }

        // Set before the call: the loading coroutine may reach the job assignment within it.
        requestedJobs = jobs;
        holdEmptyRound = true;
        GameServer.TryStartGameResult result = server.TryStartGame();
        if (result != GameServer.TryStartGameResult.Success)
        {
            requestedJobs = [];
            holdEmptyRound = false;
            throw new ToolException($"The server refused to start the round: {result}.");
        }
    }

    private static partial string? StartFailure()
    {
        if (GameMain.Server is not { } server) { return "the server is gone."; }

        // TryStartGame runs a coroutine. If it stopped without a started game, loading failed.
        if (!server.GameStarted && !server.initiatedStartGame) { return "loading the round failed."; }
        return null;
    }

    private static partial void BeginEnd()
    {
        holdEmptyRound = false;
        requestedJobs = [];
        GameMain.Server?.EndGame();
    }

    private static partial bool EndFinished()
        => GameMain.Server is { GameStarted: false } && Screen.Selected == GameMain.NetLobbyScreen;

    /// <summary>Called every update, before the server decides whether the round is over.</summary>
    public static void KeepEmptyRoundAlive()
    {
        if (!holdEmptyRound || GameMain.Server is not { } server) { return; }
        if (!server.GameStarted)
        {
            if (!server.initiatedStartGame)
            {
                holdEmptyRound = false;
                requestedJobs = [];
            }
            return;
        }
        // Held slightly above zero: at zero the server announces "round ends in 120 seconds" in chat every update.
        if (server.ConnectedClients.Count == 0) { server.EndRoundTimer = 0.5f; }
    }
}
