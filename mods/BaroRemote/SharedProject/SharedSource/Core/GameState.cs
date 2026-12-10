using System.Text.Json.Nodes;
using Barotrauma;
using BaroRemote.Tools;

namespace BaroRemote.Core;

/// <summary>
/// The coarse state of the game: which screen is open, whether a round runs, whether time passes.
/// Main thread only, except <see cref="Target"/>.
/// </summary>
public static class GameState
{
#if SERVER
    public const string Target = "server";
#else
    public const string Target = "client";
#endif

    public static bool RoundRunning => GameMain.GameSession is { IsRunning: true } && Screen.Selected == GameMain.GameScreen;

    public static bool IsMultiplayer => GameMain.NetworkMember != null;

    /// <summary>Number of real players. On a client in multiplayer the other players count too.</summary>
    public static int ConnectedPlayers => GameMain.NetworkMember?.ConnectedClients.Count ?? 0;

    public static bool IsPaused => PauseReason != null;

    /// <summary>Why simulated time stands still, or null when it passes.</summary>
    public static string? PauseReason
    {
        get
        {
            if (GameMain.GameSession?.GameMode is { Paused: true }) { return "the game mode is paused"; }
#if CLIENT
            if (GameMain.Instance is not { } game) { return "the game is not initialized"; }
            if (game.LoadingScreenOpen) { return "loading screen"; }
            if (game.Paused)
            {
                if (GUI.PauseMenuOpen)
                {
                    return "the pause menu is open (singleplayer pauses when the window loses focus if pauseonfocuslost is true in config_player.xml)";
                }
                if (DebugConsole.IsOpen)
                {
                    return RemoteSettings.KeepConsoleClosed
                        ? "the debug console is open (someone opened it, or an error did before BaroRemote loaded; close it with F3 in the game window)"
                        : "the debug console is open (errors open it because bloat_baroremote_keep_console_closed is off; close it with F3 in the game window)";
                }
                if (DebugConsole.Paused) { return "paused from the debug console"; }
                if (GUI.SettingsMenuOpen) { return "the settings menu is open"; }
                return "paused";
            }
#endif
            return null;
        }
    }

    public static string ScreenName
    {
        get
        {
            Screen? screen = Screen.Selected;
            if (screen == null) { return "none"; }
            if (screen == GameMain.GameScreen) { return "game"; }
            if (screen == GameMain.NetLobbyScreen) { return "lobby"; }
#if CLIENT
            if (screen == GameMain.MainMenuScreen) { return "main_menu"; }
#endif
            return screen.GetType().Name;
        }
    }

    public static JsonObject Capture()
    {
        GameSession? session = GameMain.GameSession;
        bool running = RoundRunning;
        string? pauseReason = PauseReason;

        var state = new JsonObject
        {
            ["target"] = Target,
            ["game_version"] = GameMain.Version.ToString(),
            ["screen"] = ScreenName,
            ["round_running"] = running,
            ["paused"] = pauseReason != null,
            ["multiplayer"] = IsMultiplayer,
            ["connected_players"] = ConnectedPlayers,
            ["sim_time"] = JsonUtil.R(MainThread.SimTime),
            ["time_scale"] = TimeScale.Current,
            ["sim_speed"] = JsonUtil.R(MainThread.SimSpeed, 1),
        };
        if (pauseReason != null) { state["pause_reason"] = pauseReason; }

        if (running && session != null)
        {
            state["mode"] = session.GameMode?.Preset?.Identifier.Value;
            state["round_elapsed"] = JsonUtil.R(session.RoundDuration);
            state["submarine"] = Submarine.MainSub?.Info?.Name;
            state["sub_locked"] = Submarine.LockX && Submarine.LockY;
            state["level_seed"] = Level.Loaded?.Seed;
            state["characters"] = Character.CharacterList.Count;
            state["items"] = Item.ItemList.Count;
            state["missions"] = MissionInfo.Summaries();
        }
#if SERVER
        if (!running && GameMain.NetLobbyScreen is { } lobby)
        {
            state["lobby"] = new JsonObject
            {
                ["mode"] = lobby.SelectedModeIdentifier.Value,
                ["submarine"] = lobby.SelectedSub?.Name,
                ["level_seed"] = lobby.LevelSeed,
            };
        }
#endif
        return state;
    }
}
