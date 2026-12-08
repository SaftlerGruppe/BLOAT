# CrewExpanded — Sort Storage Plan

Status: **T0–T2 implemented and tested headless 2026-12-08** (planned 2026-12-07). Sixth feature of CrewExpanded, after Restock Equipment ([PLAN.md](PLAN.md)), Mine Nearby
([MINE_NEARBY.md](MINE_NEARBY.md)), Clean Stains ([CLEAN_STAINS.md](CLEAN_STAINS.md)), the Deconstruct overhaul
([DECONSTRUCT.md](DECONSTRUCT.md)) and Recycle ([RECYCLE.md](RECYCLE.md)). Target game version **1.15.34.1**.

A new order for inventory management: bots move stored items into the containers they belong in, unpack cargo
crates and empty their own pockets of things they don't need, until every item is in the best container that has room
for it. Items on the floor are left to vanilla's *Cleanup Items*. Nothing in vanilla moves items from one container to another.

Sources: the game source (`FakeFishGames/Barotrauma`, `master` at d0f6921, matching 1.15.34.1) and the installed game's
`Content/` XML. Paths are relative to `Barotrauma/BarotraumaShared/SharedSource/` unless stated otherwise.

---

## 1. Decisions

| # | Decision | Choice |
|---|---|---|
| T1 | What "belongs" means | **Strict upgrades** (decided 2026-12-07): an item moves only to a container that ranks strictly higher for it (4.2) and has room. Every move improves the ranking, so items never move back and forth and the order always finishes |
| T2 | Crates | **Included** (decided 2026-12-07): cargo crates are unpacked like any other container. **Only crates in a rack** (2026-12-07): loose crates on the floor are already unpacked by vanilla's *Cleanup Items* (2.2), whose bots don't respect our claims; leaving them to it avoids two bots reaching for the same item and keeps Cleanup Items' role |
| T3 | Who starts it | **Order only** (decided 2026-12-07). No idle entry. **Since 1.8.0** an optional idle mode, off by default, that leaves the bot's pockets alone (2026-12-08, [SETTINGS.md](SETTINGS.md#idle-modes)) |
| T4 | Personal lockers | **Skipped** (decided 2026-12-07): nothing is taken out of or put into a container tagged `crewcab`. **For every order** (decided 2026-12-08): `Destinations.FindStorage` never picks a `crewcab` container, so no order of the mod fills a personal locker that Sort Storage would then never touch |
| T5 | Floor items | **Left alone**: that's vanilla's *Cleanup Items* |
| T6 | Order | A **new order**, `bloat_crewexpanded_sortstorage`, *Sort Storage*, category Maintenance, no options. **Since 1.9.0** hidden from the menu and given as the *Storage* option of Cleanup Items (Maintenance), which builds the same objective; the hidden order stays for the idle mode and saved campaigns |
| T7 | Shared storage search | `Destinations.FindStorage`, which every order of the mod uses to put things away, ranks containers **the same way** (4.2), so the other orders store things where this one would put them, and this order never undoes their work |
| T8 | Bots' pockets | **Included** (decided 2026-12-07): the ordered bot first puts away what it carries but doesn't need (3.3). Only its **own** inventory: bots never take items out of another character's inventory, player or bot. Worn gear, the ID card, the headset, job items (TQ5) and items another objective is using stay. **Any weapon in its hands stays** (decided 2026-12-08), job item or not; weapons in its pockets that aren't job items are put away |

---

## 2. Facts

### 2.1 Where items belong (vanilla)

- Every item lists preferred containers by tag, `primary` and `secondary` (`<PreferredContainer primary="engcab" …>`);
  `Item.IsContainerPreferred(container, out preferencesDefined, out isSecondary)` (`Items/Item.cs` ~line 1676) answers
  for a given container. 476 items name a cargo crate (`cargocontaineridentifier`).
- Containers carry tags (`Content/ContainerTags.xml`): `armcab`, `crewcab`, `divingcab`, `divingsuitcontainer`, `engcab`,
  `medcab`, `reactorcab`, `secarmcab`, `storagecab`, `supplycab`, `toxcab`, `mineralcab`, `medfabcab` and more. Players can
  re-tag containers on their own sub in game (`SelectableInGameFor="Submarine"`), and restrict what a container accepts
  (`ItemContainer.ShouldBeContained`, which `Destinations.FindStorage` already respects).
- Crates (`Content/Items/Containers/containers.xml`): `metalcrate`, `explosivecrate`, `chemicalcrate`, `mediccrate` have
  tags `crate,allowcleanup`; `securemetalcrate` (`securecrate`), `sealedsupplycrate` and `magneticsuspensioncrate`
  (`donttakeitems`) don't. Crates stand in `crateshelf` racks (`cargocontainer`) or on the floor.

### 2.2 What vanilla's Cleanup Items already does (`Characters/AI/Objectives/AIObjectiveCleanupItems.cs`)

- Picks up loose items and puts them away (vanilla put-away: a preferred container if it finds one).
- **Also unloads loose crates:** containers tagged `allowcleanup` that stand on their own (`ParentInventory == null`) and
  hold something (`IsValidContainer`). Crates sitting in a crate rack are left alone.
- Skips items with `DontCleanUp`, illegitimate items, items with wires connected, items being eaten.

### 2.3 The mod

- `Destinations.FindStorage` today scores containers: restricted to the item 4, primary 3, secondary 2, no preferences 1;
  and among the best score it takes the **nearest**. That's the ranking this order needs (T1, T7); what it lacks is the
  comparison with the item's current container.
- `AIObjectiveDeliver` carries an item to a claimed slot and re-plans when the slot is gone; claims keep bots apart.

---

## 3. Design

### 3.1 Code layout

```text
SharedSource/
├── Core/
│   └── Destinations.cs              # + StorageRank(item, container), shared by FindStorage and this order
└── Orders/Sort/
    ├── SortOrder.cs                 # identifiers
    ├── MisplacedItems.cs            # finds items that have a strictly better container with room
    ├── AIObjectiveSortStorage.cs    # the order: move one item at a time
    └── SortDebugCommands.cs         # cheat-only test commands
```

### 3.2 The ranking (T1, T7)

`Destinations.StorageRank(item, container)`, highest first:

| Rank | Container |
|---|---|
| 4 | Restricted by a player to items like this one |
| 3 | Primary for the item |
| 2 | Secondary for the item |
| 1 | Plain storage, the item states no preference |
| 0 | Crates, the ordered bot's own pockets (T8), and storage the item has preferences against: anything here may move up |
| -1 | Restricted by a player to other items: never a destination |

A crate ranks 0 even if it's the item's cargo container, so unpacking always counts as an upgrade (T2). An item is
**misplaced** when some reachable container ranks strictly higher and has a free slot (or a stack to join) that no other
bot has claimed.

### 3.3 Which items and containers

- **Sources:** items directly inside plain storage or crates in the sub (`ItemQueries.IsPlainStorage`, `IsInUsableSub`),
  including crates standing in a crate rack (`cargocontainer`). Not loose crates on the floor (T2).
- **The ordered bot's own pockets (T8):** items in its free inventory slots (`InvSlotType.Any`) and in its hands. Kept:
  - worn gear (any item in a slot other than `Any`: clothes, suit, headgear, headset, ID card) and what is inside it;
  - job items, the items its job spawns it with (`JobPrefab` item sets; how to tell them apart is TQ5);
  - an item another of its objectives is using or has claimed (a weapon it is fighting with, a tool it is repairing with);
  - items inside items it carries (a tank in its welder, a cell in its tool): Restock's job, as in storage.
- **Never:** items on the floor (T5); items on another character, player or bot (T8); items inside other items (tanks
  in suits, ammo in guns, cells in devices: Restock's job); machines (loaders, chargers, refillers, fabricators, deconstructors) and their contents;
  `crewcab` containers, either way (T4); the respawn container; `donttakeitems` and secure/sealed crates; items vanilla's
  cleanup would also skip (`DontCleanUp`, illegitimate, wired); items marked for deconstruction.
- **Destinations:** `Destinations.FindStorage` with the ranking; never a crate, never `crewcab`.

### 3.4 The order

0. Empty its own pockets first (T8): each item it doesn't need goes to `Destinations.FindStorage` like any other source.
   An item with no container that has room stays in the pocket; the bot doesn't drop it on the floor.
1. Find the misplaced item with the biggest rank gain, nearest first (searched every few seconds, like Mine Nearby).
2. Claim it and its destination slot, carry it there (`AIObjectiveDeliver`).
3. Repeat until nothing is misplaced; then say "storage is sorted" once and wait, checking again every 30 s (new purchases,
   other orders' work).
4. Bring along: up to a few items from the same source to the same destination per trip, if they fit in the bot's
   hands and pockets (later; one at a time first).

Empty crates stay where they are (players sell them back or reuse them).

### 3.5 Dismissal and unloading

What the bot carries at dismissal goes to the shared put-away (Clean Stains 4.4). Claims cleared at round end and unload.

---

## 4. Rules

1. **Strict upgrades only**: never a move to an equal or lower rank.
2. **Never `crewcab`**, never machines, never items inside items, never the floor.
3. **Only the bot's own pockets**: never another character's inventory, never worn gear, job items or items in use (T8).
4. **Respect player restrictions** on containers.
5. **One bot per item and per slot** (claims). Vanilla objectives don't check our claims; the worst case is a bot
   finding the item gone, which `AIObjectiveDeliver` already recovers from.
6. **Loose crates are Cleanup Items' job** (T2).

---

## 5. Milestones and acceptance tests

Tested in singleplayer and on a dedicated server. Version: the next minor release after the features before it.

**T0 — Shared ranking first** (before any sorting code)
- ☑ `Destinations.StorageRank` and `FindStorage` ranking by it (T7), as a change of its own. Already on main with the
  shared core (a46cbdf); T0 adds the `crewcab` check for every order (T4) and `FindStorage(..., betterThanRank)` for
  Sort Storage's strict upgrades (never a crate).
- ☑ Restock's tests rerun: tanks and cells still go to refillers, chargers and storage as before, now preferring
  primary containers (2026-12-08, `loaditems_*`, `restock_*`: 14 of 14 pass at 16x).
- ☑ Mine Nearby's haul and the shared put-away store items in their primary containers (`core_mine_dismiss_puts_haul_away`,
  `mine_plants_full_trip`, `deconstruct_output_to_storage` pass; `core_storage_primary_no_crewcab` checks primary over
  secondary and the `crewcab` refusal).

**T1 — Sorting**
- ☑ A welding fuel tank in a medical cabinet moves to the engineering cabinet; a bandage (`antibleeding1`, the plan's
  "medkit") in the engineering cabinet moves to the medical cabinet (`sort_moves_to_primary`).
- ☑ A primary container full: the item stays (or moves to a secondary one if it was in plain storage)
  (`sort_primary_full`).
- ☑ Run twice: the second run moves nothing (`sort_second_run_moves_nothing`).
- ☑ Personal lockers untouched; floor items untouched (`sort_skips_lockers_and_floor`).
- ☑ Pockets (T8, `sort_pockets_first`, with a bandage and titanite; the no-room case in `sort_primary_full`): a bot
  carrying a spare medkit and a few minerals puts both away first; its suit, ID card, headset, job
  items and the weapon in its hand stay. A second bot's pockets and a player's inventory are untouched. A pocket item
  with no room anywhere stays in the pocket.
- ☑ A container a player restricted keeps what fits its restriction (`sort_respects_restrictions`).

**T2 — Crates and several bots**
- ☑ Bought items in racked crates end up in their cabinets; empty crates stay. Loose crates are left to Cleanup Items
  (`sort_racked_crates`).
- ◐ Restock, Mine Nearby, Deconstruct and Recycle store items where Sort Storage leaves them (no moves after them).
  They share `FindStorage`, so they pick the same top-ranked container; `sort_keeps_other_orders_work` checks that a
  running Deconstruct's output is not moved. Not tested as a sequence with Recycle.
- ☑ Two bots: no item or slot handled twice (`sort_two_bots`).
- ◐ Dismissal mid-carry (`sort_dismiss_mid_carry`). Still open: a dedicated server with two clients, and unloading
  the plugin mid-order (neither can be tested on a headless server).

**Test helpers (cheat-only):** `bloat_crewexpanded_misplaced` lists misplaced items with their current and best
container and rank, and a trace like the mining one (`bloat_crewexpanded_sorttrace`); `bloat_crewexpanded_hold` puts
an item into a bot's hands for the held-weapon scenario.

---

## 6. Open questions

| # | Question | How we find out |
|---|---|---|
| TQ1 | ~~Do Sort Storage and Cleanup Items clash over loose crates?~~ | **Answered (2026-12-07):** Sort Storage leaves loose crates to Cleanup Items (T2) |
| TQ2 | ~~Does T7 (ranking in `FindStorage`) change where Restock puts tanks and cells in a way players notice?~~ | **Answered (2026-12-08): no.** Restock sends tanks and cells to a refiller or charger first (`FindRefillerOrStorage`); the ranking only decides the storage fallback, where a tank now goes to an oxygen tank shelf (its primary container) before a cabinet. All Restock and Load Items scenarios pass unchanged |
| TQ3 | Should a stack-merge pass join partial stacks in the same container? | After T1 |
| TQ4 | Are there modded containers that look like plain storage but hold equipment on purpose (e.g. weapon racks)? | Playtesting with popular container mods |
| TQ5 | ~~How does a bot tell its job items from items it picked up later?~~ | **Answered (2026-12-08):** nothing marks them (`Job.GiveJobItems` spawns plain items; `JobPrefab.JobItem` is only the recipe). The bot keeps every item whose identifier is in its job variant's item set (`Job.HasJobItem`, with `JobItem.GetItemIdentifier` for team and game mode), so a mechanic keeps its spare welding fuel tank and an assistant its wrench |
