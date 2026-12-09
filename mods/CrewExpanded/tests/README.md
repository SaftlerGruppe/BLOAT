# CrewExpanded scenarios

Automated in-game tests, run with [BaroRemote](../../BaroRemote/README.md) on a headless dedicated server. The file
format is described in [BaroRemote's SCENARIOS.md](../../BaroRemote/docs/SCENARIOS.md).

Run all of them from `mods/BaroRemote` (builds both mods, starts a server, runs, stops):

```bash
tools/barotest.sh --time-scale 16 --mod CrewExpanded ../CrewExpanded/tests/*.json
```

Most scenarios run several phases in one round, each phase checking one behaviour; the first step of a phase has a
`"comment": "Phase N: ..."`. A failure names the step, which tells the phase. Rules for adding a phase are under
[Things to know](#things-to-know).

| Scenario | Checks |
| --- | --- |
| `helm_docks_at_destination.json` | Helm H1 to H5: the captain ordered to navigate to the destination takes over near the outpost (order becomes *maintain position*), lines the sub up below the port, docks, and stays docked |
| `helm_approach_starts_in_range.json` | Helm H2: with a 30 m range the bot keeps to vanilla's route until that has brought the sub below the outpost, then docks |
| `helm_dock_switched_off.json` | Helm H7: with `helmdock` off the order stays *navigate to destination*, the autopilot stays on its route and nothing docks |
| `helm_dock_switched_off_midway.json` | Helm H7: `helmdock` switched off during an approach: the order is *navigate to destination* again, the autopilot is back on its route and nothing docks |
| `gunnery_setting_off_returns.json` | Gunnery, Off: `gunneryswitchturrets` switched off while a gunner is away from its post (sent there by the test command `bloat_crewexpanded_gunnerswitch`): it goes back to the turret it was ordered to |
| `gunnery_reorder_at_away_turret.json` | Gunnery G5: Operate Weapons given again on the turret a gunner changed to makes that turret its post; it doesn't walk back |
| `client/gunnery_switches_turret.json` | Gunnery G1 to G5, **game client only**: a gunner ordered to the lower coilgun changes to the upper one for a crawler above the sub, kills it, and returns to the lower one |
| `client/gunnery_switch_off.json` | Gunnery G6, **game client only**: with `gunneryswitchturrets` off the gunner stays at the turret it was ordered to |
| `core_storage_ranking.json` | `Destinations.FindStorage` / `StorageRank`: cabinets before crates, player restrictions rank 4, crates only as a last resort and never for items that prefer other storage |
| `core_storage_primary_no_crewcab.json` | `Destinations.FindStorage`: an item's primary container before its secondary one; never a personal locker (`crewcab`), for every order |
| `clean_order.json` | Clean Stains C2: an ordered bot cleans every stain, one "cleaned" trace line per stain (overspray included), also through the *Stains* option of Cleanup Items; paint in the sprayer comes out unused; a dismissed bot puts the fetched sprayer back (`OrderWatcher`) |
| `cleanup_option_storage.json` | Order menu (1.9.0): Cleanup Items with the *Storage* option runs Sort Storage |
| `sort_basics.json` | Sort Storage T1, T2, T4, T5, 3.5: a personal locker's contents, a floor item and a loose crate are left alone; a welding fuel tank and a bandage swap into their primary cabinets; a racked crate is unpacked and stays; dismissed while carrying, the bot stores the item |
| `sort_special_containers.json` | Sort Storage T1, T2, T7, T8, rule 4: the iron Deconstruct stored is not moved again; with the primary container full an item goes to its secondary one or stays (a bike horn stays in the pocket); a container a player restricted keeps what fits, and gets more of it |
| `sort_pockets_and_weapons.json` | Sort Storage T1, T8 and settings: once sorted, a second bot moves nothing; with "empty own pockets" off the ordered bot's pockets stay as they are, by default it puts spares away and keeps job item, held rifle, ID card and headset; with "keep a carried weapon" off a held or slung rifle is put away |
| `sort_two_bots.json` | Sort Storage T2: two bots, every item moved exactly once, no destination taken on arrival |
| `settings_all_present.json` | Settings (docs/SETTINGS.md): every setting is under its order's heading, each heading is the order's in-game name, and no label, tooltip or heading text is missing |
| `settings_order_switches.json` | Settings: Load Items, Deconstruct items and Cleanup Items switched off are left to vanilla's objectives; Mine Nearby, Clean Stains, Recycle and Sort Storage switched off give the stand-in objective; switched on again, the mod's |
| `settings_restock_off_stops_idle.json` | Settings: switching Load Items off stops idle restocking too, switching it on restores it |
| `settings_crewcabinets_allowed.json` | Settings: with crew cabinets allowed, storage keeps choosing a primary cabinet tagged `crewcab` |
| `settings_deconstruct_one_per_trip.json` | Settings: with at most one item per trip, Deconstruct items feeds one ore at a time |
| `recycle_waits.json` | Recycle R1 and settings: the bot says why it can't refill ("use the last ingredient" off, ethanol missing, the private call switched off), leaves tank and fabricator alone, and refills once the obstacle is gone |
| `settings_loot_humans_off.json` | Settings: with human enemies not looted, a dead pirate keeps everything |
| `settings_mine_min_health.json` | Settings: with minimum health 50 %, a bot at about 70 % health goes mining |
| `idle_sort.json` | Idle modes: Sort Storage's idle mode is off by default, sorts silently when on, stops starting moves when off; an order while idle sorting carries an item: the item isn't lost and the move is finished after dismissal |
| `idle_deconstruct.json` | Idle modes: Deconstruct items' idle mode is off by default, deconstructs the marked items when on; with the order switched off idle bots don't deconstruct, switched on again they do (the idle entry stays the mod's) |
| `idle_recycle_keeps_last.json` | Idle modes: Recycle's idle mode is off by default, refills when on, never uses the last ethanol aboard |
| `idle_mine_on_then_order.json` | Idle modes: Mine Nearby's idle mode is off by default; when on, the assistant collects plants outside and stores them; an order during an idle trip brings the bot in, and after dismissal the haul is stored |
| `idle_mine_dismissed_order_then_off.json` | Idle modes: a Mine Nearby order dismissed mid-trip at the defaults leaves an inert idle entry and vanilla brings the bot in; an idle mining trip turns back when the idle mode is switched off, and the haul is stored |
| `idle_mine_no_fallback.json` | Idle modes: idle mining has no any-bot fallback by default; a mechanic only goes out once the fallback is on |
| `core_mine_dismiss.json` | `OrderWatcher` + `AIObjectivePutAway`: a dismissed Mine Nearby bot stores its haul, and puts back the plasma cutter the order fetched |
| `core_mine_adoption.json` | `OrderWatcher` adoption: a new Mine Nearby order takes over the dismissed order's haul, also when the order is given again with another option |
| `core_mine_order_changed_mid_pick.json` | `OrderWatcher`: an order changed in the middle of a pick; the dismissed order stops collecting, the plant of the running pick becomes the new order's haul, and the bot keeps none (1.10.1) |
| `loaditems_options.json` | Load Items, one option per phase, through our `AIObjectiveRestock`: an empty tank goes to a refiller with room, an empty cell into a sub battery, *all* does both in one order, a spare box replaces an empty one in a coilgun loader |
| `core_round_end_cleanup.json` | Round end while a bot mines and carries a haul: no errors from the cleanup |
| `core_removed_bot_round_end_unload.json` | Round end after a tracked bot was removed mid-round: `ObjectiveTracker` resets it without a network event for the removed character; then Smoke check: same, then a plugin reload, with no "could not be fully unloaded" warning. A server reports only that failure, and headless nothing keeps a removed bot reachable |
| `core_reload_restores_idle_entry.json` | Plugin reload (`Dispose`, then `Init`): idle restocking works again afterwards |
| `restock_idle_toggle.json` | Idle restocking: an idle assistant carries an empty tank to a refiller without an order; `AutonomousEnabled` off stops that within seconds, on restores it |
| `clean_order_no_tools.json` | Clean Stains C1, C2: `StainRegistry` records stains made through `Hull.AddDecal`, the test commands list them, the order can be given; with no sprayer, then no ethanol, the ordered bot says so and waits |
| `clean_idle.json` | Clean Stains C3: an idle assistant cleans silently and puts the sprayer back; idle cleaning goes to the preferred job while one is aboard; idle bots leave the ethanol reserve alone, the order doesn't |
| `clean_two_bots.json` | Clean Stains C3, C4: two bots split six stains, each cleaned exactly once; twenty stains in two rooms are cleaned by two bots, each exactly once, without errors |
| `clean_idle_yields_to_order.json` | Clean Stains C3: an order interrupts idle cleaning; afterwards the rebuilt idle entry takes over the sprayer (`OrderWatcher`, idle path) |
| `clean_round_end_mid_cleaning.json` | Clean Stains C4: the round ends while a bot sprays, the plugin reloads, cleaning works in the next round |
| `loaditems_two_bots_one_refiller.json` | Two bots with Load Items and one free shelf slot: never both on it |
| `restock_gear_suits.json` | Gear restock: a stored suit's 10 % tank is swapped for one of at least 62.5 %, the old one stored; at a 95 % threshold with the reactor at full power, a suit in a diving suit locker that refills it is left alone, one in a cabinet isn't |
| `restock_gear_devices.json` | Gear restock with the 25 % threshold: 20 % cell swapped, 30 % cell and a carried device's cell left alone; with no charged spare the low device is left alone |
| `restock_setting_jobs.json` | `AutonomousFallback` off: a mechanic alone never restocks until `AutonomousJobs` names it; at the defaults the assistant restocks, and the mechanic only while the assistant is knocked out |
| `restock_idle_skips_npc_team.json` | A bot on a non-player team never restocks on its own; one on the crew, spawned mid-round the same way, does |
| `mine_plants_full_trip.json` | Mine Nearby (plants): out, several plants in one trip, back in, haul stored; no safety turn-back |
| `mine_turnback_rules.json` | Turn-back rules: a hurt bot stays in, hurt outside it turns back; `MiningMaxTripTime` 60 s, counted from leaving the sub; the suit's tank drops below the return floor outside |
| `mine_turnback_sub_moving.json` | Turn-back rule: the sub starts moving during the first harvest |
| `known_failing/mine_turnback_enemy.json` | Turn-back rule: a crawler comes close outside |
| `mine_low_spare_tank_stays_inside.json` | Every tank aboard low: the bot stays in and the trace says why |
| `mine_claims.json` | Three bots, three plants: each collects, none gives up on a shared target; a bot killed outside leaves no claim: another bot picks the same single plant |
| `mine_minerals_fuel_swap_then_cut.json` | Minerals: welding fuel comes out of the cutter and an oxygen tank goes in before the first shot; with no player nearby `FullPhysics` keeps the cutting bot out of simple physics, the mineral comes loose and is collected |
| `mine_minerals_wall_standoff.json` | Minerals: a mineral sunk 40 px into the wall, every bot in full physics; the bot cuts it from a stand-off, never fires with the muzzle in the rock, and frees it within 30 s of the first shot |
| `mine_minerals_in_cave.json` | Minerals: Mine Nearby reaches minerals in a cave of a level rebuilt from its level data |
| `mine_all_without_cutter_picks_plants.json` | All, with no plasma cutter aboard: plants only, no cutter fired, no mineral carried |
| `deconstruct_load.json` | Deconstruct X3, X1: a bot dismissed while carrying three marked ores puts them all back; ordered again it carries three ores in one trip, takes all twelve iron out at once and stores them; with every pocket full it carries ores in its hands and keeps the ten items it held |
| `deconstruct_output.json` | Deconstruct X2, X1: a bot dismissed while carrying output stores it (`OrderWatcher`); thirteen ores with six kinds of output (more than the five output slots) are all stored, nothing spills; with a nearly full crate linked to the deconstructor, vanilla fills the crate and the bot stores only what's left |
| `deconstruct_linked_fabricator.json` | Deconstruct X1, rule 5 (Remora): the output of a deconstructor linked to the fabricator stays; only the biggest stack is stored when the next item would spill |
| `deconstruct_two_bots.json` | Deconstruct X1, rule 2: two ordered bots, eight ores, every output stored, no bot fails to feed |
| `deconstruct_round_end_reload.json` | Deconstruct X2: the round ends while a bot carries output, the plugin reloads, a new bot's order stores everything again |
| `recycle_toolfuel.json` | Recycle R1, R7 (Tool fuel): an empty welding fuel tank is refilled with ethanol through the private `StartFabricating` and stored; the tank of a stored welding tool goes back into that tool; a bot with mechanical 0 still refills, only slower |
| `recycle_fabricator_in_use.json` | Recycle R1, 4.3: a crew member with the fabricator's screen open (stand-in for a player) keeps the bot away before a job and from loading anything mid-job; once it is closed the bot refills the tank |
| `recycle_ammo_and_all.json` | Recycle R2, R3: Ammo refills a flak cannon box (five requirements, six items), a coilgun box and a chaingun box as their own kinds and leaves an empty oxygenite tank and fuel rod alone; All then refills those too |
| `recycle_two_bots_two_fabricators.json` | Recycle R2: two bots, two tanks, two fabricators: each fabricator started once, no job fails on the other bot's items |
| `recycle_interrupted.json` | Recycle 4.2, 4.3: pulled away by a Wait order while carrying, the bot puts the items away and refills later; pulled away while the fabricator runs, it collects the tank from the output later; dismissed mid-job, it stores what it holds and the fabricator isn't started |
| `loot_vanilla.json` | Loot Bodies L1: Cleanup Items, now our subclass, still puts loose floor items away and unloads a targeted loose crate |
| `loot_order.json` | Loot Bodies L2, L5, L8: a dead hostile's gear goes to storage, the worn diving suit to a suit locker, the ID card stays; nothing is taken while a living hostile is in the room or while every suit locker is full; outpost property stays on the body; a dead crewmate, an unconscious hostile and a husked crewmate keep their items |
| `loot_docked_outpost.json` | Loot Bodies L5: no looting while docked at an outpost, even on order; the same bot still puts a floor item away |
| `loot_floor_and_two_bots.json` | Loot Bodies L2: floor items and two bodies in one order, two bots: every item stored exactly once |
| `loot_idle.json` | Loot Bodies L3: an idle assistant loots on its own only while `lootautonomousenabled` is on; an order interrupts idle looting mid-carry, nothing is dropped; dismissed, the bot loots the rest |
| `loot_idle_prefers_job.json` | Loot Bodies L3: idle looting goes to the preferred job; the fallback lets another job loot, and stops it when off |
| `loot_interrupted.json` | Loot Bodies L4: a bot dismissed while carrying loot puts it into storage; the body despawns (`despawnnow`) mid-loot and the bot gives up cleanly |
| `loot_round_end_reload.json` | Loot Bodies L4: round end mid-loot, plugin reload, a new bot loots in the next round |

## Game client only

`client/` holds scenarios that need a round in the game client; `tests/*.json` leaves them out, and on a dedicated
server they fail. A server without players switches every creature off (vanilla's `Character.UpdateAll`: nothing is
near a player), and a turret doesn't see those, so there is nothing for a gunner to shoot at. In singleplayer creatures
near the submarine stay active.

Run them with BaroRemote's `scenario_run` against a game started with BaroRemote and the mod enabled
([BaroRemote's README](../../BaroRemote/README.md)). The `helm_*` scenarios pass there too.

## Known failing

`known_failing/` holds scenarios that fail for a reason not fixed yet; `tests/*.json` leaves them out. Run them
explicitly to work on them.

- **Enemy nearby** (`mine_turnback_enemy`). A crawler spawned with `world_spawn` a few metres from the mining bot,
  alive, is never reported by `MiningSafety.FindEnemy`: the trip ends normally. A probe shows why: the crawler has
  `Enabled` false and `InDetectable` true. The game disables monsters that are far from every player, and the test
  server has no players, so `FindEnemy` (rightly) skips it. This needs a client in the round; the hand test in
  singleplayer passed.

## Things to know

- **Phases share the round and the log.** `assert` runs only at the very end, so the checks of an earlier phase are
  `wait_until` steps with `"timeout": 1` at the end of that phase. `log` conditions count from the start of the
  scenario: a `count`, `min` or `max` in a later phase is cumulative, or its text names the phase's own item or bot
  (`${ref}`). Give every spawned entity its own ref name, set a setting back at the end of its phase, and dismiss
  orders and remove leftovers before the next phase. A check that something never happens in the whole round
  (`max: 0` on a general text) needs a scenario of its own.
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
  but never cut anything (`mine_minerals_fuel_swap_then_cut`).
- **Restocking needs power.** Vanilla's Load Items check skips a refiller or charger that needs power and has none,
  and so does ours (oxygen tank shelves, the oxygen generator, battery chargers). A round started with `"bots": 0` has
  nobody to run the reactor, so restock scenarios with spawned bots switch it on first (`enablecheats`, then the
  vanilla `power` command). This, not the spawn, was why bots spawned mid-round seemed never to restock. With a round
  bot the reactor runs too, but it warms up for about a minute: until then the oxygen generator flickers around its
  minimum voltage, and a diving suit locker refills only in short bursts (at full power it adds about 1 condition per
  second, 0.5 % of a tank). The locker scenario therefore powers the reactor up before it starts.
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
