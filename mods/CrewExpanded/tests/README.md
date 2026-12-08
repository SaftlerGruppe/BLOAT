# CrewExpanded scenarios

Automated in-game tests, run with [BaroRemote](../../BaroRemote/README.md) on a headless dedicated server. The file
format is described in [BaroRemote's SCENARIOS.md](../../BaroRemote/docs/SCENARIOS.md).

Run all of them from `mods/BaroRemote` (builds both mods, starts a server, runs, stops):

```bash
tools/barotest.sh --mod CrewExpanded ../CrewExpanded/tests/*.json
```

| Scenario | Checks |
| --- | --- |
| `core_storage_ranking.json` | `Destinations.FindStorage` / `StorageRank`: cabinets before crates, player restrictions rank 4, crates only as a last resort and never for items that prefer other storage |
| `core_mine_dismiss_puts_haul_away.json` | `OrderWatcher` + `AIObjectivePutAway`: a dismissed Mine Nearby bot stores its haul |
| `core_mine_reorder_takes_over_haul.json` | `OrderWatcher` adoption: a new Mine Nearby order takes over the dismissed order's haul |
| `core_mine_dismiss_returns_cutter.json` | `OrderWatcher` + `AIObjectivePutAway`: the plasma cutter the order fetched goes back |
| `loaditems_refills_oxygen_tank.json` | Load Items order: an empty tank goes from a cabinet into a refiller with room (the shelf with a free slot, or the oxygen generator once powered) |
| `core_mine_option_change.json` | `OrderWatcher` adoption when the order is given again with another option |
| `core_round_end_cleanup.json` | Round end while a bot mines and carries a haul: no errors from the cleanup |
| `core_round_end_removed_bot.json` | Round end after a tracked bot was removed mid-round: `ObjectiveTracker` resets it without a network event for the removed character |
| `core_unload_after_removed_bot.json` | Smoke check: same, then a plugin reload, with no "could not be fully unloaded" warning. A server reports only that failure, and headless nothing keeps a removed bot reachable |
| `core_reload_restores_idle_entry.json` | Plugin reload (`Dispose`, then `Init`): idle restocking works again afterwards |
| `restock_idle_refills_oxygen_tank.json` | Idle restocking (the job's autonomous entry, Core `AutonomousObjectives`): same, without an order |
| `clean_c1_stains_and_order.json` | Clean Stains C1: `StainRegistry` records stains made through `Hull.AddDecal`, the test commands list them, the order can be given |
| `clean_order_cleans_stains.json` | Clean Stains C2: an ordered bot fetches a sprayer and ethanol and cleans every stain |
| `clean_paint_swapped_for_ethanol.json` | Clean Stains C2, rule 1: paint in the sprayer comes out unused before any spraying |
| `clean_order_without_tools.json` | Clean Stains C2: no sprayer, then no ethanol: the ordered bot says so and waits |
| `clean_dismiss_returns_sprayer.json` | Clean Stains C2: a dismissed bot puts the fetched sprayer back (`OrderWatcher`) |
| `clean_idle_cleans_and_returns_sprayer.json` | Clean Stains C3: an idle assistant cleans silently and puts the sprayer back |
| `clean_overspray_counts_neighbour.json` | Clean Stains trace: a stain the spray wipes out next to the target gets its own "cleaned" line, so tests can count one line per stain |
| `clean_idle_prefers_job.json` | Clean Stains C3: idle cleaning goes to the preferred job while one is aboard |
| `clean_two_bots_share_stains.json` | Clean Stains C3, rule 2: two bots split the stains, each cleaned exactly once |
| `clean_idle_yields_to_order.json` | Clean Stains C3: an order interrupts idle cleaning; afterwards the rebuilt idle entry takes over the sprayer (`OrderWatcher`, idle path) |
| `clean_idle_keeps_ethanol_reserve.json` | Clean Stains C3, rule 7: idle bots leave the ethanol reserve alone; the order doesn't |
| `clean_many_stains.json` | Clean Stains C4: twenty stains in two rooms, two bots clean each exactly once without errors |
| `clean_round_end_mid_cleaning.json` | Clean Stains C4: the round ends while a bot sprays, the plugin reloads, cleaning works in the next round |
| `loaditems_batteries_charges_cell.json` | Load Items (battery cells): an empty cell goes into a sub battery, through our `AIObjectiveRestock` |
| `loaditems_ammo_replaces_empty_box.json` | Load Items (turret ammo): a spare box replaces an empty one in a coilgun loader |
| `loaditems_all_option.json` | Load Items (all, our fourth option): one order restocks a tank and a cell |
| `loaditems_two_bots_one_refiller.json` | Two bots with Load Items and one free shelf slot: never both on it |
| `restock_gear_suit_tank.json` | Gear restock: a stored suit's 10 % tank is swapped for one of at least 62.5 %, the old one stored |
| `restock_gear_device_threshold.json` | Gear restock with the 25 % threshold: 20 % cell swapped, 30 % cell and a carried device's cell left alone |
| `restock_gear_no_supply_idles.json` | Gear restock with no charged spare: the low device is left alone |
| `known_failing/restock_gear_locker_left_alone.json` | Gear restock: a suit in a working diving suit locker is left alone, one in a cabinet isn't |
| `restock_setting_autonomous_toggle.json` | `AutonomousEnabled` off stops idle restocking within seconds; on restores it |
| `known_failing/restock_setting_preferred_jobs.json` | `AutonomousJobs`: the assistant restocks; a mechanic only while the assistant is knocked out |
| `known_failing/restock_setting_no_fallback.json` | `AutonomousFallback` off: a mechanic alone never restocks until `AutonomousJobs` names it |
| `known_failing/restock_idle_skips_npc_team.json` | A bot on a non-player team never restocks on its own; one on the crew, spawned the same way, does |
| `mine_plants_full_trip.json` | Mine Nearby (plants): out, several plants in one trip, back in, haul stored; no safety turn-back |
| `mine_turnback_low_tank.json` | Turn-back rule: the suit's tank drops below the return floor outside |
| `mine_turnback_health.json` | Turn-back rule: a hurt bot stays in; hurt outside, it turns back |
| `mine_turnback_time_limit.json` | Turn-back rule: `MiningMaxTripTime` 60 s, counted from leaving the sub, during a harvest |
| `mine_turnback_sub_moving.json` | Turn-back rule: the sub starts moving during the first harvest |
| `known_failing/mine_turnback_enemy.json` | Turn-back rule: a crawler comes close outside |
| `mine_low_spare_tank_stays_inside.json` | Every tank aboard low: the bot stays in and the trace says why |
| `mine_three_bots_spread.json` | Three bots, three plants: each collects, none gives up on a shared target |
| `mine_death_releases_claim.json` | A bot killed outside leaves no claim: another bot picks the same single plant |
| `mine_minerals_cut_far_from_players.json` | Minerals with no player nearby: `FullPhysics` keeps the cutting bot out of simple physics, the mineral comes loose and is collected |
| `mine_minerals_wall_standoff.json` | Minerals: a mineral sunk 40 px into the wall, every bot in full physics; the bot cuts it from a stand-off, never fires with the muzzle in the rock, and frees it within 30 s of the first shot |
| `mine_minerals_welding_fuel_swapped.json` | Minerals: welding fuel comes out of the cutter and an oxygen tank goes in before the first shot |
| `mine_all_without_cutter_picks_plants.json` | All, with no plasma cutter aboard: plants only, no cutter fired, no mineral carried |
| `deconstruct_output_to_storage.json` | Deconstruct X1: three iron ores are deconstructed and all twelve iron end up in a cabinet, none left in the deconstructor or on the bot |
| `deconstruct_no_spill.json` | Deconstruct X1: thirteen ores with six kinds of output (more than the five output slots): everything is stored, nothing spills |
| `deconstruct_linked_container.json` | Deconstruct X1: a deconstructor linked to a nearly full crate: vanilla fills the crate, the bot stores only what's left |
| `deconstruct_linked_fabricator.json` | Deconstruct X1, rule 5 (Remora): the output of a deconstructor linked to the fabricator stays; only the biggest stack is stored when the next item would spill |
| `deconstruct_two_bots.json` | Deconstruct X1, rule 2: two ordered bots, eight ores, every output stored, no bot fails to feed |
| `deconstruct_dismiss_puts_output_away.json` | Deconstruct X2: a bot dismissed while carrying output puts it into storage (`OrderWatcher`) |
| `deconstruct_load_one_trip.json` | Deconstruct X3: three marked ores are carried over in one trip and fed together; all twelve iron are taken out at once and stored |
| `deconstruct_load_full_pockets.json` | Deconstruct X3: with every pocket full, the bot carries ores in its hands and keeps the ten items it held; everything is stored |
| `deconstruct_load_dismissed.json` | Deconstruct X3: a bot dismissed while carrying a load of marked ores puts them all back into storage, none fed or left on the bot |
| `deconstruct_round_end_reload.json` | Deconstruct X2: the round ends while a bot carries output, the plugin reloads, a new bot's order stores everything again |

## Known failing

`known_failing/` holds scenarios that fail for a reason not fixed yet; `tests/*.json` leaves them out. Run them
explicitly to work on them.

- **Idle restocking by bots spawned mid-round** (`restock_setting_preferred_jobs`, `restock_setting_no_fallback`,
  `restock_idle_skips_npc_team`). These need named bots (vanilla's `giveaffliction` and `heal` find characters by
  name), so they spawn them with `world_spawn`, like vanilla's `spawn` command. Such a bot now gets the restock entry
  (the fix in `Plugin.CreateRestockObjective`: its team is set only after it is created), but it still never
  restocks: the target list stays empty where a round bot in the same setup restocks
  (`restock_idle_refills_oxygen_tank`, `restock_setting_autonomous_toggle`). `HomeSub` and the round-start hook were
  ruled out. Only bots added mid-round by a console or BaroRemote spawn are affected as far as known; campaign hires
  and round-start crews restock.
- **A suit in a working diving suit locker** (`restock_gear_locker_left_alone`). The scenario first checks that the
  locker really refills the suit's tank (it rises, slowly: about 0.3 points in 30 s in this sandbox), then orders Load
  Items. The bot still swaps that tank. The rule's check, vanilla's `ConditionIncreasedRecently`, apparently doesn't
  catch a refill that slow. A mod question, not a test one: needs a decision on how "being refilled" is detected.
- **Enemy nearby** (`mine_turnback_enemy`). A crawler spawned with `world_spawn` a few metres from the mining bot,
  alive, is never reported by `MiningSafety.FindEnemy`: the trip ends normally. A probe shows why: the crawler has
  `Enabled` false and `InDetectable` true. The game disables monsters that are far from every player, and the test
  server has no players, so `FindEnemy` (rightly) skips it. This needs a client in the round; the hand test in
  singleplayer passed.

## Things to know

- **Cheat commands with an item** (`bloat_crewexpanded_storage`) take an item identifier, not an id; the newest item
  of that kind is used. BaroRemote 0.2.0 can put a ref into a command line (`${name}`), but that gives an entity id.
- **Vanilla commands find characters by name** (`giveaffliction`, `heal`, `kill`), so scenarios that use them spawn
  their bots with `world_spawn` (`prefab: "human"`, `job`, `name`) instead of using the round's bots.
- **Spawns run before refs** in `setup`. A spawn that goes into a container found by `refs` belongs in `steps`.
- **Mine Nearby needs a still sub.** A sandbox sub without a crew at the helm drifts, and the order waits for the sub
  to stop. New scenarios use `"lock_sub": true` in `round`; older ones still lock it with the vanilla `locky` and
  `lockx` cheats as their first steps, which does the same.
- **Minerals need full physics.** With no client connected, vanilla's `AICharacter.Update` puts every bot into simple
  physics (the distance to the closest player is `float.MaxValue`), which disables its limbs. Since 1.2.1 the order
  keeps a cutting bot in full physics (`FullPhysics`), so mineral scenarios work headless; before that the cutter fired
  but never cut anything (`mine_minerals_cut_far_from_players`).
- **Restocking needs room and a stored spare.** The Dugong's oxygen tank shelves start full, and restocking only
  targets refillers with a free slot, so the restock scenarios take one full tank out first. The empty tank goes into a
  cabinet: a loose one may be stored by vanilla's Cleanup Items, and the scenario would pass without our code.
- **Objective names:** an objective made from an order, including an idle entry, is renamed by vanilla to the order's
  identifier (`AIObjectiveManager.CreateObjective`), and BaroRemote's `Objective` shows that name. So a bot restocking
  on its own shows `loaditems`, not `bloat_crewexpanded_restock`.
- **Errors at teardown are counted** (BaroRemote 0.2.0): an error while the round ends fails the scenario. Ending the
  round as a step (`round_end`) still helps to check the log right after it.
- **Entity ids are reused.** A removed item's id can go to the next spawned one; always use the `ref` a step returns.
- **Stains aren't entities.** BaroRemote can't list or assert on them; the Clean Stains scenarios check the trace
  (`bloat_crewexpanded_cleantrace on`) and the count line of `bloat_crewexpanded_stains` (`count=N, cleanable=N.`, with
  the comma and full stop, so `count=0` doesn't also match `count=10`). Stains are placed with
  `bloat_crewexpanded_spawnstains KIND COUNT ITEM`, next to the newest item of that identifier (a marker spawned in the
  room), since a server console has no room of its own.
- **No sprayer or ethanol on the Dugong.** The Clean Stains scenarios spawn them into cabinets; idle cleaning needs more
  ethanol bottles than the reserve setting (default 3).
- **Never use the vanilla `cleanhulls` command** in a Clean Stains scenario: it cleans everything without our code.
- **Deconstructors need power.** A sandbox round runs no reactor, so the Deconstruct scenarios set the deconstructor's
  `PowerConsumption` to 0 (it then works unpowered). Its output goes to the best storage for the bot's position, which
  on the Humpback is one of two cabinets; the scenarios accept either, by exact count, and check that the output is
  nowhere else.
