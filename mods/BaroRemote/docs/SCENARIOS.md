# Scenario files

A scenario is a JSON file that sets up a round, does things in it and checks the outcome.
Scenarios live in the `tests/` folder of the mod they test. They are run by the `scenario_run`
tool, or from the shell by `tools/barotest.sh`.

The file is plain JSON. `scenario_run` takes the content of the file as its `scenario` argument;
the plugin itself reads no files.

```json
{
  "name": "vanilla: an ordered mechanic repairs a damaged pump",
  "description": "Free text for humans.",
  "setup": {
    "mods": ["CrewExpanded"],
    "round": { "mode": "sandbox", "submarine": "Dugong", "level_seed": "baroremote", "jobs": ["mechanic", "engineer"], "lock_sub": true, "difficulty": 0 },
    "settings": [
      { "package": "CrewExpanded", "setting": "restockthreshold", "value": 0.5 }
    ],
    "spawns": [
      { "ref": "tank", "kind": "item", "prefab": "oxygentank", "inventory": "$crew1" }
    ],
    "refs": {
      "mechanic": { "kind": "character", "job": "mechanic", "team": "Team1" },
      "pump": { "kind": "item", "tag": "pump" }
    },
    "set": [
      { "id": "$pump", "property": "Condition", "value": 20 }
    ]
  },
  "steps": [
    { "call": "character_order", "args": { "character": "$mechanic", "action": "order", "order": "repairsystems" } },
    { "tick": 2 },
    { "wait_until": { "property": "Condition", "of": { "id": "$pump" }, "op": "gt", "value": 80 }, "timeout": 180 }
  ],
  "assert": [
    { "property": "Order", "of": { "id": "$mechanic" }, "value": "repairsystems" },
    { "property": "Condition", "of": { "id": "$pump" }, "op": "ge", "value": 80 }
  ]
}
```

## Top-level keys

| Key | Meaning |
| --- | --- |
| `name`, `description` | For the report and for humans. |
| `time_scale` | A whole number from 1 to 16: how many simulated seconds pass per real second while the scenario runs. Default: the scale that is set when the scenario starts (1 unless `game_time_scale` or `barotest.sh --time-scale` changed it). See [Time scale](#time-scale). |
| `setup`, `steps`, `assert`, `teardown` | Described below. |
| `allow_log_errors`, `ignore_log_errors`, `fail_on_log_warnings` | See [Errors in the log](#errors-in-the-log). |

## Time scale

All times in a scenario (`tick`, `timeout`, the properties of the game) are simulated seconds. With
`"time_scale": 8` the game runs eight of its updates in the time of one, so the same scenario
needs about an eighth of the waiting time. Each update still simulates 1/60 s: physics, AI and
status effects compute exactly what they compute at 1x. Loading a round takes as long as before.

```bash
tools/barotest.sh --time-scale 8 tests/vanilla_*.json     # for every scenario that does not set its own
```

- The scale ends with the scenario: the value from before is put back, also when the scenario
  fails or is abandoned.
- A step can change it on the way (`{ "call": "game_time_scale", "args": { "scale": 1 } }`), for
  example to slow down for the part under test.
- The report shows `time_scale` and `sim_speed`, the speed the steps really ran at. A busy round
  on a slow machine stays below the scale; the scenario is still correct, only slower.
- **Not the same run, only a faster one.** Two runs of a scenario differ from each other at 1x
  too, and a time scale is one more difference. A scenario that passes at 1x and fails at 8x was usually close to its timeout or depends on
  something below.
- **What does not speed up:** anything that reads the wall clock. In the game that is the
  server's respawn and shuttle countdowns, votes and the network update interval (they use
  `DateTime.Now`). In mods it is every timer built on `DateTime` or `Stopwatch`; a mod
  timer built on `Timing.TotalTime` or on `deltaTime` speeds up with the game. Give a scenario
  that waits for such a timer `"time_scale": 1`.
- **Work on other threads** finishes after more simulated time than at 1x, because it takes the
  same real time. The simulation itself (AI, pathfinding, physics) runs on the main thread and is
  not affected; mod loading, Workshop and network transfers are, and so is a mod's own
  background task.
- The scale falls back to 1 when a player connects, and cannot be set while players are
  connected (it is a mutating tool).

## setup

Runs in this order. The first failure stops the scenario; the assertions are then not checked.

| Key | Meaning |
| --- | --- |
| `mods` | Package names that must be enabled. The scenario does not enable them: start the server with them (`barotest.sh --mod Name`) or call `mods_set_enabled` first. Their plugin settings are set to their defaults for the scenario (and put back afterwards), so a test never depends on what the host's settings file holds: the game client on the same machine shares it. A `mods_reload` step makes a plugin read that file again, so after one the defaults and the scenario's `settings` are applied again; a setting changed by an earlier step is not. |
| `round` | Arguments of `round_start`, among them `bots`, `jobs` (job identifiers for the bots, in crew order), `lock_sub` (hold the submarine in place), `mission` or `mission_type` (mission mode on a server and a client, pvp on a server: a given mission prefab, or one type for the game to pick from; see [A loadout and a mission](#a-loadout-and-a-mission)), `control` (client only: `first` makes the first crew member the player's character; by default the whole crew are bots, as on a server) and `level_data`, `mirror`, `sub_position` (a given level; see [A level from a campaign](#a-level-from-a-campaign)). A round that is still running is ended first. Without `round` nothing is started or ended: the scenario runs in the round that is running, or in the lobby (for mod tools, or when the steps start rounds themselves). |
| `spawns` | A list of `world_spawn` argument objects. `ref` names the spawned entity. |
| `refs` | Names for entities that already exist: name → filter as in `world_list`. The first match is taken; no match is a failure. |
| `set` | A list of `world_set` argument objects: one `id`, or a `filter` with `"match": "all"`. |
| `settings` | A list of `mods_settings_set` argument objects: plugin settings of the mod under test, applied after the defaults above. They are put back when the scenario ends. |

Note the order: `spawns` runs before `refs`, so a spawn cannot use a name from `refs`. Look the
entity up in a step instead (`world_list` with `"ref"`) and spawn in a later step.

After `round`, the crew members are available as `$crew1`, `$crew2`, … in the order `round_start`
lists them. With `jobs`, `$crew1` has the first job of the list.

**Use `lock_sub` when positions matter.** A submarine nobody steers drifts: the Dugong rose about
100 m in the first minute of a sandbox round, which broke pathfinding outside the hull. The lock
is the same as the vanilla console cheats `lockx` and `locky` and ends with the round.

### A level from a campaign

A level seed alone does not rebuild a campaign level: the game picks the biome, size and
generation parameters from the seed. To test in a level found while playing (a cave, a wreck),
give the whole level data:

1. In the running game, call `level_snapshot`. It returns `level_data`, `mirror` and
   `sub_position`. Without a running BaroRemote there, take the `<Level .../>` element of the
   connection from the campaign save (a gzipped file; the element sits inside `<connection
   i="N">`). The level is mirrored when the campaign travels the connection backwards: the
   current location is not the first one in the connection's `locations`.
2. Pass the three to `round` in sandbox mode, with `lock_sub`, and without `level_seed` and
   `difficulty` (the level data holds both).

The same content packages must be enabled that shape levels, or the level comes out different.
Only the level is rebuilt: set up items, characters and damage in the scenario as usual.
`tests/vanilla_level_data.json` is an example.

### A loadout and a mission

A crew and a boat of a given experience, and a given mission, without a campaign:

```json
"setup": {
  "round": { "mode": "mission", "submarine": "Dugong", "level_seed": "trip1", "jobs": ["captain", "mechanic"], "mission": "killhammerhead" },
  "set": [
    { "id": "$crew1", "property": "skill.all", "value": 60 },
    { "filter": { "kind": "item", "tag": "pump", "submarine": "main" }, "match": "all", "component": "Pump", "property": "MaxFlow", "scale": 1.2 }
  ]
},
"steps": [
  { "call": "character_talents", "args": { "id": "$crew2", "count": 6 } },
  { "call": "submarine_upgrade", "args": { "upgrade": "increaseenginemaxforce", "level": 2 } },
  { "call": "submarine_upgrade", "args": { "upgrade": "increasewallhealth", "level": 2 } }
]
```

- `skill.<id>` and `skill.all` set the base level; assert it with `BaseSkill.<id>`.
- `character_talents` with `count` gives the same talents every time (the tree's order, no
  randomness); `talents` takes a list or `"all"`.
- `submarine_upgrade` sets an absolute level within the submarine's limit for its tier and class
  (`ignore_max` to go past it). Without `upgrade` it lists the upgrades and their limits. On a
  server the walls start every round at `increasewallhealth` level 2: that is the server's default
  disembark perk `hullupgradesteel` (cost 0).
- The filter's `"submarine": "main"` leaves out shuttles, drones, wrecks and outposts.
- With the same `level_seed`, `difficulty` and `mission` the round is the same. Without
  `difficulty` a round takes the one the previous round left on the server. `events_list` lists
  what the mission placed: monsters, a nest, minerals, the beacon station.

## References

`"$name"` as a value anywhere in arguments and conditions is replaced by the entity id stored
under that name, as a number. Entity ids change every round, so scenarios never contain literal
ids.

`${name}` inside a longer string is replaced by the id as text. This is how a console command or
a log text names an entity:

```json
{ "call": "console_exec", "args": { "command": "somecommand ${tank} now" } }
```

An unknown `${name}` fails the step (or the assertion) and lists the known names. A whole value
`"$name"` that is not a known name is left as it is.

**Ids are reused.** When an entity is removed, the game may give its id to the next entity that
spawns. A name keeps pointing at the id, not at the entity: after `world_remove`, give the
replacement its own name (`"ref"` on the spawn step) and do not use the old one again.
`{ "exists": { "id": "$name" } }` after a removal can be true for a different entity.

## steps

Each step is one of:

| Step | Meaning |
| --- | --- |
| `{ "call": TOOL, "args": {...} }` | Calls any BaroRemote tool except the scenario tools. A failed call fails the scenario. With `"expect_error": true` it is the other way round. With `"ref": "name"` the entity the call returned (the spawned one, or the first of a list) is stored under that name. |
| `{ "tick": SECONDS }` | Lets simulated time pass (at most 600 s). |
| `{ "wait_until": CONDITION, "timeout": SECONDS }` | Waits until the condition holds. Default timeout 30 s, at most 600 s. Not met in time: the scenario fails with the expected and the last actual value. |

Any other key (`comment`, for example) is ignored. One scenario may run for at most 14 minutes.

## Conditions

Used by `assert`, by `wait_until` steps and by the `wait_until` tool.

| Condition | Passes when |
| --- | --- |
| `{ "property": NAME, "of": TARGET, "op": OP, "value": V }` | The property compares as stated. `op`: `eq` (default), `ne`, `lt`, `le`, `gt`, `ge`, `contains`, `matches` (regular expression). Optional: `tolerance` for numbers, `component` for a property of an item component (`"component": "Pump"`), `match`: `first` (default), `all` or `any` when the target is a filter. |
| `{ "exists": TARGET }` | At least one entity matches. Optional `min`, `max`, `count`. |
| `{ "event": TYPE, "where": {...} }` | At least one such event was recorded since the scenario started. Optional `min`, `max`. Event types are listed in the description of `events_poll`. |
| `{ "log": TEXT, "level": "error" }` | At least one console line since the scenario started contains the text. Optional `min`, `max`. |
| `{ "mission": PREFAB, "type": T, "state": N }` | Counts the round's missions: `PREFAB` is an identifier or `"*"`; `type` and `state` are optional filters. Default: at least 1; optional `min`, `max`, `count`. |
| `{ "round_running": true }` | A round is (or is not) running. |
| `{ "all": [...] }`, `{ "any": [...] }`, `{ "not": {...} }` | Combinations. |

`TARGET` is `{ "id": "$name" }` or a filter as in `world_list`, for example
`{ "kind": "character", "prefab": "crawler", "alive": true }`.

Property names are those `world_get` shows. On top of the game's own properties there are
computed ones: for characters `Vitality`, `HealthPercentage`, `IsDead`, `IsUnconscious`, `Oxygen`,
`Bleeding`, `Stun`, `Team`, `Job`, `Hull`, `Order`, `OrderOption`, `SelectedItem`,
`InventoryCount`, `Affliction.<id>`, `Skill.<id>` (the effective level, with what clothing and
talents add), `BaseSkill.<id>` (the level `world_set` sets), `Talent.<id>` (true or false),
`TalentCount`, `Talents` (comma-separated, sorted) and the objective properties below; for items
`Hull`, `Container` (id of the character or item that holds it, 0 if none), `ContainedCount`,
`ConditionPercentage`, `Prefab`; for items and structures (walls) `Upgrade.<id>` (the level of a
submarine upgrade, 0 if none); for hulls `WaterPercentage`, `FireCount`; for submarines `Speed`,
`VelocityX`, `VelocityY` (m/s); for everything `PositionX`, `PositionY`.

### What a bot is doing

| Property | Value |
| --- | --- |
| `Objective` | Identifier of the current objective, with details in brackets for some (`operatereactor (Reactor)`). |
| `ObjectiveType` | Its C# class, e.g. `AIObjectiveRepairItems`. |
| `ObjectiveIsOrder` | `true` if the current objective carries out an order. |
| `ActiveObjective`, `ActiveObjectiveType` | The deepest sub-objective: what the bot does this moment (often `AIObjectiveGoTo`). |
| `Objectives`, `ObjectiveTypes` | All autonomous objectives the bot has, comma-separated identifiers or classes. Use `contains`. |
| `DelayedObjectives`, `DelayedObjectiveTypes` | Objectives the game will add after a delay. |
| `OrderObjectiveTypes` | The classes of the objectives the bot's orders are carried out by, comma-separated. Shows which class runs an order even while its priority is 0 and another objective is current. Use `contains`, or `not` around it. |

`Objective` alone does not tell an order from the bot's own idea. The game names an objective
made from an order after the order, so a bot ordered to *Load Items* and a bot that restocks on
its own can both show `loaditems`. Check `ObjectiveIsOrder` or `Order` as well, and
`ObjectiveType` when two classes share an identifier. `world_get` lists every objective with
identifier, type and priority under `ai.objectives`, the orders under `ai.orders`.

## Errors in the log

A scenario fails if the game logged an error while it ran, even if every assertion passed. An
exception in a mod's code that the game catches is found this way.

**What counts as an error.** A line the game itself flagged as one: everything that goes through
`DebugConsole.ThrowError` or `LogError`, which includes caught exceptions and content-loading
errors. The colour does not decide. A line that is printed in red without that flag (vanilla
does this for messages like "Failed to trigger event", mods for notices like "Plugin unloaded.")
is a warning: the report lists it under `log_warnings` and the scenario still passes.

| Key (top level) | Meaning |
| --- | --- |
| `"allow_log_errors": true` | Logged errors are reported but do not fail the scenario, during the run and during teardown. |
| `"ignore_log_errors": ["text", ...]` | Errors and red lines containing one of these texts are ignored. |
| `"fail_on_log_warnings": true` | Red lines fail the scenario too. |

The two red notices that follow the `enablecheats` console command are never listed.

## teardown

The round is ended after the scenario, and plugin settings changed by the scenario are put back.

Ending a round runs mod code as well. Errors logged while the round ends are reported as
`teardown_log_errors` and fail the scenario, like errors during the run.

| Key (in `teardown`) | Meaning |
| --- | --- |
| `"keep_round": true` | Leaves the round running, to look around with the other tools afterwards. What that round logs when it ends is then outside this report. |
| `"allow_log_errors": true` | Errors logged while the round ends are reported but do not fail the scenario. |

When the setup of a scenario has to end a round that was left running, the errors logged by
that are reported as `previous_round_log_errors`. They belong to the earlier round and do not
fail the scenario that happens to come next.

## The report

```json
{
  "name": "expected failure: a wrong assertion",
  "passed": false,
  "failure": "assert #1: Condition of {\"id\":7244}: expected eq 100 (±0.5), was 25",
  "seconds": 6.2,
  "sim_seconds": 0.1,
  "time_scale": 1,
  "steps": [ { "phase": "setup", "step": "round_start", "ok": true } ],
  "assertions": [ { "index": 1, "passed": false, "description": "...", "expected": "eq 100 (±0.5)", "actual": "25" } ],
  "assertions_checked": true,
  "log_errors": [],
  "log_warnings": [],
  "teardown_log_errors": [],
  "logs_cursor": 25,
  "events_cursor": 1
}
```

`seconds` is real time and includes loading the round; `sim_seconds` is simulated time. When the
steps took at least a second, `sim_speed` is the simulated seconds per real second they ran at:
about the `time_scale`, less if the machine could not keep up.

`logs_cursor` and `events_cursor` can be passed to `logs_tail` and `events_poll` as `since_cursor` to
read everything that happened during the run.

## Running a scenario from an MCP client

`scenario_run` answers when the scenario is over. An MCP client that gives up on a call after
about a minute (Claude Code does) never sees that answer for a longer scenario. Use
`scenario_start` with the same argument, then `scenario_status` with `"wait": 50` until `state`
is `finished` (the report is in `report`) or `failed` (the scenario could not run at all). While
it runs, `steps_done` shows how far it is. Only one scenario runs at a time.
`tools/barotest.sh` has no such limit.

## Examples

- `tests/vanilla_item_condition.json`: spawn an item, set a property, assert.
- `tests/vanilla_monster_dies.json`: tool calls as steps, a death event.
- `tests/vanilla_bot_repairs.json`: refs, an order, waiting for an AI to finish a job.
- `tests/vanilla_refs_in_strings.json`: `${name}` in a console command, a red line that is no error.
- `tests/vanilla_round_jobs_and_lock.json`: chosen bot jobs, a submarine held in place.
- `tests/vanilla_steer_order_sets_destination.json`: an order that changes what a device is set to.
- `tests/vanilla_unknown_argument.json`: calls that are expected to fail (`expect_error`).
- `tests/client_read_player_character.json`: a scenario for the game client only. Files named
  `client_*` are left out by `tests/vanilla_*.json` and fail on a dedicated server.
- `tests/vanilla_batch_set_and_remove.json`: `filter` with `match: "all"`, and the cap.
- `tests/vanilla_objective_inspection.json`: telling an order from an autonomous objective.
- `tests/vanilla_time_scale.json`: a time scale for the whole scenario, changed by a step.
- `tests/vanilla_events_list.json`: a mission round, listing the random events and their hidden monsters.
- `tests/vanilla_level_data.json`: a campaign level rebuilt from its level data, the submarine placed above a cave.
- `tests/vanilla_crew_loadout.json`: skills with `world_set`, talents with `character_talents`.
- `tests/vanilla_submarine_upgrades.json`: the game's upgrades, walls, the `submarine` filter, `scale`.
- `tests/vanilla_mission_choice.json`: four missions on one seed and a pvp one, the `mission` condition.
- `tests/client_mission_choice.json`: a mission round in the game client (client only).
- `tests/vanilla_reference_loadout.json`: a veteran and a novice crew and an upgraded boat in a mission round.
- `tests/failing_on_purpose.json`: fails by design; used to check that the test loop reports failures.
- `../CrewExpanded/tests/loaditems_options.json`: a test for a code mod of this repository.
