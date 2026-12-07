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
    "round": { "mode": "sandbox", "submarine": "Dugong", "level_seed": "baroremote", "bots": 2, "difficulty": 0 },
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

## setup

Runs in this order. The first failure stops the scenario; the assertions are then not checked.

| Key | Meaning |
| --- | --- |
| `mods` | Package names that must be enabled. The scenario does not enable them: start the server with them (`barotest.sh --mod Name`) or call `mods_set_enabled` first. |
| `round` | Arguments of `round_start`. A round that is still running is ended first. Without `round`, the scenario uses the round that is running. |
| `spawns` | A list of `world_spawn` argument objects. `ref` names the spawned entity. |
| `refs` | Names for entities that already exist: name → filter as in `world_list`. The first match is taken; no match is a failure. |
| `set` | A list of `world_set` argument objects. |

After `round`, the crew members are available as `$crew1`, `$crew2`, … in the order `round_start`
lists them.

## References

`"$name"` as a value anywhere in arguments and conditions is replaced by the entity id stored
under that name. Entity ids change every round, so scenarios never contain literal ids.

## steps

Each step is one of:

| Step | Meaning |
| --- | --- |
| `{ "call": TOOL, "args": {...} }` | Calls any BaroRemote tool. A failed call fails the scenario. With `"expect_error": true` it is the other way round. With `"ref": "name"` the entity the call returned (the spawned one, or the first of a list) is stored under that name. |
| `{ "tick": SECONDS }` | Lets simulated time pass. |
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
| `{ "round_running": true }` | A round is (or is not) running. |
| `{ "all": [...] }`, `{ "any": [...] }`, `{ "not": {...} }` | Combinations. |

`TARGET` is `{ "id": "$name" }` or a filter as in `world_list`, for example
`{ "kind": "character", "prefab": "crawler", "alive": true }`.

Property names are those `world_get` shows. On top of the game's own properties there are
computed ones: for characters `Vitality`, `HealthPercentage`, `IsDead`, `IsUnconscious`, `Oxygen`,
`Bleeding`, `Stun`, `Team`, `Hull`, `Order`, `OrderOption`, `Objective`, `SelectedItem`,
`InventoryCount`, `Affliction.<id>`, `Skill.<id>`; for items `Hull`, `Container` (id of the
character or item that holds it, 0 if none), `ContainedCount`, `ConditionPercentage`, `Prefab`;
for hulls `WaterPercentage`, `FireCount`; for everything `PositionX`, `PositionY`.

## Errors in the log

A scenario fails if the game logged an error while it ran, even if every assertion passed. An
exception in a mod's code that the game catches is found this way.

| Key (top level) | Meaning |
| --- | --- |
| `"allow_log_errors": true` | Logged errors are reported but do not fail the scenario. |
| `"ignore_log_errors": ["text", ...]` | Errors containing one of these texts are ignored. |

The two red notices that follow the `enablecheats` console command are never counted.

## teardown

The round is ended after the scenario. `"teardown": { "keep_round": true }` leaves it running,
to look around with the other tools afterwards.

## The report

```json
{
  "name": "expected failure: a wrong assertion",
  "passed": false,
  "failure": "assert #1: Condition of {\"id\":7244}: expected eq 100 (±0.5), was 25",
  "seconds": 6.2,
  "sim_seconds": 0.1,
  "steps": [ { "phase": "setup", "step": "round_start", "ok": true } ],
  "assertions": [ { "index": 1, "passed": false, "description": "...", "expected": "eq 100 (±0.5)", "actual": "25" } ],
  "assertions_checked": true,
  "log_errors": [],
  "logs_cursor": 25,
  "events_cursor": 1
}
```

`logs_cursor` and `events_cursor` can be passed to `logs_tail` and `events_poll` as `since_cursor` to
read everything that happened during the run.

## Examples

- `tests/vanilla_item_condition.json`: spawn an item, set a property, assert.
- `tests/vanilla_monster_dies.json`: tool calls as steps, a death event.
- `tests/vanilla_bot_repairs.json`: refs, an order, waiting for an AI to finish a job.
- `tests/failing_on_purpose.json`: fails by design; used to check that the test loop reports failures.
- `../CrewExpanded/tests/loaditems_refills_oxygen_tank.json`: a test for a code mod of this repository.
