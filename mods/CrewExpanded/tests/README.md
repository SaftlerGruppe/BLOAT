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
| `loaditems_refills_oxygen_tank.json` | Load Items order: an empty tank goes from a cabinet into the refiller with room |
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
| `clean_idle_prefers_job.json` | Clean Stains C3: idle cleaning goes to the preferred job while one is aboard |
| `clean_two_bots_share_stains.json` | Clean Stains C3, rule 2: two bots split the stains, each cleaned exactly once |
| `clean_idle_yields_to_order.json` | Clean Stains C3: an order interrupts idle cleaning; afterwards the rebuilt idle entry takes over the sprayer (`OrderWatcher`, idle path) |
| `clean_idle_keeps_ethanol_reserve.json` | Clean Stains C3, rule 7: idle bots leave the ethanol reserve alone; the order doesn't |
| `clean_many_stains.json` | Clean Stains C4: twenty stains in two rooms, two bots clean each exactly once without errors |
| `clean_round_end_mid_cleaning.json` | Clean Stains C4: the round ends while a bot sprays, the plugin reloads, cleaning works in the next round |

## Things to know

- **Cheat commands with an item** (`bloat_crewexpanded_storage`) take an item identifier instead of an id: a scenario
  can't put a `$ref` into a command line (BaroRemote only replaces whole values). The newest item of that kind is used.
- **Mine Nearby needs a still sub.** A sandbox sub without a crew at the helm drifts, and the order waits for the sub
  to stop; the scenarios lock it in place with the vanilla `locky` and `lockx` cheats right after the round starts.
- **Test minerals didn't come loose on a server.** In one round, two minerals placed by
  `bloat_crewexpanded_spawnresources` on a dedicated server stayed attached through 45 s of cutting each (natural
  minerals are cut fine, see docs/MINE_NEARBY.md M9); not investigated further. The haul scenarios therefore use plants;
  the cutter scenario only needs the cutter fetched.
- **Restocking needs room and a stored spare.** The Dugong's oxygen tank shelves start full, and restocking only
  targets refillers with a free slot, so the restock scenarios take one full tank out first. The empty tank goes into a
  cabinet: a loose one may be stored by vanilla's Cleanup Items, and the scenario would pass without our code.
- **Objective names:** an objective made from an order, including an idle entry, is renamed by vanilla to the order's
  identifier (`AIObjectiveManager.CreateObjective`), and BaroRemote's `Objective` shows that name. So a bot restocking
  on its own shows `loaditems`, not `bloat_crewexpanded_restock`.
- **Errors at teardown aren't counted.** To check what happens at round end, end the round as a step (`round_end`).
- **Entity ids are reused.** A removed item's id can go to the next spawned one; always use the `ref` a step returns.
- **Stains aren't entities.** BaroRemote can't list or assert on them; the Clean Stains scenarios check the trace
  (`bloat_crewexpanded_cleantrace on`) and the count line of `bloat_crewexpanded_stains` (`count=N, cleanable=N.`, with
  the comma and full stop, so `count=0` doesn't also match `count=10`). Stains are placed with
  `bloat_crewexpanded_spawnstains KIND COUNT ITEM`, next to the newest item of that identifier (a marker spawned in the
  room), since a server console has no room of its own.
- **No sprayer or ethanol on the Dugong.** The Clean Stains scenarios spawn them into cabinets; idle cleaning needs more
  ethanol bottles than the reserve setting (default 3).
- **Never use the vanilla `cleanhulls` command** in a Clean Stains scenario: it cleans everything without our code.
