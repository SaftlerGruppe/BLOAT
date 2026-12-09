# CrewExpanded scenarios

Automated in-game tests, run with [BaroRemote](../../BaroRemote/README.md) on a headless dedicated server. The file
format is described in [BaroRemote's SCENARIOS.md](../../BaroRemote/docs/SCENARIOS.md).

Run all of them from `mods/BaroRemote` (builds both mods, starts a server, runs, stops):

```bash
tools/barotest.sh --mod CrewExpanded ../CrewExpanded/tests/*.json
```

| Scenario | Checks |
| --- | --- |
| `helm_docks_at_destination.json` | Helm H1 to H5: the captain ordered to navigate to the destination takes over near the outpost (order becomes *maintain position*), lines the sub up below the port, docks, and stays docked |
| `helm_approach_starts_in_range.json` | Helm H2: with a 30 m range the bot keeps to vanilla's route until that has brought the sub below the outpost, then docks |
| `helm_dock_switched_off.json` | Helm H7: with `helmdock` off the order stays *navigate to destination*, the autopilot stays on its route and nothing docks |
| `client/gunnery_switches_turret.json` | Gunnery G1 to G5, **game client only**: a gunner ordered to the lower coilgun changes to the upper one for a crawler above the sub, kills it, and returns to the lower one |
| `client/gunnery_switch_off.json` | Gunnery G6, **game client only**: with `gunneryswitchturrets` off the gunner stays at the turret it was ordered to |
| `core_storage_ranking.json` | `Destinations.FindStorage` / `StorageRank`: cabinets before crates, player restrictions rank 4, crates only as a last resort and never for items that prefer other storage |
| `core_storage_primary_no_crewcab.json` | `Destinations.FindStorage`: an item's primary container before its secondary one; never a personal locker (`crewcab`), for every order |
| `cleanup_option_stains.json` | Order menu (1.9.0): Cleanup Items with the *Stains* option runs Clean Stains |
| `cleanup_option_storage.json` | Order menu (1.9.0): Cleanup Items with the *Storage* option runs Sort Storage |
| `sort_moves_to_primary.json` | Sort Storage T1: a welding fuel tank leaves the medical cabinet for the engineering cabinet, a bandage goes the other way |
| `sort_primary_full.json` | Sort Storage T1, T8: primary container full: a screwdriver goes to its secondary container, a welding fuel tank already in its secondary one stays, a bike horn with no container for it stays in the bot's pocket |
| `sort_second_run_moves_nothing.json` | Sort Storage T1: once sorted, a second bot with the order moves nothing |
| `sort_skips_lockers_and_floor.json` | Sort Storage T1, T4, T5: a personal locker's contents and an item on the floor are left alone |
| `sort_pockets_first.json` | Sort Storage T8: the bot puts away a spare bandage and titanite it carries; its job item, held rifle, ID card and headset stay; another bot's pockets are untouched |
| `sort_respects_restrictions.json` | Sort Storage T1, rule 4: a container a player restricted keeps what fits, and gets more of it |
| `sort_racked_crates.json` | Sort Storage T2: a crate in the crate rack is unpacked into the cabinets and stays; a loose crate is left to Cleanup Items |
| `sort_keeps_other_orders_work.json` | Sort Storage T2, T7: the iron Deconstruct stored is not moved again |
| `sort_two_bots.json` | Sort Storage T2: two bots, every item moved exactly once, no destination taken on arrival |
| `sort_dismiss_mid_carry.json` | Sort Storage 3.5: dismissed while carrying, the bot stores the item through the shared put-away |
| `settings_all_present.json` | Settings (docs/SETTINGS.md): every setting is under its order's heading, each heading is the order's in-game name, and no label, tooltip or heading text is missing |
| `settings_takeovers_off_vanilla.json` | Settings: Load Items, Deconstruct items and Cleanup Items switched off are left to vanilla's objectives; switched on again, the mod's |
| `settings_new_orders_off.json` | Settings: Mine Nearby, Clean Stains, Recycle and Sort Storage switched off give an ordered bot the stand-in objective; switched on again, the real one (needs BaroRemote 0.5.0) |
| `settings_restock_off_stops_idle.json` | Settings: switching Load Items off stops idle restocking too, switching it on restores it |
| `settings_crewcabinets_allowed.json` | Settings: with crew cabinets allowed, storage keeps choosing a primary cabinet tagged `crewcab` |
| `settings_deconstruct_one_per_trip.json` | Settings: with at most one item per trip, Deconstruct items feeds one ore at a time |
| `settings_recycle_keeps_last.json` | Settings: with "use the last ingredient" off, Recycle keeps the last ethanol until allowed |
| `settings_loot_humans_off.json` | Settings: with human enemies not looted, a dead pirate keeps everything |
| `settings_sort_pockets_off.json` | Settings: with "empty own pockets" off, the ordered bot's pockets stay as they are |
| `settings_sort_held_weapon_off.json` | Settings: with "keep a carried weapon" off, the held rifle is put away; the job item still stays |
| `settings_sort_slung_weapon_off.json` | Settings: with "keep a carried weapon" off, a rifle slung on the back (where vanilla puts a weapon it isn't using) is put away too |
| `settings_mine_min_health.json` | Settings: with minimum health 50 %, a bot at about 70 % health goes mining |
| `idle_sort_off_on_off.json` | Idle modes: Sort Storage's idle mode is off by default, sorts silently when on, stops starting moves when off |
| `idle_deconstruct_off_on.json` | Idle modes: Deconstruct items' idle mode is off by default, deconstructs the marked items when on |
| `idle_deconstruct_order_off.json` | Idle modes: with Deconstruct items switched off, idle bots don't deconstruct; switched on again they do (the idle entry stays the mod's) |
| `idle_recycle_keeps_last.json` | Idle modes: Recycle's idle mode is off by default, refills when on, never uses the last ethanol aboard |
| `idle_mine_off_on.json` | Idle modes: Mine Nearby's idle mode is off by default; when on, the assistant collects plants outside and stores them |
| `idle_mine_turns_back_when_off.json` | Idle modes: an idle mining trip turns back when the idle mode is switched off, and the haul is stored |
| `idle_mine_no_fallback.json` | Idle modes: idle mining has no any-bot fallback by default; a mechanic only goes out once the fallback is on |
| `idle_mine_dismissed_outside_defaults.json` | Idle modes: a Mine Nearby order dismissed mid-trip at the defaults; the rebuilt idle entry stays inert and vanilla brings the bot in |
| `idle_mine_yields_to_order.json` | Idle modes: an order during an idle mining trip brings the bot in; dismissed, the idle entry stores the haul |
| `idle_sort_yields_to_order.json` | Idle modes: an order while idle sorting carries an item; the item isn't lost and the move is finished after dismissal |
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
| `restock_gear_locker_left_alone.json` | Gear restock: a suit in a diving suit locker that refills it is left alone, one in a cabinet isn't (reactor at full power, 95 % threshold) |
| `restock_setting_autonomous_toggle.json` | `AutonomousEnabled` off stops idle restocking within seconds; on restores it |
| `restock_setting_preferred_jobs.json` | `AutonomousJobs`: the assistant restocks; a mechanic only while the assistant is knocked out |
| `restock_setting_no_fallback.json` | `AutonomousFallback` off: a mechanic alone never restocks until `AutonomousJobs` names it |
| `restock_idle_skips_npc_team.json` | A bot on a non-player team never restocks on its own; one on the crew, spawned mid-round the same way, does |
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
| `recycle_toolfuel_refills_tank.json` | Recycle R1 (Tool fuel): an empty welding fuel tank and an ethanol are carried to the fabricator, the refill recipe is started through the private `StartFabricating` (reactor power), the full tank is stored |
| `recycle_low_skill_slower.json` | Recycle R1: a bot with mechanical 0 still refills the tank; the fabricator is still running 10 s after the start |
| `recycle_missing_ingredient_waits.json` | Recycle R1: without ethanol the bot says what's missing and leaves the tank; once ethanol appears it refills it |
| `recycle_waits_for_player.json` | Recycle R1, 4.3: a crew member with the fabricator's screen open (stand-in for a player) keeps the bot away until it closes it |
| `recycle_tank_back_into_tool.json` | Recycle R7: the empty tank of a welding tool in a cabinet is refilled and goes back into the same tool |
| `recycle_unsupported_says_so.json` | Recycle R1: with the private call switched off (simulated game change) the bot says so, touches nothing, no errors; switched on, it refills |
| `recycle_ammo_refills_boxes_only.json` | Recycle R2, R3 (Ammo): an empty coilgun box and an empty chaingun box come back as their own kinds; an empty oxygenite tank and fuel rod are left alone |
| `recycle_all_refills_tank_and_rod.json` | Recycle R2 (All): an oxygenite tank and a fuel rod are refilled too |
| `recycle_two_bots_two_fabricators.json` | Recycle R2: two bots, two tanks, two fabricators: each fabricator started once, no job fails on the other bot's items |
| `recycle_dismiss_mid_job.json` | Recycle 4.3: dismissed while carrying the tank or the ethanol, the bot stores what it holds; the fabricator isn't started |
| `recycle_interrupted_while_carrying.json` | Recycle 4.3: a Wait order pulls the bot away while it carries the ingredients; afterwards it puts them away and refills the tank |
| `recycle_interrupted_while_running.json` | Recycle 4.2 step 1: a Wait order pulls the bot away while the fabricator runs; afterwards it collects the refilled tank from the output |
| `recycle_ammo_flak_box_six_items.json` | Recycle R2: a flak cannon box (five requirements, six items) fits the five-slot input and is refilled |
| `recycle_waits_for_player_mid_job.json` | Recycle 4.3: someone opens the fabricator mid-job; the bot loads nothing until they close it, then refills the tank |
| `loot_vanilla_floor.json` | Loot Bodies L1: Cleanup Items, now our subclass, still puts loose floor items away |
| `loot_vanilla_crate.json` | Loot Bodies L1: Cleanup Items targeted at a loose crate still unloads it |
| `loot_pirate.json` | Loot Bodies L2: a dead hostile's gear goes to storage, the diving suit (with its tank) wear-carried to a suit locker; the ID card stays |
| `loot_crewmate.json` | Loot Bodies L2/L8: a dead crewmate and an unconscious hostile keep their items, a living husk of a crewmate is judged as crew (a dead one can't be kept headless); a dead hostile is looted |
| `loot_illegitimate.json` | Loot Bodies L5: an item marked as outpost property stays on the body; the rest is looted |
| `loot_docked_outpost.json` | Loot Bodies L5: no looting while docked at an outpost, even on order; the same bot still puts a floor item away |
| `loot_no_room.json` | Loot Bodies L2: with every suit locker full the suit stays on the body; it's looted once a locker has room |
| `loot_hostile_in_hull.json` | Loot Bodies L2: a living hostile in the body's room: nothing is taken until it's gone |
| `loot_floor_and_two_bots.json` | Loot Bodies L2: floor items and two bodies in one order, two bots: every item stored exactly once |
| `loot_idle.json` | Loot Bodies L3: an idle assistant loots on its own only while `lootautonomousenabled` is on |
| `loot_idle_prefers_job.json` | Loot Bodies L3: idle looting goes to the preferred job; the fallback lets another job loot, and stops it when off |
| `loot_idle_yields_to_order.json` | Loot Bodies L3: an order interrupts idle looting mid-carry, nothing is dropped; dismissed, the bot loots the rest |
| `loot_dismiss_mid_carry.json` | Loot Bodies L4: a bot dismissed while carrying loot puts it into storage |
| `loot_despawn_mid_loot.json` | Loot Bodies L4: the body despawns (`despawnnow`) mid-loot: the bot gives up cleanly |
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
