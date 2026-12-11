namespace BaroRemote.Http;

/// <summary>The <c>instructions</c> text of the MCP <c>initialize</c> result: what an agent needs to know up front.</summary>
public static class Instructions
{
    public const string Text = """
        BaroRemote runs inside a Barotrauma game instance (a 2D co-op submarine simulator) and lets you inspect, control and test it. It exists to test mods: change a mod, run a scenario, read the result and the logs, repeat.

        The instance is either a headless dedicated server (target "server", the main use) or a singleplayer client. Call game_state first. A server waits in the lobby; a client waits in the main menu. Most tools need a running round: start one with round_start (5 to 30 s), end it with round_end. The crew are bots on both; on a client the camera is free and a person can watch. To test in a level found elsewhere (a campaign on a client, a cave), call level_snapshot there and pass its level_data, mirror and sub_position to round_start on the server.

        Tools
        - State and world: game_state, level_snapshot, world_list, world_get, world_set, world_spawn, world_remove, character_order, console_exec.
        - Loadouts: world_set skill.<id> or skill.all on a character; character_talents (a list, "all" or a count); submarine_upgrade (the game's own upgrades for items and walls, no campaign needed). Pass mode "mission" with mission or mission_type to round_start to fix the mission (server and client).
        - Time: game_tick (let N simulated seconds pass), wait_until (wait for a condition). The game runs in real time unless you set game_time_scale (1 to 16 simulated seconds per real second; a scenario sets it with "time_scale"). Nothing happens between calls unless time passes, so tick or wait before you assert.
        - Observation: events_poll (round, character and death events), logs_tail (the debug console: errors, exceptions, mod load failures). Both use cursors: pass next_cursor back to get only what is new. events_list (the random events of the round and the monsters they hold; monsters an event has created but not placed yet are missing from world_list and are counted here).
        - Mods: mods_list, mods_set_enabled, mods_reload (outside a round only), mods_settings_get, mods_settings_set (plugin settings of another mod).
        - Tests: scenario_run runs a JSON scenario (setup, steps, assert; pass the content of the file) and returns pass/fail with a per-assertion diff and the errors logged during the run. scenario_start runs the same in the background; scenario_status reports progress and the result.

        Call length
        - Many MCP clients, Claude Code among them, give up on a tool call after about 60 s. The server would finish the call, but you would not see the answer. Keep every call under about 50 s.
        - game_tick and wait_until: use at most 50 s per call and call again.
        - A scenario usually takes longer: use scenario_start, then scenario_status with wait=50 until state is finished. Do not use scenario_run from such a client. From a shell, mods/BaroRemote/tools/barotest.sh has no such limit.

        Conventions
        - Entities are addressed by numeric id. Ids are only valid within one round: look them up again after round_start. The game reuses the id of a removed entity for a later spawn, so drop an id once its entity is gone.
        - world_set and world_remove take one id, or a filter with match=all for several entities at once (capped).
        - In the logs, "error" means the game flagged the line as an error. A line that is only printed in red is a warning.
        - A submarine without a helmsman drifts. Pass lock_sub to round_start when positions matter. Pass jobs to round_start to choose the bots' jobs.
        - Positions are world units, 100 units = 1 m. Hulls are the rooms of a submarine; structures are its walls. Filter by "submarine": "main" to leave out shuttles, wrecks and outposts.
        - An unknown argument fails the call and lists the tool's arguments.
        - Bots do what character_order tells them, as if a player had ordered it (steer with navigatetodestination sets the autopilot). Nobody steers unless you order it.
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
