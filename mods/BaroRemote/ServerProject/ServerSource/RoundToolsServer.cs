using System.Text.Json.Nodes;
using Barotrauma;
using Barotrauma.Networking;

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

    private static partial void BeginStart(JsonObject args)
    {
        if (GameMain.Server is not { } server || GameMain.NetLobbyScreen is not { } lobby)
        {
            throw new ToolException("game not ready: the server has not started yet.");
        }
        if (server.GameStarted || server.initiatedStartGame)
        {
            throw new ToolException("A round is already running or starting. Call round_end first.");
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

        ServerSettings settings = server.ServerSettings;
        settings.BotCount = Math.Clamp(Args.Int(args, "bots", DefaultBots), 0, settings.MaxBotCount);
        settings.BotSpawnMode = BotSpawnMode.Normal;
        if (Args.Num(args, "difficulty") is { } difficulty) { settings.SelectedLevelDifficulty = (float)Math.Clamp(difficulty, 0, 100); }

        GameServer.TryStartGameResult result = server.TryStartGame();
        if (result != GameServer.TryStartGameResult.Success)
        {
            throw new ToolException($"The server refused to start the round: {result}.");
        }
        holdEmptyRound = true;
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
            if (!server.initiatedStartGame) { holdEmptyRound = false; }
            return;
        }
        // Held slightly above zero: at zero the server announces "round ends in 120 seconds" in chat every update.
        if (server.ConnectedClients.Count == 0) { server.EndRoundTimer = 0.5f; }
    }
}
