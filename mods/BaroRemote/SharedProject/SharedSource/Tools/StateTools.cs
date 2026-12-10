using BaroRemote.Core;

namespace BaroRemote.Tools;

public static class StateTools
{
    public static ToolDef[] Create() =>
    [
        ToolDef.Sync(
            "game_state",
            "Returns the coarse state of the running game: target (server or client), screen (lobby, game, main_menu), " +
            "whether a round is running, game mode, submarine, level seed, the round's missions (prefab, type, state), " +
            "elapsed round time, whether simulated time is " +
            "paused and why, and how many players are connected. Call it first, and whenever another tool reports that " +
            "the game is not ready. It is answered from a snapshot, so it also works while the game is loading or stalled.",
            """{"type":"object","properties":{},"additionalProperties":false}""",
            _ => GameState.Capture()),
    ];
}
