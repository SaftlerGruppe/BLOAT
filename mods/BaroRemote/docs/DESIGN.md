# BaroRemote design note

What was checked before and while building BaroRemote, and the decisions that follow from it.
Everything below was read in the game's source (v1.15.34.1) or measured on a Linux dedicated
server of that version. Where something was only read and not run, it says so.

## Verify first: findings

### 1. Code-mod approval

- The game tracks plugin DLLs by MD5 in `Data/approvedassemblies.xml`. Every rebuild changes the
  hash, so a rebuilt mod counts as "modified" and needs approval again.
- **Client:** if any enabled package has unapproved code, the game loads *no* regular packages
  until a human has answered the prompt. That includes BaroRemote, so on a client nothing can be
  automated before that click. (Read in source, not run.)
- **Dedicated server:** approval is skipped ("always enable mods on dedicated server since there
  is no UI"). Verified: a freshly built, never approved BaroRemote and CrewExpanded load.
- The runtime paths (`SetRegular`, `ReloadContentPackage`) do no approval check at all.

Decisions:

- The primary target is the dedicated server, where the code-mod loop needs no click.
- BaroRemote never calls the game's approve function for arbitrary packages. On a client,
  `mods_set_enabled` and `mods_reload` check approval themselves and refuse a new or modified code
  package with a message that a human must approve it in the game's mod menu.
- The one exception is the dev setting `bloat_baroremote_auto_approve_code_packages`: a list of
  package names, off by default, set by the human in the settings file, valid for packages in
  `LocalMods` only, and announced in the console on every start.

### 2. Reloading a plugin in the running game

- Plugins load into a collectible `AssemblyLoadContext`. On unload the game calls `Dispose()`,
  removes the plugin's hooks and Harmony patches and unloads the context.
- `ReloadContentPackage` re-reads `filelist.xml` and enables the package again.
- **Measured:** XML changes are picked up (item `health` 80 → 65 after `mods_reload`, 0.3 s).
- **Measured:** a rebuilt DLL is *not* picked up. After `mods_reload` the plugin's `Init()` ran
  again, but with the code the process had loaded first, three rebuilds in a row. The game loads
  the DLL by path, and the runtime appears to reuse the image it already has for that path.
- BaroRemote reloading itself works: the listener stops, the port is released, the new instance
  binds it again; `/health` answered within 0.5 s.
  The game checks whether an unloaded plugin is still held in memory and warns if so; no such
  warning appeared within 20 s of the reload.

Decision: two loops. Content mods are hot-reloaded with `mods_reload`. Code mods always get a new
process, started by `tools/barotest.sh`.

### 3. Launching without a human

- `./DedicatedServer -name ... -public false -port 27115 -queryport 27116 -nopassword -maxplayers 4`
  with stdin from `/dev/null`. No window, no menu, no click.
- The server sets its working directory to the game folder, reads the enabled mods from the
  player's `config_player.xml` and rewrites `serversettings.xml` when it quits. The script backs
  both up and restores them.
- **Measured:** 6.2 to 7.0 s from process start to `/health` ready. A sandbox round on the Dugong
  starts in about 5 s. A whole cycle (incremental build, start, round, one scenario, stop) took
  16 s.

### 4. Does the simulation tick?

- **Server:** the pre-update hook runs at 60 Hz all the time, in the lobby too. Simulated time
  is real time, unless a time scale is set (finding 10).
- A round on a server without clients ends itself after 120 s, because "the whole crew is down"
  is true for an empty crew. While a round started by BaroRemote has no clients, BaroRemote keeps
  the server's end-of-round timer from running out. Verified: round still alive after 141 s.
- **Client (run on Windows, 0.6.0 and 0.7.0):** the hook also runs while the game is paused, but
  the simulation stops when the console is open, in the pause menu, and when the window loses
  focus with `pauseonfocuslost` on. `game_tick` and `wait_until` detect that time stands still and
  fail after 5 s with the reason instead of hanging. `DebugConsole.ThrowError` opens the console
  on a client; since 0.7.0 a Harmony prefix and postfix on it put the console back to closed when
  the error was what opened it (setting `bloat_baroremote_keep_console_closed`).
- **Client:** a singleplayer round loads inside `GameSession.StartRound`, in one update. The
  HTTP side cannot tell that from a frozen game, so `round_start` and `round_end` announce the
  blocking work and queued calls wait for it (up to 45 s) instead of failing after 5 s.

### 5. Multiplayer sync of `world_set`

- The game only sends property changes for item and item-component properties marked
  `[Editable]` (`Item.ChangePropertyEventData`). `Item.Condition` syncs by itself.
- BaroRemote sends that event where it exists. For anything else `world_set` says in its reply
  that the change is server-side only.
- The plugin's own network channel is not used: it would need BaroRemote on every client.

### 6. What is an error in the console

- `DebugConsole.ThrowError` ends in `LogError`, which creates the message with `isError: true`.
  `NewMessage(text, Color.Red)` does not set the flag. Vanilla uses red without the flag for
  failed commands ("Failed to trigger event", "Invalid value.") and for the `enablecheats`
  notices; an unknown command, however, is a `ThrowError`.
- Decision: the level `error` is the game's flag and nothing else. Red, orange and yellow lines
  without it are warnings. A scenario fails on errors, lists red lines as `log_warnings`, and can
  opt into failing on those. `console_exec` fails when the command does not exist.
- **Verified:** CrewExpanded's red "Plugin unloaded." after `mods_reload` is a warning and the
  scenario passes; an unknown command is logged as an error.

### 7. Plugin settings of another package

- `PluginServiceProvider.GetService<ISettingsService>()` resolves by the calling assembly: the
  public API gives a plugin its own settings only.
- The game keeps every plugin's service in the internal static list
  `PluginData.SettingsServices`. Its settings menu, its networking (`SettingsService.Update`) and
  the save at server shutdown walk that list.
- `BaseSetting<T>.Set` changes the value and, in multiplayer, marks the setting dirty. The server
  sends dirty settings whose `SyncMode` is not `NoSync` to all clients on its next update. On the
  server side `IsAllowedToSet` is asked with `client == null`, which the default rule permits.
  A client may only set `ServerAuthority` settings if that rule lets it.
- A dedicated server writes all plugin settings to `ModData/<Package>/<Package>Settings.xml`
  when it shuts down cleanly (`GameServer.Quit`).

Decisions:

- `mods_settings_get` / `mods_settings_set` find the other package's settings through
  `PluginData.SettingsServices`, using the publicized reference assemblies like the rest of the
  mod (no reflection), and from there use only the public `ISetting` and `BaseSetting<T>` members.
- Values are checked before they are set (type, and the range of `IntSetting` / `FloatSetting`),
  because the game's own XML loading falls back to the default silently.
- BaroRemote opens no file for this. Because the game would save a changed value at shutdown,
  every change is remembered and put back: at the end of the scenario that made it (also when
  the scenario is abandoned), in `Dispose()`, and in a Harmony prefix on `GameServer.Quit`,
  which runs before the game saves.
- BaroRemote's own settings are refused: they include the switch for mutating tools with players.
- **Verified** on a dedicated server with CrewExpanded: list, set, type and range errors, and
  the restore after a scenario (value 123 in the scenario, 200 again after it).
- **Not verified:** the prefix on `GameServer.Quit` (read in source only). When `barotest.sh`
  stops the server with SIGTERM, the game did not write the settings file at all, with a
  changed setting in memory. The sync to a connected client was not tested either.

### 8. Bot jobs, and a submarine that stays put

- The server creates its bots and calls `GameServer.AssignBotJobs` inside the coroutine that
  loads the round. No setting or hook chooses the jobs. A Harmony postfix on that method sets
  the jobs `round_start` was given, the same way the method sets them (`bot.Job = new Job(...)`),
  and only for a round that `round_start` itself is starting.
- `Submarine.LockX` / `LockY` are static flags, toggled by the vanilla cheats `lockx`, `locky`
  and `lock`; `GameSession.StartRound` clears them. `lock_sub` sets both once the round is
  loaded and clears them at `round_end` and in `Dispose()`.
- **Measured:** 15 s into a sandbox round on the Dugong the unlocked submarine moved at 1.4 m/s;
  with `lock_sub` its speed was 0.

### 9. Call length and MCP clients

- **Measured:** Claude Code's MCP client gave up on a tool call after about 60 s. The same 90 s
  `wait_until` sent to `/rpc` with curl completed.
- MCP progress notifications would need an event stream, which this server does not have (plain
  JSON replies, see below). Decision: `scenario_start` puts the scenario into the job queue with
  nobody waiting on it and `scenario_status` reads its progress and outcome, optionally waiting
  up to 50 s. The `instructions` and the tool descriptions tell agents to keep a call under 50 s.

### 10. Running faster than real time

Read in `BarotraumaServer/ServerSource/GameMain.cs` (`Run`) and
`BarotraumaClient/ClientSource/GameMain.cs` (`Update`):

- Both loops add the real time of a frame to `Timing.Accumulator`, cut it down to one step if it
  is above `Timing.AccumulatorMax` (0.25 s), and then run one fixed update of `Timing.Step`
  (1/60 s) per step in the accumulator. The plugin pre-update hook runs inside that inner loop,
  once per fixed update.
- **Decision:** `TimeScale` adds time to the accumulator from the pre-update hook, so the game's
  own loop runs more of its own updates. `Timing.Step` is a constant and stays what it is, so no
  system sees a longer step. No Harmony patch is needed.
- **The obvious version hangs the game.** Adding `(scale - 1) * Step` in every hook call also adds
  it in the updates that were added, and each update takes only one step out: from scale 2 on the
  inner loop never ends. So only an update the game paid for with real time adds `scale - 1` more,
  and a counter lets those pass without adding again.
- **The 0.25 s cut does not drop added updates.** It is checked once per frame, before the inner
  loop, when the accumulator holds less than one step plus the real time of the last frame. It
  does limit the speed: when `scale` updates take longer than a frame should, frames grow until
  the cut drops real time, and the game runs as fast as the machine allows. That is why the
  report has `sim_speed` next to `time_scale`.
- **The server's "Running slowly" warning** compares updates per real second with 60 x 0.98.
  Added updates count, so a time scale raises that number and does not trigger the warning. It
  would be a warning (yellow), not an error, and would not fail a scenario.
- **Once per frame, not per update:** `CrossThread.ProcessTasks` and the server's command line.
  At scale N they run N times less often per simulated second.
- **Wall-clock timers do not scale:** `RespawnManager` (respawn, shuttle return and despawn
  times), `Voting`, the server's network update interval and master-server refresh in
  `GameServer.Update` use `DateTime.Now`. The simulation uses `deltaTime` and `Timing.TotalTime`,
  which do scale.
- **Threads:** the simulation is single-threaded. `PathFinder` has no thread or task; the physics
  thread in `GameScreen` is behind `RUN_PHYSICS_IN_SEPARATE_THREAD`, which is commented out.
  `TaskPool` is used for content packages, Workshop, mod transfer and the Lidgren peer, not for
  the round. So background work that falls behind the simulation is a concern for mods, not for
  vanilla rounds.
- **Real time on purpose:** the stall check of `game_tick`/`wait_until` (5 s without a simulated
  second passing), the 14 minute limit of a scenario, the `wait` of `scenario_status` and the
  timeouts of `round_start`/`round_end`. They ask whether the process is alive or how long a
  client waits, not how far the round is.
- **Players:** the scale is a mutating tool, and it falls back to 1 on the first update after a
  player connects (on a client: when it is in multiplayer), unless the host allowed mutations
  with players.
- **Client (read in source, not run):** the loop has the same shape, with the hook inside the
  inner loop and the cut before it, so the same code should work. Each added update also runs
  input, GUI and sound updates, and `GameMain.ResetFrameTime` sets the accumulator to 0 after
  loading, which only drops added updates.
- **Measured** (Linux dedicated server, no clients, Dugong, one to three bots): at scale 8 the
  steps of a scenario ran at 7.7 to 8.0 simulated seconds per real second. A scenario with 60 s
  at scale 8 and 30 s at scale 16 ran its steps at 9.5x (computed: 9.6x).
  Three CrewExpanded scenarios took 99.8, 49.6 and 91.5 s at 1x and 17.4, 9.9 and 13.7 s at 8x,
  round loading included. Their steps and assertions passed in all six runs; three runs (one at
  1x, two at 8x) were failed by an error CrewExpanded logged while the round ended, which also
  happens at 1x. Three runs per speed do not show whether the scale makes it more likely. No "Running slowly" warning in any log. Loading a round (3 to 6 s) is
  not shortened, so short scenarios gain little.

### 11. Orders without a sender

- `AIObjectiveManager.CreateObjective` sets `Override` on the objective of an order that operates
  a device from the order's giver: `Override = order.OrderGiver != null && order.OrderGiver.IsCommanding`
  (steer, and operating an item in general; pumps likewise), with the comment "Don't override
  unless it's an order by a player". `Steering.CrewAIOperate` only switches the autopilot's mode
  when `objective.Override` is set.
- `character_order` builds its order without a giver, and neither a dedicated server without
  players nor a client in the free camera has a character that `IsCommanding`. **Measured** (0.6.0,
  client): the captain carried out "steer, navigatetodestination" as his order and the helm stayed
  on "maintain position" for 26 simulated minutes.
- Since 0.7.0 the tool sets `Override` on the `AIObjectiveOperateItem` the order created.
  `Override` is init-only, so that one assignment uses `PropertyInfo.SetValue`. **Measured:** with
  it `MaintainPos` turns false within a second on a server and on a client, and the submarine
  drives; without it the scenario `vanilla_steer_order_sets_destination` runs into its 60 s limit.
- On a server `LevelEndSelected` reads true from the start, also while the position is
  maintained. `MaintainPos` is the value that tells the two apart.

### 12. Loadouts and missions without a campaign (0.8.0)

- **Skills:** `CharacterInfo.SetSkillLevel` is what the cheat `setskill` calls; on a server its
  `OnSkillChanged` sends `Character.UpdateSkillsEventData`. For an identifier the job lacks it adds
  a new skill, so BaroRemote accepts only identifiers some `JobPrefab` defines.
  `Character.GetSkillLevel` adds the stat overrides, afflictions and `wearableSkillModifiers`:
  **measured**, a mechanic set to 80 reads 90 (job clothing).
- **Talents:** `Character.GiveTalent` as in the cheat `unlocktalents` (synced by the game).
  `TalentTree.IsViableTalentForCharacter` refuses everything without talent points, so `count`
  walks the tree itself with the same rules (`TalentOption.HasEnoughTalents`/`HasMaxTalents`,
  `TalentTree.TalentTreeMeetsRequirements`). A stage's talents are an `ImmutableHashSet`, so the
  order within a stage is alphabetical, not the file's.
- **Upgrades:** the cheat `maxupgrades` needs `Campaign.UpgradeManager`. Outside a campaign the
  game itself applies upgrades in `UpgradeSubmarinePerk` (PvP perks): `new Upgrade(entity, prefab,
  level)` and `MapEntity.AddUpgrade` on `Submarine.GetItems`/`GetWalls` (with connected subs) where
  `UpgradeCategory.CanBeApplied`. `AddUpgrade` adds to an existing level, so an existing upgrade gets
  its `Level` set and `ApplyUpgrade` again, which computes from the stored original values (what
  `MapEntity.SetUpgrade` does). The limit is `UpgradePrefab.GetMaxLevel(SubmarineInfo)`.
  **Measured:** Dugong engine 270 → 313.2 at level 2 → 291.6 at level 1; walls 200/240/280 max
  health at levels 0/1/2.
- **Upgrade sync:** none. `AddUpgrade`'s `createNetworkEvent` is not used by the game, and
  `Item.UpgradeEventData` is never sent: its writer casts each original value to float (fails for
  `enablemineralscanner`, a bool) and the client adds the level to its own. The tool reports
  `server_only`.
- **Walls at level 2:** a server round applies the disembark perk `hullupgradesteel` (cost 0,
  `UpgradeSubmarinePerk`, `increasewallhealth` level 2) at round start. **Measured** on the Dugong.
- **Missions:** a server mission round gets its mission from `Mission.LoadRandom`, called by
  `MissionMode` with the lobby's mission types and the level seed (twice, without the difficulty,
  if nothing fits). A Harmony prefix on the `MTRandom` overload returns
  `MissionPrefab.Instantiate(locations, Submarine.MainSub)` for `mission` (what the constructor for
  given prefabs does) or narrows the types for `mission_type`; gated like the other round patches
  and cleared once the round has loaded. The lobby's `MissionTypes` are a saved server setting and
  stay untouched. The start message sends the mission prefab to clients
  (`GameServer.SendStartMessage`). **Measured** on seed `baroremote`, difficulty 0: killhammerhead,
  crawlernest, a Mineral mission (physicoriumcollection), beacon; the seed alone gave
  killgiantspineling2. A type is picked by seed and difficulty. PvP mode: outpostdeathmatch on the
  same seed; a co-op mission there is refused.
- **Mission rounds in the client:** `GameSession(sub, GameModePreset.Mission, ...)` throws in
  singleplayer: the mission preset is a multiplayer one, so it makes a multiplayer `CrewManager`
  ("Attempted to initialize CrewManager for multiplayer, but no multiplayer client is active";
  **measured**). The type-based `MissionMode` constructor reads `GameMain.NetworkMember.ServerSettings`.
  So the client makes a DevSandbox session (singleplayer crew manager) and sets `GameMode` to
  `new CoOpMode(GameModePreset.Mission, [prefab])`, the constructor a multiplayer client uses for
  the mission the server sent; `StartRound(seed, difficulty)` then fits the level to the mission.
  `mission_type` picks with `ToolBox.SelectWeightedRandom` on `MTRandom(seed)` like
  `Mission.LoadRandom`, leaving out `MultiplayerOnly` missions. **Measured** on Linux:
  killhammerhead and a Nest mission, 20 simulated seconds each, no error or warning, twice.

## Architecture

```text
agent ── HTTP ──> HttpListener (127.0.0.1) ──> McpHandler ──> job queue ──> game main thread
                  listener threads                             drained in the pre-update hook
```

- **One `HttpListener`**, bound to `127.0.0.1` and `localhost` only, default port 15702.
  `POST /mcp` (MCP, Streamable HTTP), `POST /rpc` (the same JSON-RPC methods for scripts),
  `GET /health` (readiness, no token needed).
- **MCP by hand** with `System.Text.Json`. Plain JSON replies, no SSE, no state between
  requests. Tool failures are results with `isError: true`; JSON-RPC errors are for protocol
  problems only.
- **Protocol revisions:** the endpoint serves both eras, as the specification allows.
  - *2026-07-28* (current): every request carries its version in `params._meta` and in the
    `MCP-Protocol-Version` header. Methods: `server/discover` (versions, capabilities,
    instructions), `tools/list`, `tools/call`. The `Mcp-Method` and `Mcp-Name` headers are checked
    against the body (400 with error -32020 on a mismatch); an unknown version gets 400 with
    error -32022 and the list of supported versions. Results carry `resultType: "complete"`.
    No sessions: a `Mcp-Session-Id` header is ignored.
  - *2025-11-25, 2025-06-18, 2025-03-26* (handshake): `initialize`, `notifications/initialized`
    (202), `ping`, `tools/list`, `tools/call`. A `Mcp-Session-Id` header is echoed.
  - A request is treated as 2026-07-28 when it carries the version in `_meta` or names
    2026-07-28 in the header; everything else follows the handshake rules.
  - `/rpc` accepts both forms and does not require the MCP headers. `/health` shows the last
    client and its revision. Claude Code 2.1.335 connects with 2026-07-28.
- **Threading:** listener threads never touch game objects. A call becomes a job in a
  `ConcurrentQueue`; the pre-update hook runs jobs on the main thread with a budget of 4 ms per
  frame for starting new ones. A job not started within 5 s fails with "game not ready: <state>".
  Tools that take time (`round_start`, `game_tick`, `wait_until`, `scenario_run`) are iterators
  that advance one step per game update. Debug builds assert that tool code runs on the main
  thread.
- **Lifecycle:** the listener starts in `Init()` and stops in `Dispose()`, which also removes
  the hook and the Harmony patch, sets the time scale back to 1 and fails pending jobs.
- **Access to game internals:** the mod builds against the game's publicized reference
  assemblies and declares `IgnoresAccessChecksTo`, the method the official plugin documentation
  describes. One Harmony patch (postfix on `Character.Kill`) provides death events, for which
  the game has no hook. Two more exist on the server only: a postfix on
  `GameServer.AssignBotJobs` sets the bot jobs `round_start` was asked for, and a prefix on
  `GameServer.Quit` puts changed plugin settings back before the game saves them.
- **`console_exec`** calls `DebugConsole.ExecuteCommand` and returns the lines the console
  printed during the call. It is the general fallback, and it is a mutating tool. Cheat commands
  need `enablecheats` first, as in the game.

## Safety

- Listens on loopback only. Requests with an `Origin` that is not localhost get 403 (this stops
  web pages in a browser from calling the server).
- Optional bearer token (`bloat_baroremote_token`); without it in the request: 401.
- Mutating tools are refused while real players are connected, unless the host turned on
  `bloat_baroremote_allow_mutations_with_players`.
- Every mutating call is written to the game console with the plugin's prefix.
- No outbound connections, no process start, no Workshop download. The plugin reads and writes
  no files a caller names: scenarios are sent in the call.

## Not built, not verified

- **Screenshot tool:** not built.
- **Client target:** run on Windows in singleplayer sandbox rounds (0.6.0, 0.7.0), on Linux in
  a campaign (0.5.0) and in sandbox and mission rounds (0.8.0). Not run: the mod tools on a client, a client connected to a server, macOS.
- **Real players:** the guard for mutating tools was not tested with a connected client, and
  neither was the sync of `mods_settings_set` to clients, nor the time scale falling back to 1
  when a player connects.
- The macOS builds compile but were not run.
