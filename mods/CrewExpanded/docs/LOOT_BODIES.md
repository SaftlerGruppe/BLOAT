# CrewExpanded — Loot Bodies Plan

Status: **Built 2026-12-08** (planned 2026-12-07). Feature of CrewExpanded after Restock Equipment ([PLAN.md](PLAN.md)), Mine Nearby
([MINE_NEARBY.md](MINE_NEARBY.md)), Clean Stains ([CLEAN_STAINS.md](CLEAN_STAINS.md)), the Deconstruct overhaul, Recycle
and Sort Storage (`docs/SORT_STORAGE.md` on branch `crewexpanded/sort-storage`). Target game version **1.15.34.1**.

The request: *"cleanup items also should loot any enemies laying inside the sub"*. Bots on vanilla's *Cleanup Items*
order also take the items off dead enemies lying in our sub and put them away. Idle bots do the same on their own, if a
setting allows it. This is the mod's first change to Cleanup Items itself: until now it was left to vanilla on purpose
(Clean Stains S3, Sort Storage T2 and T5).

Sources: the game source (`FakeFishGames/Barotrauma`, `master` at d0f6921, matching 1.15.34.1) and the installed game's
`Content/` XML. Paths are relative to `Barotrauma/BarotraumaShared/SharedSource/` unless stated otherwise.

---

## 1. Decisions

| # | Decision | Choice |
|---|---|---|
| L1 | How it hooks in | **Extend Cleanup Items** (decided 2026-12-07). The mod's objective factory answers vanilla's `cleanupitems` order, as Restock answers `loaditems`. Unlike Restock it doesn't replace vanilla's objective: it builds a **subclass** of `AIObjectiveCleanupItems` that runs vanilla's code unchanged for floor items and loose crates, and adds the items on enemy bodies as more targets (4.2). No new order in the menu. **Since 1.9.0** Cleanup Items has the options *Loose items* (this), *Stains* and *Storage* (Clean Stains and Sort Storage); an order without an option is *Loose items* |
| L2 | What counts as an enemy | **Hostile, not crew** (decided 2026-12-07): every dead character the looting bot isn't friendly with (`HumanAIController.IsFriendly(bot, body)` is false): pirates and bandits, outpost NPCs who turned hostile, husks (husked humans included), and monsters that carry items (alien blood, swim bladders and so on). Dead crewmates, friendly NPCs and pets are left alone |
| L3 | Which bodies | **Dead only** (decided 2026-12-07): `IsDead`. Unconscious, stunned or paralysed enemies keep their items: they may wake up, and disarming them belongs to combat and arrests |
| L4 | What is taken | **Everything, worn gear included** (decided 2026-12-07): hands, pockets, bag, clothes, suits, armour, helmets and headsets, each together with what it holds (a tank in a suit, a magazine in a gun). **Not taken:** the ID card (no use to us), the health-interface and prosthetic slots, and items vanilla's cleanup also skips (`DontCleanUp`). An item with no storage that has room stays on the body |
| L5 | Theft | **Illegitimate items are skipped, and no looting while docked at an outpost** (decided 2026-12-07), as vanilla's Cleanup Items skips them (`character.IsOnPlayerTeam && item.Illegitimate`). Outpost NPCs' gear is illegitimate unless that outpost allows stealing (2.4); pirates' gear isn't. So a dead outpost guard in our sub keeps their gear, a dead pirate doesn't |
| L6 | The bodies | **Left where they lie** (decided 2026-12-07). Nobody drags, ejects or deconstructs them; vanilla despawns corpses later (2.5) |
| L7 | Where items go | **`Destinations.FindStorage`**, as in every other order of the mod: the best-ranked container with room, claimed before the bot takes the item, so it's never dropped on the floor on purpose |
| L8 | Sort Storage's T8 | **A narrow exception** (decided 2026-12-07). T8 ("bots never take items out of another character's inventory") stays for every living character and for the crew, dead or alive. Looting is the only exception: dead enemy bodies (L2, L3), only through Cleanup Items or idle looting. Sort Storage keeps ignoring bodies. Looted items go through `FindStorage`, which ranks containers like Sort Storage (T7), so Sort Storage never has to move them again |
| L9 | Idle looting | **Yes, with an on/off setting** (decided 2026-12-07): idle bots loot enemy bodies on their own, through a **hidden** order `bloat_crewexpanded_lootbodies` used only as an autonomous entry (4.4), so vanilla's idle tidying is not widened. Defaults **confirmed 2026-12-08**: on, and the same extra settings as idle cleaning (Clean Stains S4): preferred jobs (default `assistant`) and any idle bot when none of those is free (default on). Only the player crew, never at outposts |

---

## 2. Facts

### 2.1 Vanilla's Cleanup Items (`Characters/AI/Objectives/AIObjectiveCleanupItems.cs`)

- Order `cleanupitems` (`Content/Orders.xml`): category maintenance, appropriate job assistant, `ignoreatoutpost="true"`,
  no options. Built in `AIObjectiveManager.CreateObjective` (`Characters/AI/Objectives/AIObjectiveManager.cs` ~line
  634) in **three ways**: targeted at a loose `allowcleanup` crate → the crate's contents are prioritised; targeted at
  any other item → that item is prioritised; no target → everything.
- `AIObjectiveCleanupItems : AIObjectiveLoop<Item>`, public and not sealed. `GetList()` is `Item.CleanableItems`;
  `IsValidTarget`, `GetList`, `ObjectiveConstructor`, `OnObjectiveCompleted` and `GetTargetPriority` are protected
  overrides; `MaxTargets` is 100. As an order it always finds targets (`RequireReports` false).
- `Item.CleanableItems` holds pickable, unattached items with preferred containers whose `Container` (parent item) is
  null or `allowcleanup` (`Item.CheckCleanable`, rerun when `Container` changes). An item in a character's inventory has
  no parent item, so **items on characters with preferred containers are already in the list**; what keeps vanilla away
  from them is the static `IsValidTarget` (`ParentInventory != null && Container == null` → "in a character inventory",
  refused). Items inside items on a body (a tank in a suit) are not in the list unless that item is `allowcleanup`.
- Static `IsValidTarget(item, character, …)` also refuses: `DontCleanUp`; `Illegitimate` items for player-team bots;
  for non-player NPCs in outposts, items that didn't spawn there; items marked for deconstruction; no access; outside a
  valid sub (`IsItemInsideValidSubmarine`: has a hull and a sub, `IsAllowedToInteractWithItemsOnSub`, sub connected to
  the bot's); ballast flora; items eaten within the last second; wired items; spears on an active rope.
- The instance `IsValidTarget` also skips hulls with fires and hulls holding an active (`HumanAIController.IsActive`)
  non-friendly character.
- Each target gets an `AIObjectiveCleanupItem`: vanilla's put-away (`HumanAIController.FindSuitableContainer`, no claims)
  through `AIObjectiveMoveItem` with `DropIfFails = true`. Its priority rises with devotion and nearness up to
  `AIObjectiveManager.LowestOrderPriority - 1..3`, halved until a container is found.
- **Vanilla checks the order by type with `is`:** `AIObjectiveCleanupItem.CheckObjectiveState` (`HasOrder<AIObjectiveCleanupItems>()`,
  to allow unloading crates under an order), `AIObjectiveContainItem` (`IsCurrentOrder<AIObjectiveCleanupItems>()`),
  `HumanAIController.RemoveTargets<AIObjectiveCleanupItems, Item>` (`GetObjective<T>`, `o is T`). `HasOrder<T>`,
  `IsCurrentOrder<T>` and `GetObjective<T>` all use `is T`, so **a subclass passes all of them**; a wrapper holding the
  vanilla objective as a sub-objective would not (crate unloading would stop under the order).
- **Idle tidying is separate:** `AIObjectiveIdle.CleanupItems` (`AIObjectiveIdle.cs` ~line 537) picks up loose items in
  the bot's **current hull** only (`allowUnloading: false`). No player job has `cleanupitems` as an autonomous objective
  (`Content/Jobs.xml`: only the hidden jobs `farmer`, 0.3, and `structuredefender`, 0.1). Adding a `cleanupitems` entry
  to all jobs would make every idle bot tidy the whole sub, which wasn't asked for.

### 2.2 How the mod takes over a vanilla order (`Core/OrderObjectiveFactory.cs`)

- `AIObjectiveManager.CreateObjective` asks every plugin's `IOrderObjectiveFactory` first and uses the first non-null
  objective; only if all return null does vanilla's switch run (`AIObjectiveManager.cs` ~line 489).
- The mod registers one `OrderObjectiveFactory` (a dictionary from order identifier to constructor) through
  `Services.AIObjectiveRegistrar`; the game removes it when the plugin unloads. Restock registers `loaditems`
  (`RestockOrder.Identifier`) and returns its own objective, never null, so vanilla's never runs.
- The factory runs on the server, in singleplayer **and on clients**, and for **every** character: outpost NPCs and the
  hidden jobs' autonomous `cleanupitems` entries come through it too.
- Autonomous entries are added from code by `Core/AutonomousObjectives.AddToAllJobs` (keyed on job and order), as
  Restock and Clean Stains do.

### 2.3 Items on characters, and whether vanilla bots loot

- `Character.Inventory` is a `CharacterInventory` with slots from the character XML. Humans (`Human.xml`, also
  `Humanhusk.xml`): `Card, Headset, Head, InnerClothes, OuterClothes, LeftHand, RightHand, Bag`, ten `Any`,
  `HealthInterface` and four prosthetic slots. Monsters have only `Any` slots, filled at random from weighted
  `<Inventory>` sets with `accessiblewhenalive="False"` (e.g. `Crawler.xml`: `alienblood`, sometimes `crawlermask`
  or `crawlertorso`; `Mantis.xml`: `swimbladder`, `paralyxis`, `mantisroe`; `Moloch.xml`: `molochbone`,
  `hydroxyapatite`, `brockite`, `shellshield`).
- Access (`Character.IsInventoryAccessibleTo`, `Character.cs` ~line 3021): an inventory not accessible when alive opens
  only when dead; a living character's opens to others only when knocked down, ragdolled or hands disabled, or to bots
  of the same team. **A dead body's inventory is open to anyone** who can interact with it: `CanAccessInventory` →
  `CanInteractWith(Character)` (`~line 3135`) needs the body enabled, selectable, `UseHealthWindow` **or** `IsDraggable`
  (true for any character not removed), within interaction distance and in sight.
- **Vanilla bots do take items from corpses, but only an item they are looking for.** `Character.FindItem` (used by
  `AIObjectiveGetItem`: diving gear, weapons, tanks) skips items "taken by someone else", and
  `IsItemTakenBySomeoneElse` only counts **living** owners (`!owner.IsDead`). So a bot that needs a diving suit may
  strip one off a body. **No vanilla objective empties bodies** or takes items it doesn't need, and Cleanup Items never
  touches character inventories (2.1).
- `Item.DontCleanUp`: set by status effects, keeps bots from cleaning an item up.

### 2.4 Theft (`Item.Illegitimate`)

- `Illegitimate => !AllowStealing && SpawnedInNonPlayerOutpostOrSubmarine && !Level.IsLoadedTeam1Outpost` (`Items/Item.cs`
  ~line 963): carrying it is theft if guards see it.
- Set for: **outpost NPCs' gear** (`OutpostGenerator.cs` ~line 3046: `AllowStealing = outpostGenerationParams.AllowStealing`,
  flag set, ID cards tagged); outpost items (`Submarine.cs` ~line 1944); event-spawned NPCs when the event says
  `LootingIsStealing` (`SpawnAction.cs` ~line 300); friendly-NPC encounter subs (`SubmarineEncounterMission.DisallowStealingIfNeeded`);
  cargo mission items (`CargoMission.cs`).
- **Not set for hostile pirate or bandit gear:** mission humans get their items in `Mission.cs` (~line 1350,
  `humanPrefab.GiveItems`) with no flag, and `SubmarineEncounterMission` sets it only when the encounter's team is
  `FriendlyNPC`. The `Submarine.cs` loop runs only for outposts (`info.IsOutpost`). Wreck corpses (`Level.cs` ~line
  5405) and monsters' loot aren't flagged either. That is every assignment in the source (the client only copies the
  server's values, the tutorial clears them). So L5 skips outpost and friendly-sub property and loots real enemies.
- `CampaignMode.End` (~line 1033): at an outpost level, `SpawnedInNonPlayerOutpostOrSubmarine` items that left the
  outpost are registered as taken; items still on a **living** outpost NPC are not (`!ownerCharacter.IsDead`).

### 2.5 Corpses

- `Character.UpdateDespawn` (`Character.cs` ~line 4220), server and singleplayer only: a corpse despawns after
  `CorpseDespawnDelay`, but in a sub **only while the sub holds at least `CorpsesPerSubDespawnThreshold` corpses**,
  faster with more corpses, twice as fast for monsters (`EnemyAIController`), and never while someone has it selected.
  Disconnected players' bodies in a campaign never despawn.
- `Despawn` moves the inventory into a container spawned at the body: humans get a `despawncontainer` (`duffelbag`,
  `Content/Items/Jobgear/misc.xml`, tags `mobilecontainer,despawncontainer`, **no `allowcleanup`**), monsters their
  `despawncontainer` param if any; items that don't fit are dropped. The bag is tagged `name:<name>` and `job:<job>`.
  Vanilla's Cleanup Items doesn't unload duffel bags (not `allowcleanup`), only picks up items that fell out.
- Outpost NPCs react when a player drags a corpse of their team that their team didn't kill
  (`HumanAIController.CheckForDraggedCorpses`); taking items isn't watched there, theft is through `Illegitimate`.

### 2.6 The mod's helpers

- `Destinations.FindStorage(item, character, exclude)`: the nearest best-ranked plain storage with a free slot no other
  bot has claimed (Sort Storage ranking, `StorageRank`); crates only as a last resort; never machines.
- `AIObjectiveDeliver`: carries one item to a claimed slot and re-plans if the slot is gone. **Its fetch step refuses any
  item whose root owner is a character** (`Fetch`: `item.GetRootInventoryOwner() is Character` → abandon), so it can't
  take from a body today (4.3).
- `TargetReservations` (claims on items and container space), `OrderWatcher` and `AIObjectivePutAway` (what a bot
  carries when its order is dismissed goes back to storage), `AutonomousObjectives`, `ItemQueries.IsInUsableSub`
  (vanilla's valid-sub check, not an outpost).

---

## 3. What vanilla lacks, and what we build

| Gap | Ours |
|---|---|
| Cleanup Items never looks inside a character's inventory | `AIObjectiveCleanupAndLoot`, a subclass of `AIObjectiveCleanupItems`, adds items on dead enemies as targets (4.2) |
| Nothing tells an enemy body from a crewmate's | `LootTargets.IsLootableBody` (L2, L3) |
| `AIObjectiveDeliver` can't take from a character | A "from a body" mode, allowed only for items `LootTargets` approves (4.3) |
| Vanilla's put-away has no claims and drops items it can't place | `Destinations.FindStorage`, destination claimed before the bot takes anything (L7) |
| No idle looting, and a `cleanupitems` entry would widen idle tidying | Hidden order `bloat_crewexpanded_lootbodies` as the idle entry, loot only (4.4) |

---

## 4. Design

### 4.1 Code layout

```text
SharedSource/
├── Core/
│   └── AIObjectiveDeliver.cs          # + FromBody mode: may fetch from a dead body's inventory (4.3)
└── Orders/Loot/
    ├── LootOrder.cs                   # identifiers: vanilla's cleanupitems, the hidden bloat_crewexpanded_lootbodies
    ├── LootTargets.cs                 # which bodies and which items on them (L2–L5)
    ├── AIObjectiveCleanupAndLoot.cs   # subclass of vanilla's AIObjectiveCleanupItems: the order
    ├── AIObjectiveStoreLooseItem.cs   # one loose item: vanilla's way, then any storage with room (4.6)
    ├── LooseItems.cs                  # loose items without a preferred container (4.6)
    ├── AIObjectiveCleanupAll.cs       # the option All: loose items, storage, stains (4.6)
    ├── StuckWalk.cs                  # frees a bot that walks on the spot (4.6)
    ├── HostedWork.cs                  # priorities of the parts of All (4.6)
    ├── AIObjectiveLootItem.cs         # one item: claim storage, walk to the body, take, deliver
    ├── AIObjectiveLootBodies.cs       # the idle entry: loot only (4.4)
    ├── AutonomousLooting.cs           # who may loot when idle (like AutonomousCleaning)
    ├── LootSettings.cs                # idle settings (L9)
    └── LootDebugCommands.cs           # cheat-only test commands
Content/
    Orders.xml                         # + the hidden order bloat_crewexpanded_lootbodies
    Texts/English.xml                  # settings labels and tooltips, the hidden order's name
```

### 4.2 The order: a subclass of vanilla's (L1)

The factory registers `cleanupitems` and builds `AIObjectiveCleanupAndLoot` with **the same three constructor paths as
vanilla** (2.1): crate target → its contents prioritised, item target → that item, no target → everything. The
subclass:

- `GetList()`: the top-level items of lootable bodies (`LootTargets`, only when the bot may loot, below), then vanilla's
  `Item.CleanableItems`. The list from bodies is built from the bodies' inventories, not filtered out of
  `CleanableItems`, because items without preferred containers (much monster loot) aren't in it (2.1). Loot items come
  first so a body's few items aren't cut off by `MaxTargets` (100) in a messy sub; duplicates are skipped.
- `IsValidTarget(item)`: a loot item → `LootTargets.IsLootableItem(item, character)` plus vanilla's hull rules (no fire,
  no active hostile in the hull); every other item → `base.IsValidTarget`, unchanged.
- **A loot target stays valid while it has an objective.** Once the bot has taken the item it's no longer on a body, so
  `IsLootableItem` fails; like vanilla (which keeps a picked-up target if `Objectives.ContainsKey(target)`), the
  subclass keeps any target it remembers as loot while its `AIObjectiveLootItem` runs, so the loop doesn't drop it
  mid-carry or hand it to vanilla's put-away (which has `DropIfFails`).
- `ObjectiveConstructor(item)`: a loot item → `AIObjectiveLootItem`; every other item → `base.ObjectiveConstructor`,
  vanilla's `AIObjectiveCleanupItem`.
- Everything else is vanilla's: priority, `OnDeselected` (vanilla's drop-on-deselect only affects its own sub-objectives),
  `RemoveTargets` reporting, and the type checks in 2.1.

**Who may loot:** only player-team bots (`IsOnPlayerTeam`), and **never while the bot's sub is docked to an outpost or
the body lies in one** (part of the user's L5 choice). Vanilla's order is already ignored at outposts
(`ignoreatoutpost`), but a player can still give it there; this rule holds anyway. For any other character
(outpost NPCs, the hidden jobs `farmer` and `structuredefender`) the subclass adds nothing and behaves exactly like
vanilla's objective. That is what makes the takeover safe for characters this feature isn't about.

### 4.3 Looting one item (`LootTargets`, `AIObjectiveLootItem`)

**Lootable body** (L2, L3, L6): `IsDead`, not removed; `!HumanAIController.IsFriendly(bot, body)`; in our sub
(`CurrentHull != null`, same rules as `IsItemInsideValidSubmarine` and not an outpost); not a crewmate (same team as the
bot is always friendly, so never); not a husked crewmate (LQ3, recognised by name and job among the crew's infos).

**Lootable item** on such a body (L4, L5): every item directly in an inventory slot except `Card`, `HealthInterface` and
the prosthetic slots; not `DontCleanUp`; not `Illegitimate` (player-team bot); `item.IsInteractable(bot)`; not claimed by
another bot. Items inside a looted item go with it. Only **top-level** items are targets, so a suit and its tank are one
trip.

`AIObjectiveLootItem`:

1. **Destination first:** `Destinations.FindStorage(item, bot)`, claimed. None: the item stays on the body, skipped for
   60 s (the order says nothing: Cleanup Items doesn't speak about single items either).
2. **Fetch from the body:** `AIObjectiveDeliver` with `MayTakeFromBody`: walk to the body's spot, then
   `HumanAIController.TakeItem` (hands, else any free slot; suits and bags, which fit neither, are worn to carry them if
   the bot's slot is free: `MayWearToCarry`, LQ4). The walk goes to an `OrderTarget` at the body's position, not to the
   character, and "in reach" is the bot's own check (200 units from the body or its main limb, same room or in sight):
   vanilla's `CanInteractWith(Character)` refuses disabled characters, and a server disables every body no player is
   near (`Character.UpdateAll`), so a walk "to the character" never ends. `MayTakeFromBody` accepts a root owner that
   is a character only if `LootTargets.IsLootableItem` still holds; without it Deliver still refuses characters, so no
   other order can take from anyone (T8).
3. **Deliver:** as for every other order; a lost destination is re-planned (`FindNewDestination` → `FindStorage`).
4. Two bots never take the same item (claims), but may work on the same body.

### 4.4 Idle looting (L9)

- A **hidden order** `bloat_crewexpanded_lootbodies` in `Content/Orders.xml` (`hidden="true"`, `OrderPrefab.Hidden`; the
  command UI leaves hidden orders out, `CrewManager.IsOrderAvailable` in `BarotraumaClient`), `ignoreatoutpost="true"`.
  An order prefab is needed: `AIObjectiveManager.CreateAutonomousObjectives` looks every autonomous entry up in
  `OrderPrefab.Prefabs` and throws if it's missing. `AutonomousObjectives.AddToAllJobs` adds it to every job; the
  factory builds `AIObjectiveLootBodies`, an `AIObjectiveLoop<Item>` over loot items only (same `LootTargets` and
  `AIObjectiveLootItem`). Vanilla's idle tidying and Cleanup Items stay as they are.
- `AutonomousLooting.MayLoot` (like `AutonomousCleaning`): setting on, player team, preferred job or no preferred-job bot
  free, not at an outpost. Checked at runtime, so changing a setting needs no rebuild of the entries.
- Priority modifier about 0.2 (below idle cleaning 0.25 and idle restocking), above idling, below every order and
  emergency. Silent.
- **Order and idle don't double up:** a bot with the Cleanup Items order loots through the order; its idle entry yields
  (priority 0 while it has that order). Both use the same claims.

### 4.5 Dismissal and unloading

- What the bot carries when the order is dismissed goes to the shared put-away (`OrderWatcher`, Clean Stains 4.4).
- Plugin unload: the factory and the hidden order go with the plugin; vanilla builds its own `AIObjectiveCleanupItems`
  for the next order. Autonomous entries aren't saved with a
  campaign (only given orders are), so the hidden order leaves nothing behind; saved `cleanupitems` orders keep working
  with vanilla.

### 4.6 Loose items and the option *All* (1.12.0)

Vanilla's cleanup leaves loose items on the floor in three cases, all handled for the players' crew while *Store loose
items anywhere* is on:

- **No room.** `HumanAIController.FindSuitableContainer` takes the item's preferred containers, else a container tagged
  `locker` (`Tags.FallbackLocker`: the steel cabinets), else nothing. `AIObjectiveStoreLooseItem` runs vanilla's search
  first and only then picks from `Destinations.FindStorageAnywhere`: best rank, then nearest, crates in racks last.
  Containers lying around are left out, because bots unload those again. If the container can't take the item on arrival
  (filled up, gone), the next one is tried.
- **No preferred container.** `Item.CheckCleanable` leaves such items out of `Item.CleanableItems`. `LooseItems` adds
  them; crates and bags, shots, creature eggs, pet food and traitor or cargo mission items are left alone.
- **Given up once.** `AIObjectiveLoop` never clears its ignore list on its own. Loose items are taken off it after the
  retry delay, doubled with each failure up to eight times.

**All.** Vanilla's `Character.SetOrder` removes any current order with the same identifier, whatever its option
(`RemoveDuplicateOrders`), so *Loose items*, *Stains* and *Storage* replace each other. `AIObjectiveCleanupAll` is the
loose-items loop with Sort Storage and Clean Stains as two more sub-objectives (priorities: `HostedWork`). It has to be
an `AIObjectiveCleanupItems` itself, because vanilla only unloads loose crates under an order of that type.

**Walking on the spot.** A vanilla bug: a bot that falls through a platform while it plans its route keeps a route that
starts on the deck above, and pushes upwards forever (seen in the Humpback's bilge, also without the mod). `StuckWalk`
makes a bot on this order plan a new route when it wants to walk but hasn't moved for 3 s.

Tests: `cleanup_fall_below_route`, `cleanup_store_anywhere`, `cleanup_store_anywhere_off`, `cleanup_retry`, `cleanup_option_all`,
`cleanup_option_all_two_bots`.

---

## 5. Rules

1. **Dead enemies only.** Never a living or unconscious character, never a crewmate or friendly NPC (T8 holds for them).
2. **Never theft:** illegitimate items stay on the body.
3. **Never the floor:** an item is taken only with a claimed destination; no room means it stays on the body.
4. **Vanilla unchanged** for floor items, crates, NPCs and the hidden jobs: the subclass only adds targets for
   player-team bots.
5. **Our sub only**, safe hulls only (no fire, no active hostiles: vanilla's rule).
6. **Bodies stay** where they are.
7. **Silent when idle.**

---

## 6. Milestones and acceptance tests

Tested with BaroRemote scenarios on a dedicated server (`tests/loot_*.json`) and in singleplayer. A hostile body is a
human spawned with `world_spawn` and `"team": "None"` or `"Team2"` (or a crawler), items spawned into its inventory
(`"inventory": "$enemy"`), then killed with vanilla's `kill [character]` (`console_exec`). BaroRemote's `world_set`
only sets serializable properties: `AllowStealing` is one, `SpawnedInNonPlayerOutpostOrSubmarine` isn't, so the theft
test marks an item with a cheat-only mod command instead. Version: the next minor release after the features before it.

**Time scale:** scenarios run at the maximum, `tools/barotest.sh --time-scale 16` (AGENTS.md §6), with a lower scale
only to diagnose a failure. Every timer in this feature counts simulated time (the 60 s skip of an item with
no storage, AI search intervals, vanilla's corpse despawn timer, which adds `deltaTime`), so no scenario below needs 1x.
Timeouts are written in simulated seconds with room to spare. The only step that is wall-clock bound is the two-client
test in L4, which is done by hand in game, not as a scenario.

**Results (2026-12-08):** all `tests/loot_*.json` pass at `--time-scale 16` on a headless dedicated server (several
runs; see the PR for the full-suite result). ☑ = covered by a passing scenario; ☐ = not covered, with the reason.

**Headless limits found while building:** a dedicated server with no players disables every character far from a
player and *removes* dead characters on monster AI at once (`Character.UpdateAll`). So a dead crawler, or the dead
husk of a crewmate, is gone before anyone could loot it, and there's no headless test for monster bodies or dead husks.
Bodies being disabled is also why the bot walks to the body's spot and checks reach itself (4.3). Team2 counts as a
player team in vanilla (`IsOnPlayerTeam`), but it isn't friendly to Team1, so the scenarios use Team2 humans as the
hostile bodies.

**L0 — Probes** (no feature code; answers LQ2 and LQ4)
- ☑ A bot takes items off a dead hostile human through the body's inventory, on the server (every L2 scenario).
  ☐ Off a dead crawler: not testable headless (see above); needs an in-game check.
- ☑ The hidden order is accepted as an autonomous entry (`loot_idle*.json`). ☐ That it doesn't show in the command menu:
  in game (LQ1).
- ☑ `markstolen` makes `Illegitimate` true for a player-team bot's check (`loot_order.json`).

**L1 — Takeover with no change** (factory, subclass that only calls vanilla)
- ☑ `loot_vanilla.json`: an ordered assistant puts loose floor items away, as with vanilla.
- ☑ `loot_vanilla.json`: Cleanup Items targeted at a loose metal crate unloads it (proves the subclass passes
  `HasOrder<AIObjectiveCleanupItems>`).
- ☑ Both wait for the bot's objective to be `AIObjectiveCleanupAndLoot`; Restock's and Clean Stains' tests pass in the
  same suite run.

**L2 — Looting on order**
- ☑ `loot_order.json`: a dead hostile human with a revolver, a bandage in a pocket, a diving suit with a tank and a
  diving mask: everything except the ID card ends up in storage, the suit (worn to carry it) with its tank in a suit
  locker. The headset stays if no storage takes it.
- ☐ `loot_crawler.json`: dropped, not testable headless; a dead crawler's items need an in-game check.
- ☑ `loot_order.json`: a dead crewmate's items stay on the body; an unconscious hostile (`IsUnconscious`) keeps its
  items; a living husk of a crewmate is judged "husked crewmate" (LQ3). ☐ A *dead* husk keeping its items: in game.
- ☑ `loot_order.json`: an item marked illegitimate (`bloat_crewexpanded_markstolen <id>`: sets
  `SpawnedInNonPlayerOutpostOrSubmarine`, `AllowStealing` false) stays on the dead enemy; its other items are taken.
- ☑ `loot_docked_outpost.json` (L5): docked at an outpost, nothing is looted, even on order; the bot still puts a floor
  item away.
- ☑ `loot_order.json`: no storage for the item: it stays on the body, nothing is dropped; once there's room it's
  looted.
- ☑ `loot_order.json`: a living hostile in the body's room: the bot waits until it's gone.
- ☑ `loot_floor_and_two_bots.json`: floor items and bodies in one order both get cleaned up; two ordered bots never
  take the same item (each "looting" line once).

**L3 — Idle looting**
- ☑ `loot_idle.json`: an idle assistant loots a dead enemy and says nothing; with `lootautonomousenabled` off, nothing
  is taken.
- ☑ `loot_idle_prefers_job.json`: only the preferred job loots while one is free; the fallback lets another job loot,
  and with the fallback off nobody does.
- ☐ An outpost NPC never loots: BaroRemote can't start a round with outpost NPCs. Covered by code only: the factory
  builds the idle entry already abandoned for non-player teams, and `LootTargets.MayLoot` requires a player-team bot.
- ☑ `loot_idle.json`: an order interrupts idle looting mid-carry, nothing is dropped; dismissed, the
  rebuilt idle entry takes the carried item over and loots the rest.

**L4 — Hardening and release**
- ☐ Dedicated server with two clients: the items leave the body for everyone, no errors. In game.
- ☑ `loot_interrupted.json`: dismissed mid-carry, the item goes to storage (shared put-away).
- ☑ `loot_round_end_reload.json`: round end mid-loot and plugin unload; then Cleanup Items and looting work again.
- ☑ `loot_interrupted.json`: a corpse that despawns mid-loot (`despawnnow`): the bot stores what it carries and
  leaves the duffel bag alone (LQ5).

**Found while testing (fixed):** vanilla resets a loop objective each time it's selected (`AIObjective.OnSelected`), and
`AIObjectiveLoop.Reset` leaves the old sub-objectives in its target map, where the next sync drops them without any
event. An item a bot already holds is on no body, so `LootWork` keeps loot the bot holds listed until it's stored, and
logs "looting" once per item. Two bots picking the same item at once: the item is reserved before a loot objective
starts, so the second leaves it quietly.

**Test helpers (cheat-only):** `bloat_crewexpanded_markstolen <id>` (marks an item as outpost property, for the theft
test), `bloat_crewexpanded_lootables [bot name]` lists every other character (the living too) and the items of dead
ones, each with the reason it's skipped (crew, alive, husked crewmate, illegitimate, ...), and
`bloat_crewexpanded_loottrace [on|off]` (looting, stored, gave up with the reason, no room, dismissed, took over).

---

## 7. Open questions

| # | Question | How we find out |
|---|---|---|
| LQ1 | `hidden="true"` keeps the order out of the command UI (`IsOrderAvailable`); does it also stay out of the context menu and the order report list, and does it show in a bot's order icon while it loots idly? | L0 probe, in game |
| LQ2 | Can a bot reach every body: monsters whose collider is large or whose body is half in a wall, bodies in water? | Open: monster bodies can't be kept on a headless server (section 6), so this needs an in-game check |
| LQ3 | A husked crewmate (now a `Humanhusk`, hostile to us): loot it as an enemy (its gear is ours), or treat it as crew? | **Answered 2026-12-08: treat as crew.** The husk is a new character with team None and a copy of the crewmate's info (`AfflictionHusk.CreateAIHusk`), so `LootTargets.IsHuskedCrewmate` recognises it by name and job among the crew manager's infos. `loot_order.json` |
| LQ4 | Do some worn items refuse to come off a corpse (e.g. items with no `Any` slot whose take fails), and does `TakeItem` with `wear: false` move suits into pockets or hands? | **Answered 2026-12-08.** `TakeItem(wear: false)` only uses `Holdable`, so items with no `Any` slot and no hand slot (diving suits: `OuterClothes` only; bags: `Bag` only) can't be carried in pockets. User's choice: **wear-carry** them when the bot's slot is free (`AIObjectiveDeliver.MayWearToCarry`; nothing the bot wears is swapped out), and since suits fit only diving suit lockers, which `FindStorage` never picks, looted items go to `FindStorage` first, else the nearest container the item names as preferred (`LootTargets.FindDestination`). `loot_order.json` |
| LQ5 | Corpses despawn into a duffel bag (2.5), which neither vanilla nor this feature empties. Should idle looting also unload duffel bags of enemies? The bag only knows the name and job | After L2, if players report full bags |
| LQ6 | Should looting skip items the crew can't use or sell (e.g. a husk's items, monster loot nobody wants) to save trips? | Playtesting |
| LQ7 | Sort Storage's plan (T8, rule 3) should cross-reference L8 so the exception is written in both places | Follow-up on branch `crewexpanded/sort-storage` |
