# BaroRemote

**BaroRemote** is a developer tool for [Barotrauma](https://barotraumagame.com/) mod authors: an
[MCP](https://modelcontextprotocol.io/) server that runs inside the game. An AI agent (or a
script) connects to it and inspects, controls and tests the running game, so a mod can be
changed, built, started and tested without a human clicking through menus.

> Built exclusively with Barotrauma's official C# Plugin API (`IBarotraumaPlugin`). **No LuaCs
> required.** Nothing but the mod is installed: the plugin itself is the server.

**Status:** version 0.8.0. Tested on a Linux dedicated server (game 1.15.38.1 since 0.8.0); 0.4.0, 0.6.0 and
0.7.0 were also run on a Windows dedicated server, started by hand (`tools/barotest.sh` is Linux
only). The client build was run in singleplayer on Linux (0.5.0, a campaign) and on Windows (0.6.0
and 0.7.0, sandbox rounds started with `round_start` and watched from the free camera): the example
scenarios pass in the client; 0.8.0 adds mission rounds there (run on Linux); the mod tools
(`mods_set_enabled`, `mods_reload`, `mods_settings_*`) are not tested on a client. On the Steam
Workshop as item
[3852524446](https://steamcommunity.com/sharedfiles/filedetails/?id=3852524446) (0.5.0 published so
far). Version 0.8.0 gives a scenario crew and submarine loadouts (skills, talents, the game's own
upgrades, walls) and chooses the mission of a mission round; see
[What changed in 0.8.0](#what-changed-in-080). Version 0.7.0 makes a round in the game client run
without a person at the keyboard; see [What changed in 0.7.0](#what-changed-in-070). Version 0.6.0 rebuilds a given level
(`round_start` `level_data`, `mirror`, `sub_position`, and the new `level_snapshot`) and starts
scenarios with the tested mods' settings at their defaults; see
[What changed in 0.6.0](#what-changed-in-060). Version 0.5.0 added the `OrderObjectiveTypes`
property; see [What changed in 0.5.0](#what-changed-in-050). Version 0.4.0 added `events_list`, a look
at the round's random events and their monsters; see [What changed in 0.4.0](#what-changed-in-040).
Version 0.3.0 added a time scale, so scenarios run faster than real time; see
[What changed in 0.3.0](#what-changed-in-030).
Version 0.2.0 closed the gaps found while writing the first real scenario suite (CrewExpanded);
see [What changed in 0.2.0](#what-changed-in-020).

**This mod is for development machines.** It gives whoever can reach its port on your computer
control over the running game. It listens on localhost only; see [Safety](#safety).

## What it does

- Hosts `http://127.0.0.1:15702/mcp` while the mod is enabled. 27 tools:

  | Area | Tools |
  | --- | --- |
  | State and world | `game_state`, `world_list`, `world_get`, `world_set`, `world_spawn`, `world_remove`, `character_order`, `console_exec` |
  | Loadouts | `character_talents`, `submarine_upgrade` |
  | Rounds and time | `round_start`, `round_end`, `level_snapshot`, `game_tick`, `wait_until`, `game_time_scale` |
  | Observation | `events_poll`, `logs_tail`, `events_list` |
  | Mods | `mods_list`, `mods_set_enabled`, `mods_reload`, `mods_settings_get`, `mods_settings_set` |
  | Tests | `scenario_run`, `scenario_start`, `scenario_status` |

- Every tool describes itself in `tools/list`; the server's `instructions` explain the workflow
  to the agent.
- `tools/barotest.sh` is the whole test loop for the shell: build, deploy, start a headless
  server, run scenario files, report, stop. Its exit code is the result.

The design and what was verified in the game's source are in [docs/DESIGN.md](docs/DESIGN.md).
The scenario file format is in [docs/SCENARIOS.md](docs/SCENARIOS.md).

## Setup

1. Copy `UserBuildData.props.example` to `UserBuildData.props` and point `ModDeployDir` at the
   `LocalMods` folder of your Barotrauma installation. (The file is ignored by Git.)
2. Build and deploy:

   ```bash
   dotnet build ServerProject/LinuxServer.csproj
   ```

   `barotest.sh` does this by itself. For the game client, build
   `ClientProject/LinuxClient.csproj` (or the Windows/Mac project) and enable *BaroRemote* in the
   game's mod menu.
3. Run the examples:

   ```bash
   tools/barotest.sh tests/vanilla_*.json
   ```

When the mod loads, it prints its addresses and the command to connect an agent to the game
console.

## Connecting an agent

Claude Code:

```bash
claude mcp add --transport http barotrauma http://127.0.0.1:15702/mcp
```

Clients that only speak stdio can go through a bridge such as `npx mcp-remote http://127.0.0.1:15702/mcp`.

Scripts can post the same JSON-RPC to `/rpc`:

```bash
curl -s -H 'Content-Type: application/json' -d '{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"game_state","arguments":{}}}' http://127.0.0.1:15702/rpc
```

`GET /health` says whether the game is ready to take calls.

### How long a call may take

Claude Code's MCP client gave up on a tool call after about 60 s in our tests, while the server
itself finished a 90 s `wait_until` sent to `/rpc` with curl. The server cannot change what the
client does, so the rule is on the agent's side, and the server's `instructions` and tool
descriptions state it:

- Keep one call under about 50 s: `game_tick` and `wait_until` in pieces of at most 50 s.
- Run a scenario with `scenario_start` and poll `scenario_status` (`"wait": 50` waits that long
  for the end, so no busy polling). `scenario_run` is for clients without such a limit.
- From a shell, `tools/barotest.sh` has no such limit.

The server speaks MCP revision 2026-07-28 (stateless, `server/discover`) and the handshake
revisions 2025-11-25, 2025-06-18 and 2025-03-26, over Streamable HTTP with plain JSON replies (no
event streams).

## The two test loops

### Content mods (XML): hot reload

Start a server once and leave it running:

```bash
tools/barotest.sh --keep-running --mod MyXmlMod
```

Then, as often as needed:

1. Edit the XML in the repository (`mods/MyXmlMod`).
2. Copy it to the game: `tools/barotest.sh deploy MyXmlMod`
3. Call `mods_reload` (outside a round) and read the errors it returns.
4. Run a scenario or start a round.

Deploy and reload together take under a second. Stop the server with `tools/barotest.sh stop`.
Do not edit the copy in `LocalMods`: `stop` replaces it with what was there before the run.

If the changed XML does not load, the game disables the package and `mods_reload` returns the
errors. Fix the file and call `mods_reload` again: the package is enabled again when it loads.

### Code mods (C#): restart

A rebuilt DLL only takes effect in a new process (see the design note), so the loop restarts the
server every time:

```bash
tools/barotest.sh --mod CrewExpanded ../CrewExpanded/tests/loaditems_options.json
```

This builds BaroRemote and the mod (Linux server, Debug), deploys both, starts the server with
exactly these mods, checks that they loaded, runs the scenarios and stops the server. Measured:
about 7 s until the server is ready, 16 s for a whole run with one short scenario.

A dedicated server loads code mods without the approval prompt, so no click is needed.

### Faster than real time

```bash
tools/barotest.sh --time-scale 8 --mod CrewExpanded ../CrewExpanded/tests/*.json
```

runs every scenario at eight simulated seconds per real second (1 to 16). A scenario can ask for
its own scale with `"time_scale"`, and an agent sets it with the `game_time_scale` tool. Each game
update still simulates 1/60 s, there are only more of them per second. What it does not speed up
is listed under [Things to know](#things-to-know).

### What the script changes, and puts back

- `config_player.xml` (the enabled mods) and `serversettings.xml` in the game folder are backed
  up before the run and restored after it.
- A mod given with `--mod` is deployed over `LocalMods/<Name>`. If that folder existed (for
  example the release build of a published mod), it is set aside and put back when the server
  stops.
- Logs, build output and reports are in `tools/.run/` (ignored by Git). The server's pid and
  the backups of your files are in `~/.cache/barotest/<id of the game folder>/`.

- One run per game folder. Every run deploys into the same `LocalMods`, rewrites the same
  config files and uses the same ports, so the script takes a lock for the game folder and a
  second run waits (`--lock-wait`, default one hour), also when it comes from another checkout
  or another agent session. A server left running by `--keep-running` holds the lock until
  `barotest.sh stop`, which works from any checkout. The lock and the backups are under
  `~/.cache/barotest/`; `barotest.sh --help` says how to hold the lock yourself while you play.
- The script cannot stop a plain `dotnet build` in another checkout from deploying into
  `LocalMods` (the projects copy their output there). It checks before the server starts that
  `LocalMods` still holds the build it just made and stops if not. For builds that are only
  compile checks, pass `-p:ModDeployDir=<some private folder>`.

Exit codes: `0` all scenarios passed, `1` a scenario or a mod failed, `2` the run itself failed
(build error, server did not start). A mod that fails to load (broken XML, an exception in
`Init`) is reported with the game's error text and makes the run fail; it does not hang. A server
that is not ready in time (`--start-timeout`, default 120 s) is stopped and its log is printed.

`tools/barotest.sh --help` lists all options. The script needs `bash`, `curl`, `python3` and
`dotnet`. There is no PowerShell version yet.

## Settings

The settings file is `ModData/BaroRemote/BaroRemoteSettings.xml` in the game's save folder
(Linux: `~/.local/share/Daedalic Entertainment GmbH/Barotrauma/`). It is read when the mod loads.

```xml
<?xml version="1.0" encoding="utf-8"?>
<Settings>
  <Setting identifier="bloat_baroremote_port" value="15702" />
  <Setting identifier="bloat_baroremote_token" value="" />
  <Setting identifier="bloat_baroremote_allow_mutations_with_players" value="false" />
  <Setting identifier="bloat_baroremote_auto_approve_code_packages" value="" />
  <Setting identifier="bloat_baroremote_keep_console_closed" value="true" />
</Settings>
```

| Setting | Default | |
| --- | --- | --- |
| `bloat_baroremote_port` | 15702 | Port on 127.0.0.1. |
| `bloat_baroremote_token` | empty | If set, every request except `/health` needs `Authorization: Bearer <token>`. |
| `bloat_baroremote_allow_mutations_with_players` | off | Allows tools that change the game while real players are connected. Also in the game's mod settings. |
| `bloat_baroremote_auto_approve_code_packages` | empty | **Development only, client only.** See below. |
| `bloat_baroremote_keep_console_closed` | on | Client only. A logged error does not open the debug console, because an open console pauses singleplayer. The error is still in the console, in `logs_tail` and in scenario reports. Also in the game's mod settings. |

### Code-mod approval

The game asks a human to approve every new or changed code mod on a client. BaroRemote does not
get around that: on a client, `mods_set_enabled` and `mods_reload` refuse such a package and tell
the agent that a human has to approve it in the game's mod menu.

For a development machine there is `bloat_baroremote_auto_approve_code_packages`: a
comma-separated list of package names that BaroRemote may enable without that approval. It only
applies to packages in `LocalMods`, it is empty by default, only the settings file can change
it, and the mod announces it in the console on every start while it is set. On a dedicated
server it has no effect, because the server never asks.

## Safety

- The server binds to `127.0.0.1` only. It cannot be reached from the network.
- Requests from web pages are refused (any `Origin` other than localhost gets 403).
- An optional token protects against other local users and programs.
- Tools that change the game are refused while real players are connected, unless the host
  turned that on.
- Every changing call is written to the game console, prefixed `[BaroRemote]`.
- No telemetry, no outbound connections, no process start, no Workshop downloads. The plugin
  reads and writes no files a caller names: scenarios are sent in the call.

## Things to know

- **Reloading or disabling BaroRemote itself:** the reply is sent first, the change is applied
  on the next frame, and the connection drops. After a reload, poll `/health` until it answers
  (well under a second in tests). Disabling needs `allow_disable_self` and ends the session.
- **`console_exec`** runs a console command through the game's own command handler and returns
  what the console printed. Cheat commands need `enablecheats` first. An unknown command fails
  the call.
- **Errors and red lines:** a log line is an *error* when the game flagged it as one
  (`DebugConsole.ThrowError`, `LogError`, exceptions). A line that is only printed in red is a
  *warning*. Scenarios fail on errors and list red lines under `log_warnings`.
- **Drifting submarine:** a submarine nobody steers does not stay where it is (the Dugong rose
  about 100 m in the first minute of a sandbox round). Pass `"lock_sub": true` to `round_start`
  when a test depends on positions or on paths outside the hull.
- **Bot jobs** are random unless `round_start` gets `"jobs": ["mechanic", "engineer"]`.
- **Several entities at once:** `world_set` and `world_remove` take `"filter"` with
  `"match": "all"` instead of an id. If more entities match than `max` (default 50, at most 500),
  the call is refused and nothing changes.
- **Plugin settings of other mods:** `mods_settings_get` and `mods_settings_set` read and change
  them in memory, the way the game's settings menu does; in multiplayer the server sends synced
  settings to the clients. BaroRemote writes no file, and puts back what it changed when the
  scenario ends, when it unloads, and before a server saves its settings at shutdown. A mod that copies a setting once at startup will not notice
  a change. BaroRemote's own settings are not reachable this way.
- **Entity ids are reused:** after an entity is removed, the game may give its id to the next
  one that spawns. Do not keep an id past its entity.
- **`world_set` in multiplayer** reaches clients only for properties the game itself syncs
  (item condition, and item properties that are editable in the submarine editor). For others
  the reply says the change is server-side only.
- **Empty server:** a round on a server without players would end after two minutes. BaroRemote
  keeps rounds it started alive.
- **Time scale:** `game_time_scale`, `"time_scale"` in a scenario or `barotest.sh --time-scale`
  make the game run 1 to 16 times as many updates per real second. All times you pass stay
  simulated seconds. `game_state` shows `time_scale` and `sim_speed` (the speed reached: a busy
  round on a slow machine stays below the scale). Caveats:
  - Timers that read the wall clock do not speed up: the server's respawn, shuttle and vote
    countdowns, and mod timers built on `DateTime` or `Stopwatch`.
  - Work a mod does on another thread takes the same real time, so more simulated time passes
    before it is done. The vanilla simulation runs on the main thread and is not affected.
  - The run is not the same run, only faster: a scenario close to its timeout at 1x can
    fail at 8x, and the other way round.
  - The scale goes back to 1 when a player connects (not tested with a real client) and when
    the plugin unloads. When a scenario ends, the scale from before the scenario is put back.
- **Client:** the simulation stops while the console is open, in the pause menu, or when the
  window is not focused (`pauseonfocuslost` in `config_player.xml`; set it to `false` for a round
  that runs while you work in other windows). The time tools report that instead of hanging.
  Errors no longer open the console (0.7.0). BaroRemote does not start the game and cannot click:
  a person, or an agent with screen control, starts it and answers the code-mod prompt.
- **Watching a round in the client:** `round_start` starts it with the whole crew as bots and
  the camera free (WASD moves it). Give the bots their orders with `character_order`; they count
  like a player's orders. A client round has a player point (the submarine and the camera), so
  monsters near the submarine are awake and monster events take place, which an empty dedicated
  server cannot show.
- **A call with an unknown argument fails** and names the arguments the tool has.
- Mod changes made through the tools last until the game exits. They are not written to the
  game's config.
- There is no screenshot tool.

## What changed in 0.8.0

From the reference trips of Creatures Expanded: three difficulties, each with a novice, an
intermediate and a veteran crew and boat, and test levels that need a given mission. Before, a
driver script outside the scenario had to look up names and values and set each one.
([#39](https://github.com/SaftlerGruppe/BLOAT/issues/39), [#40](https://github.com/SaftlerGruppe/BLOAT/issues/40))

- **Skills from a scenario.** `world_set` on a character takes `skill.<identifier>` and
  `skill.all` (every skill of its job), with a level, `"max"` (100) or `scale`. A skill no job
  defines is refused: the game would quietly add it. The new property `BaseSkill.<id>` reads the
  level that was set; `Skill.<id>` stays the effective level, which adds what the job clothing and
  talents give (a mechanic set to 80 reads 90).
- **Talents: `character_talents`.** A list of talents, `"all"` (like the cheat `unlocktalents`), or a
  `count`: the character ends up with that many talents of its tree, picked in a fixed order that
  follows the tree's rules the way a player levels up (the talents each stage needs, lowest stage
  first, primary tree and then the first specialization). No talent points are needed. New
  properties `Talent.<id>`, `TalentCount`, `Talents`.
- **Upgrades without a campaign: `submarine_upgrade`.** The game's own `Upgrade` class on the items
  and walls the upgrade store would upgrade, so percentages and the per-tier limits are the game's
  (Dugong engine: force 270, 291.6 at level 1, 313.2 at level 2; level 3 is refused for its tier).
  `level` is absolute: 1 after 2 is 1. Without `upgrade` it lists the upgrades with their limits and
  current levels. New property `Upgrade.<id>` on items and walls. The cheat `maxupgrades` only works
  in a campaign. Upgrades are not sent to connected clients (the game has no working channel); a
  server round has the default disembark perk `hullupgradesteel`, which puts the walls at
  `increasewallhealth` level 2 when the round starts.
- **Relative values: `scale` in `world_set`.** Each entity is scaled from its own value, so pumps
  with a flow of 100 and of 600 both gain 8 % with `"scale": 1.08`.
- **Filter:** kind `structure` (the walls, with their health per section in `world_get`), and
  `submarine` (an entity id or `"main"`) for items, characters, hulls and structures. In the
  Dugong's test level a tag filter for engines matched four engines; with `"submarine": "main"`
  it matches the one in the submarine.
- **Choose the mission: `round_start` `mission` and `mission_type`** (mission mode; pvp on a server).
  One level seed gives a monster, a nest, a mineral or a beacon mission on request; alone it gives
  the one the game picks. Pass `difficulty` too: a mission type is picked by seed and difficulty. A mission the mode cannot play is refused up front. The server's own
  mission types, a saved setting, are not touched.
- **Missions in the reports.** `round_start` and `game_state` list the round's missions (prefab,
  type, state). `events_list` adds what belongs to each: a monster mission's monsters, a nest's
  position and eggs, a mineral mission's resources, the beacon station, salvage targets, sonar
  markers. New condition `{"mission": PREFAB, "state": N}`.
- Tests: `tests/vanilla_crew_loadout.json`, `tests/vanilla_submarine_upgrades.json`,
  `tests/vanilla_mission_choice.json` (also a pvp round with the outpost deathmatch), and
  `tests/vanilla_reference_loadout.json`: a reference trip as a plain scenario, a veteran and a
  novice crew next to each other and a boat at its tier's limits, with no driver script.
- **Mission rounds in the game client.** `round_start` with `"mode": "mission"` and `mission` or
  `mission_type` now works in singleplayer too, where creatures are awake. The game itself has no
  singleplayer mission round, so BaroRemote builds a sandbox session and gives it the game's
  mission mode for chosen missions; with `mission_type` it picks the mission from the seed as the
  game does. Tested on Linux by hand (`tests/client_mission_choice.json`: a monster and a nest
  round, 20 simulated seconds each, no errors; run twice). Turn off pausing on lost focus in the
  game's settings first: a paused client stops a scenario.
- **Not verified:** the loadout tools with a connected client.

## What changed in 0.7.0

Found by running the client build on Windows: one round played by an agent, one played by bots and
only watched. Each point below stopped or falsified such a round.

- **`character_order` orders count like a player's.** The game lets a bot change what a device is
  set to only when the order comes from a player ("Don't override unless it's an order by a
  player": steer, pumps, and operating an item in general). BaroRemote's orders have no sender, so
  the captain accepted "steer, navigate to destination", operated the helm, and the autopilot
  stayed on "maintain position": the submarine did not move for 26 minutes and nothing reported an
  error. In a watched round orders are the only way to tell the crew what to do, so they have to
  act. (`tests/vanilla_steer_order_sets_destination.json`)
- **A client round starts with the whole crew as bots**, camera free, like a round on a server.
  Before, the first crew member was the player's character, which has no AI: it stood still and
  ignored orders, so a watched round had no captain (or whoever came first), and two example
  scenarios failed in the client. `"control": "first"` gives the old behaviour.
- **An error no longer opens the debug console on a client.** An open console pauses singleplayer.
  With nobody at the keyboard that is a dead stop: time stands still, every later scenario fails
  with "simulated time is not passing", and only F3 in the game window helps. New setting
  `bloat_baroremote_keep_console_closed` (on). A console that a person opens stays open.
  (`tests/vanilla_error_does_not_stop_time.json`)
- **Reading an entity logs no error.** `world_get` lists every property, and
  `Character.Wallet` throws for the player's character in singleplayer; the game's property reader
  reported that as an error, which failed the scenario and opened the console. Looking must not
  change the round. An unreadable property now shows as `<unreadable: reason>`.
  (`tests/client_read_player_character.json`, client only)
- **A call with an unknown argument fails** and lists the tool's arguments; so does an unknown
  filter key. Before, `events_poll` with `cursor` (the argument is `since_cursor`) returned the
  first page for ever, and a script that waited for "no more events" never ended: the watched
  round ran 95 minutes instead of 25. A misspelt filter key matched more than it said.
  (`tests/vanilla_unknown_argument.json`; the 141 scenario files in this repository use no
  unknown argument)
- **Calls wait while a client round loads.** A singleplayer round loads inside one game update, so
  for 5 to 30 s the game loop stands still. Calls in that time were refused as "game not ready",
  which looked like a broken game to whoever polled `scenario_status`. They now wait up to 45 s;
  `game_state` still answers at once from the last known state and says what is loading.

## What changed in 0.6.0

- `round_start` can build a given level instead of a random one: `level_data` takes the `<Level>`
  element a campaign save stores per connection (seed, biome, type, difficulty, size, generation
  parameters, initial depth), `mirror` builds it mirrored, and `sub_position` moves the main
  submarine to a world position once the round has loaded. Sandbox mode only. With `level_seed`
  alone the game picks the biome, size and generation parameters from the seed, so a campaign
  level could not be rebuilt.
- New read-only tool `level_snapshot`: returns exactly these values for the running round, plus
  the enabled packages, to rebuild the level elsewhere. Only the level is rebuilt; items,
  characters, damage and monsters are not part of it.
- Why: a bot failed to reach minerals in a cave of a singleplayer campaign, and a headless server
  had no such cave to test with. `tests/vanilla_level_data.json` rebuilds that level (from the
  campaign save) on a dedicated server: the Graphite deposits are at the coordinates the campaign
  had, and the scenario fails without `mirror`.
- On a server the level is built through a Harmony prefix on the seed overload of
  `GameSession.StartRound`, only for a round `round_start` starts. Players who join such a round
  would build the level from the seed and see a different one; tools that change the game are
  disabled while players are connected anyway. The client path (singleplayer) compiles but has
  not been run.
- Scenarios start with the plugin settings of the mods in `setup.mods` at their defaults, and put
  the previous values back afterwards. Before, a scenario ran with whatever the host's settings
  file held, and that file in `ModData` is shared with the game client on the same machine: idle
  modes a player had switched on in their own game made `idle_mine_no_fallback` (CrewExpanded)
  run out of time now and then. A `mods_reload` step makes a plugin read that file again, so after one
  the defaults and the scenario's `settings` are applied again (`core_reload_restores_idle_entry`
  failed about two times in three without that).

## What changed in 0.5.0

- New computed character property `OrderObjectiveTypes`: the classes of the objectives the bot's
  orders are carried out by. It tells which class runs an order (a mod's or vanilla's) even while
  the order's priority is 0 and another objective is the current one, which `ObjectiveType` can't.
  CrewExpanded's settings scenarios use it.
- `world_spawn` with `inventory` now fails when the item doesn't fit. The game leaves such an item
  on the floor without an error, and round-start loot is random, so a small container can be full
  in one round and not the next: a scenario failed later and only sometimes. Make room first, e.g.
  `world_remove` with a `container` filter.
- `world_set` and `world_remove` with `"match": "all"` accept a filter that matches nothing: they
  change nothing and return `"matched": 0`. Emptying a container that may already be empty no
  longer needs a placeholder item. `"match": "first"` still fails on no match.

## What changed in 0.4.0

- New read-only tool `events_list`: the random events the event manager holds for the running
  round, with totals per spawn type and species, the event manager's intensity and cooldown, and
  the level's size, difficulty, biome and number of caves, wrecks and ruins. `"detail": true`
  adds one row per event with the conditions of its event set.
- Why: a monster event creates its monsters when the round starts and keeps them out of the
  game's character list until it places them, so `world_list` cannot see them. `events_list`
  counts them (`monsters_created`, `monsters_placed`).
- `tests/vanilla_events_list.json` calls it in a mission round.
- Run on a Windows dedicated server for the first time (mission rounds, vanilla and with a large
  monster mod). `tools/barotest.sh` still needs Linux; on Windows the server was started by hand
  with the mod list written to `config_player.xml`.

## What changed in 0.3.0

- Time scale: the new tool `game_time_scale`, the scenario key `time_scale` and
  `barotest.sh --time-scale N` run the simulation 1 to 16 times faster than real time.
- `game_state` shows `time_scale` and `sim_speed`; a scenario report shows `time_scale` and, for
  the steps, `sim_speed`.
- Measured on a dedicated server without clients: scenarios with 47 to 94 simulated seconds took
  50 to 100 s at 1x and 10 to 17 s at 8x. Loading a round takes as long as before.
- `tests/vanilla_bot_repairs.json` asks for its bot jobs instead of hoping for a mechanic.

## What changed in 0.2.0

- Log levels follow the game's own error flag. Red lines without it are warnings (`log_warnings`
  in a scenario report) and no longer fail a scenario.
- Errors logged while a scenario's round ends are counted for that scenario
  (`teardown_log_errors`). Errors from ending a round that an earlier scenario left running are
  reported as `previous_round_log_errors` and not counted.
- `${name}` inside a string is replaced by the entity id, so console commands can name entities.
- `round_start`: `jobs` and `lock_sub`.
- `world_set`, `world_remove`: `filter` with `match: "all"` and a cap.
- `world_get` shows a bot's objectives with C# type, priority and whether each is an order; new
  computed properties `ObjectiveType`, `ObjectiveIsOrder`, `ActiveObjective`,
  `ActiveObjectiveType`, `Objectives`, `ObjectiveTypes`, `DelayedObjectives`, `Job`, and `Speed`
  for submarines.
- New tools: `mods_settings_get`, `mods_settings_set`, `scenario_start`, `scenario_status`.
- A scenario without `setup.round` no longer starts a round: it runs in the round that is
  running, or in the lobby. (0.1.0 documented this but started a default round.)
- `console_exec` fails on an unknown command and marks red output lines as `warning`.

## Layout

```text
BaroRemote/
├── SharedProject/SharedSource/
│   ├── Plugin.cs          # Init/Dispose, pre-update hook
│   ├── Core/              # settings, main-thread job queue, game state
│   ├── Http/              # HttpListener, MCP/JSON-RPC handling, instructions for the agent
│   ├── Tools/             # the tools
│   └── Testing/           # log capture, events, conditions, scenario runner
├── ClientProject/, ServerProject/   # per-target parts
├── ContentPackageBuilder/           # filelist.xml, PluginInfo.xml
├── tests/                 # example scenarios (vanilla_*: server and client, client_*: client only)
├── tools/                 # barotest.sh, report.py
└── docs/                  # DESIGN.md, SCENARIOS.md
```

## Build for release

```bash
dotnet run --project PluginToolbox -c Release --property:BuildProjectReferences=false -- --build
```

builds all six targets into `Publish/BaroRemote/`, with `preview.jpg`. To update the Workshop item,
copy that folder into `LocalMods/BaroRemote/` and keep `steamworkshopid="3852524446"` in its
`filelist.xml`. The description for the item is in [docs/WORKSHOP.md](docs/WORKSHOP.md).
