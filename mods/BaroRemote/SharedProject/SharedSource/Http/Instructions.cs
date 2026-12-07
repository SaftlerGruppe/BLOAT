namespace BaroRemote.Http;

/// <summary>The <c>instructions</c> text of the MCP <c>initialize</c> result: what an agent needs to know up front.</summary>
public static class Instructions
{
    public const string Text = """
        BaroRemote runs inside a Barotrauma game instance (a 2D co-op submarine simulator) and lets you inspect, control and test it. It exists to test mods: change a mod, run a scenario, read the result and the logs, repeat.

        The instance is either a headless dedicated server (target "server", the main use) or a singleplayer client. Call game_state first. A server waits in the lobby; a client waits in the main menu. Most tools need a running round: start one with round_start (5 to 30 s), end it with round_end.

        Tools
        - State and world: game_state, world_list, world_get, world_set, world_spawn, world_remove, character_order, console_exec.
        - Time: game_tick (let N simulated seconds pass), wait_until (wait for a condition). The game runs in real time. Nothing happens between calls unless time passes, so tick or wait before you assert.
        - Observation: events_poll (round, character and death events), logs_tail (the debug console: errors, exceptions, mod load failures). Both use cursors: pass next_cursor back to get only what is new.
        - Mods: mods_list, mods_set_enabled, mods_reload (outside a round only).
        - Tests: scenario_run runs a JSON scenario (setup, steps, assert; pass the content of the file) and returns pass/fail with a per-assertion diff and the errors logged during the run.

        Conventions
        - Entities are addressed by numeric id. Ids are only valid within one round: look them up again after round_start.
        - Positions are world units, 100 units = 1 m. Hulls are the rooms of a submarine.
        - A failed tool call returns isError with a message that says what to do. "game not ready" means the game loop is loading or paused: call game_state for the reason.
        - Mutating tools are logged in the game console with the [BaroRemote] prefix and are disabled while real players are connected, unless the host allowed them.

        Testing workflow
        1. XML/content mods: edit the files in the repository (mods/<Name>), copy them to the game with mods/BaroRemote/tools/barotest.sh deploy <Name>, call mods_reload outside a round, check its errors, then scenario_run or round_start and inspect. No restart needed.
        2. C# code mods: a changed DLL needs a fresh process. Use the repository script mods/BaroRemote/tools/barotest.sh --mod <Name> <scenario.json>: it builds, deploys, starts a headless server, runs the scenarios and returns the result as its exit code.
        3. After every load or reload, read logs_tail with min_level=error: a broken mod (bad XML, an exception in Init) shows up there, and in mods_list as not enabled or plugin_loaded=false.
        4. Write scenarios to the mod's tests/ folder. The format is described in mods/BaroRemote/docs/SCENARIOS.md.

        A dedicated server loads code mods without asking. A client asks a human to approve new or modified code mods; you cannot approve them unless the host enabled the dev setting for that package.
        """;
}
