# CrewExpanded — Sort Storage Plan

Status: **Planned 2026-12-07.** Sixth feature of CrewExpanded, after Restock Equipment ([PLAN.md](PLAN.md)), Mine Nearby
([MINE_NEARBY.md](MINE_NEARBY.md)), Clean Stains ([CLEAN_STAINS.md](CLEAN_STAINS.md)), the Deconstruct overhaul
([DECONSTRUCT.md](DECONSTRUCT.md)) and Recycle ([RECYCLE.md](RECYCLE.md)). Target game version **1.15.34.1**.

A new order for inventory management: bots move stored items into the containers they belong in, and unpack cargo
crates, until every item is in the best container that has room for it. Items on the floor are left to vanilla's
*Cleanup Items*. Nothing in vanilla moves items from one container to another.

Sources: the game source (`FakeFishGames/Barotrauma`, `master` at d0f6921, matching 1.15.34.1) and the installed game's
`Content/` XML. Paths are relative to `Barotrauma/BarotraumaShared/SharedSource/` unless stated otherwise.

---

## 1. Decisions

| # | Decision | Choice |
|---|---|---|
| T1 | What "belongs" means | **Strict upgrades** (decided 2026-12-07): an item moves only to a container that ranks strictly higher for it (4.2) and has room. Every move improves the ranking, so items never move back and forth and the order always finishes |
| T2 | Crates | **Included** (decided 2026-12-07): cargo crates are unpacked like any other container. **Only crates in a rack** (2026-12-07): loose crates on the floor are already unpacked by vanilla's *Cleanup Items* (2.2), whose bots don't respect our claims; leaving them to it avoids two bots reaching for the same item and keeps Cleanup Items' role |
| T3 | Who starts it | **Order only** (decided 2026-12-07). No idle entry |
| T4 | Personal lockers | **Skipped** (decided 2026-12-07): nothing is taken out of or put into a container tagged `crewcab` |
| T5 | Floor items | **Left alone**: that's vanilla's *Cleanup Items* |
| T6 | Order | A **new order**, `bloat_crewexpanded_sortstorage`, *Sort Storage*, category Maintenance, no options |
| T7 | Shared storage search | `Destinations.FindStorage`, which every order of the mod uses to put things away, ranks containers **the same way** (4.2), so the other orders store things where this one would put them, and this order never undoes their work |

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
| 0 | Crates, and storage the item has preferences against: anything here may move up |

A crate ranks 0 even if it's the item's cargo container, so unpacking always counts as an upgrade (T2). An item is
**misplaced** when some reachable container ranks strictly higher and has a free slot (or a stack to join) that no other
bot has claimed.

### 3.3 Which items and containers

- **Sources:** items directly inside plain storage or crates in the sub (`ItemQueries.IsPlainStorage`, `IsInUsableSub`),
  including crates standing in a crate rack (`cargocontainer`). Not loose crates on the floor (T2).
- **Never:** items on the floor (T5); items on a character; items inside other items (tanks in suits, ammo in guns, cells
  in devices: Restock's job); machines (loaders, chargers, refillers, fabricators, deconstructors) and their contents;
  `crewcab` containers, either way (T4); the respawn container; `donttakeitems` and secure/sealed crates; items vanilla's
  cleanup would also skip (`DontCleanUp`, illegitimate, wired); items marked for deconstruction.
- **Destinations:** `Destinations.FindStorage` with the ranking; never a crate, never `crewcab`.

### 3.4 The order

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
3. **Respect player restrictions** on containers.
4. **One bot per item and per slot** (claims). Vanilla objectives don't check our claims; the worst case is a bot
   finding the item gone, which `AIObjectiveDeliver` already recovers from.
5. **Loose crates are Cleanup Items' job** (T2).

---

## 5. Milestones and acceptance tests

Tested in singleplayer and on a dedicated server. Version: the next minor release after the features before it.

**T0 — Shared ranking first** (before any sorting code)
- `Destinations.StorageRank` and `FindStorage` ranking by it (T7), as a change of its own.
- ☐ Restock's tests rerun: tanks and cells still go to refillers, chargers and storage as before, now preferring
  primary containers.
- ☐ Mine Nearby's haul and the shared put-away store items in their primary containers.

**T1 — Sorting**
- ☐ A welding fuel tank in a medical cabinet moves to the engineering cabinet; a medkit in the engineering cabinet moves
  to the medical cabinet.
- ☐ A primary container full: the item stays (or moves to a secondary one if it was in plain storage).
- ☐ Run twice: the second run moves nothing.
- ☐ Personal lockers untouched; floor items untouched.
- ☐ A container a player restricted keeps what fits its restriction.

**T2 — Crates and several bots**
- ☐ Bought items in racked crates end up in their cabinets; empty crates stay. Loose crates are left to Cleanup Items.
- ☐ Restock, Mine Nearby, Deconstruct and Recycle store items where Sort Storage leaves them (no moves after them).
- ☐ Two bots: no item or slot handled twice.
- ☐ Dismissal mid-carry, dedicated server with two clients, unload.

**Test helpers (cheat-only):** `bloat_crewexpanded_misplaced` lists misplaced items with their current and best
container and rank, and a trace like the mining one.

---

## 6. Open questions

| # | Question | How we find out |
|---|---|---|
| TQ1 | ~~Do Sort Storage and Cleanup Items clash over loose crates?~~ | **Answered (2026-12-07):** Sort Storage leaves loose crates to Cleanup Items (T2) |
| TQ2 | Does T7 (ranking in `FindStorage`) change where Restock puts tanks and cells in a way players notice? | Rerun the Restock tests after T1 |
| TQ3 | Should a stack-merge pass join partial stacks in the same container? | After T1 |
| TQ4 | Are there modded containers that look like plain storage but hold equipment on purpose (e.g. weapon racks)? | Playtesting with popular container mods |
