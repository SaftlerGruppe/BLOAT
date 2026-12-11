using System.Text.Json.Nodes;
using Barotrauma;
using BaroRemote.Testing;

namespace BaroRemote.Tools;

public static partial class RoundTools
{
    private static readonly string[] CrewJobs = ["captain", "engineer", "mechanic", "securityofficer", "medicaldoctor"];

    /// <summary>
    /// Starts a singleplayer sandbox round the way the game's own quick start does
    /// (<c>MainMenuScreen.QuickStart</c>), with a chosen submarine, seed and crew size.
    /// </summary>
    private static partial void BeginStart(JsonObject args, IReadOnlyList<JobPrefab> jobs)
    {
        if (GameMain.Client != null)
        {
            throw new ToolException("This client is connected to a multiplayer server. Rounds are started on the server: run BaroRemote there.");
        }
        if (Screen.Selected != GameMain.MainMenuScreen)
        {
            throw new ToolException($"round_start needs the main menu, but the game shows \"{Core.GameState.ScreenName}\".");
        }

        string mode = (Args.Str(args, "mode") ?? "sandbox").ToLowerInvariant();
        if (mode is not ("sandbox" or "devsandbox" or "mission"))
        {
            throw new ToolException($"Singleplayer round_start supports the sandbox and mission modes, not \"{mode}\". Use a dedicated server for pvp.");
        }

        SubmarineInfo sub = FindSubmarine(Args.Str(args, "submarine") ?? "Dugong");
        string seed = Args.Str(args, "level_seed") is { Length: > 0 } s ? s : ToolBox.RandomSeed(8);
        float? difficulty = (float?)Args.Num(args, "difficulty");
        int bots = Math.Clamp(Args.Int(args, "bots", DefaultBots), 1, 16);    // the crew manager needs a crew
        string control = (Args.Str(args, "control") ?? "none").ToLowerInvariant();
        if (control is not ("none" or "first"))
        {
            throw new ToolException($"Unknown control \"{control}\". Use none or first.");
        }

        GameSession session;
        if (mode == "mission")
        {
            MissionPrefab mission = requestedMission
                ?? PickMission(requestedMissionType, seed, difficulty)
                ?? throw new ToolException("A mission round on a client needs \"mission\" or \"mission_type\": a client has no server mission types to pick from.");

            // A session made with the mission preset gets a multiplayer crew manager, which throws without a server
            // connection ("Attempted to initialize CrewManager for multiplayer"). So the session is made like a sandbox
            // one, with the singleplayer crew manager, and then given the game's mission mode for chosen missions (what
            // a multiplayer client builds from the mission the server sent). The mode's constructor for mission types
            // reads the server settings, which singleplayer has not.
            session = new GameSession(sub, GameModePreset.DevSandbox, seed, missionPrefabs: null);
            session.GameMode = new CoOpMode(GameModePreset.Mission, [mission]);
        }
        else
        {
            session = new GameSession(sub, GameModePreset.DevSandbox, missionPrefabs: null);
        }
        if (requestedLevel is { } level)
        {
            requestedLevel = null;
            session.StartRound(level, requestedMirror);
        }
        else
        {
            session.StartRound(seed, difficulty);
        }
        GameMain.GameScreen.Select();

        for (int i = 0; i < bots; i++)
        {
            JobPrefab job = i < jobs.Count ? jobs[i] : JobPrefab.Get(CrewJobs[i % CrewJobs.Length].ToIdentifier());
            var info = new CharacterInfo(CharacterPrefab.HumanSpeciesName, jobOrJobPrefab: job, variant: Rand.Range(0, job.Variants));
            session.CrewManager!.AddCharacterInfo(info);
            info.SetNameBasedOnJob();
        }
        session.CrewManager!.InitSinglePlayerRound();

        if (control == "none")
        {
            // The game hands the first crew member to the player. A player's character has no AI, so a test
            // that expects it to work, or a round that is only watched, stood still with it. This is what the
            // console command "freecam" does, without needing cheats: nobody is controlled, the camera is free.
            Character.Controlled = null;
            GameMain.GameScreen.Cam.TargetPos = Microsoft.Xna.Framework.Vector2.Zero;
            if (Submarine.MainSub is { } mainSub) { GameMain.GameScreen.Cam.Position = mainSub.WorldPosition; }
        }
    }

    /// <summary>
    /// A mission of one type, picked from the level seed the way <c>Mission.LoadRandom</c> picks one (weighted by
    /// commonness, the difficulty's range when one is given), so the same seed gives the same mission.
    /// </summary>
    private static MissionPrefab? PickMission(Identifier type, string seed, float? difficulty)
    {
        if (type.IsEmpty) { return null; }
        List<MissionPrefab> candidates = MissionPrefab.Prefabs
            .Where(p => p.Type == type && IsPlayableHere(p, MissionPrefab.CoOpMissionClasses))
            .OrderBy(p => p.UintIdentifier)
            .ToList();
        if (difficulty is { } d && candidates.Any(p => p.IsAllowedDifficulty(d)))
        {
            candidates = candidates.Where(p => p.IsAllowedDifficulty(d)).ToList();
        }
        return candidates.Count == 0 ? null : ToolBox.SelectWeightedRandom(candidates, p => p.Commonness, new MTRandom(ToolBox.StringToInt(seed)));
    }

    // The singleplayer round is loaded synchronously inside BeginStart.
    private static partial string? StartFailure() => "the round was not running after loading.";

    private static partial void BeginEnd()
    {
        long cursor = GameEvents.NextCursor;
        GameMain.QuitToMainMenu(save: false);

        // Quitting to the menu does not go through GameSession.EndRound, so the hook does not fire.
        if (GameEvents.Since(cursor).All(e => e.Type != "round_ended"))
        {
            GameEvents.Add("round_ended", new JsonObject { ["reason"] = "quit_to_main_menu" });
        }
    }

    private static partial bool EndFinished() => Screen.Selected == GameMain.MainMenuScreen;
}
