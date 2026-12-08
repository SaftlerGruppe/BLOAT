# CrewExpanded — Clean Stains Plan

Status: **C1–C4 implemented 2026-12-07 and verified with BaroRemote scenarios on a dedicated server (`tests/clean_*.json`). Still to check in game: the order icon and menu, stains after loading a save, the settings, flooded or burning rooms, and the spray seen by two clients (SQ3).** Third feature of CrewExpanded, after Restock Equipment
([PLAN.md](PLAN.md)) and Mine Nearby ([MINE_NEARBY.md](MINE_NEARBY.md)). Target game version **1.15.34.1**.

Bots take a sprayer, load it with ethanol and clean stains off the walls of the sub: blood, vomit and every other stain
(decal). On order, and on their own when idle, like restocking. Nothing in vanilla does this: no bot ever uses the
sprayer.

Sources: the game source (`FakeFishGames/Barotrauma`, `master` at d0f6921, matching 1.15.34.1) and the installed game's
`Content/` XML. Paths are relative to `Barotrauma/BarotraumaShared/SharedSource/` unless stated otherwise.

---

## 1. Decisions

| # | Decision | Choice |
|---|---|---|
| S1 | How bots find stains | **A Harmony postfix on the public `Hull.AddDecal`** (decided 2026-12-07) that records every new stain, through the official `IHarmonyProvider` like the FindSafety patch. Vanilla keeps a hull's stains in a private list (`Hull.decals`); reading that list by reflection was turned down (AGENTS.md, and it breaks silently on a rename) |
| S2 | What is cleaned | **Every stain** (decided 2026-12-07): blood, black blood, vomit, food splatters, explosion and burn marks, oil spatter, and stains other mods add. Spraying a spot also removes wall grime there, as it does for players |
| S3 | Order | **A new order** (decided 2026-12-07), `bloat_crewexpanded_cleanstains`, *Clean Stains*, category Maintenance, no options. Vanilla's *Cleanup Items* (loose items off the floor) stays untouched. **Since 1.9.0** the order is hidden from the menu and given as the *Stains* option of Cleanup Items (Maintenance), which builds the same objective; the hidden order stays for idle cleaning and saved campaigns |
| S4 | Idle cleaning | **On by default, with its own settings** (decided 2026-12-07): on/off and preferred jobs, default assistants, any idle bot when no assistant is free. Same rules as idle restocking (plan D4, D6) |
| S5 | Where | **The bot's own sub only** (and subs docked to it as part of it, e.g. a shuttle), never outposts, wrecks or beacons |
| S6 | Reused logic | Walking (`AIObjectiveGoTo`), fetching items (`AIObjectiveGetItem`, `AIController.TakeItem`), autonomous entries (`AutonomousObjectives`), reservations, and the put-away after dismissal built for Mine Nearby, generalised (section 4.4) |

---

## 2. Facts

### 2.1 The sprayer never cleans for a bot

- **The cleaning happens in client code only, and only for the controlled character.** `Sprayer.Use` on the client
  (`BarotraumaClient/ClientSource/Items/Components/Holdable/Sprayer.cs`) calls `Spray(applyColors: true)` only when
  `character == Character.Controlled`; any other character gets `applyColors: false`, particles only. The sections it
  sprays are worked out in `UpdateHUDComponentSpecific`, from the mouse. On the server `Sprayer.Use` does nothing
  (`Items/Components/Holdable/Sprayer.cs`, `#if SERVER`).
- So a bot holding Aim and Shoot with a sprayer shows the spray, plays the sound and uses up ethanol (the `OnUse` status
  effect runs in `Item.Use`), **but cleans nothing**, in singleplayer and multiplayer alike. The mod has to do the cleaning
  itself, with the same public call the sprayer uses: `Hull.CleanSection(BackgroundSection, float cleanVal, bool updateRequired)`.
- **That call syncs from the server.** `CleanSection` cleans every stain covering the section (`Decal.Clean`) and sets
  `decalUpdatePending` on the server, which sends a `DecalEventData` (`BarotraumaServer/ServerSource/Map/Hull.cs`, ~line 60).
  The grime part (`IncreaseSectionColorOrStrength`) adds the section's sector to `pendingSectorUpdates`, which the server
  sends as `BackgroundSectionsEventData`. Stains whose alpha drops below 0.001 are removed by `Hull.Update` on the server
  and in singleplayer. No custom networking.
- How vanilla sprays (the rules we copy): range 300 px (3 m) from the barrel; the line from the barrel to the spot must
  not cross a wall, a closed door or a blocking item; a 3×3 block of sections around the spot; strength `CleanStrength`
  (50 for the vanilla sprayer) per second, split over the sections sprayed. The hull is found with `Hull.GetCleanTarget`.

### 2.2 Stains (decals)

- A stain is a `Decal` in a hull: `Prefab` (identifier such as `blood`, `vomitsplatter`), `WorldPosition`,
  `CenterPosition`, `BaseAlpha`, `FadeTimer`, `LifeTime`, and `AffectsSection(section)` (`Decals/Decal.cs`). The sections it
  covers are fixed when it's created (`GetBackgroundSectionsViaContaining`); every hull has background sections
  (`Hull` constructor, `CreateBackgroundSections`).
- **The list is private** (`Hull.decals`); only `DecalCount` is public. Every stain goes through
  `Hull.AddDecal(Identifier, Vector2, float, bool, bool, int?)`: blood from wounds (`Limb.cs`, `Ragdoll.cs`), explosions
  (`Explosion.cs`, e.g. vomiting is an `Explosion` with `decal="vomitsplatter"` in `Afflictions.xml`), fires
  (`FireSource.cs`), and stains saved with the sub (`Hull.Load`). The `uint` overload forwards to it. It returns null at
  the cap of 10 stains per hull (`Hull.MaxDecalsPerHull`).
- On the server and in singleplayer a stain leaves the list only one way: `Hull.Update` removes it when
  `BaseAlpha <= 0.001` or `FadeTimer >= LifeTime`. So a recorded stain is still there while its hull isn't removed and
  neither is true. Clients rebuild their lists from server events (`ApplyRemoteState`, `decals.Clear()`), but clients run
  no bot AI, so the record is only kept where bots act (singleplayer, server).
- Lifetimes (`Content/Particles/DecalPrefabs.xml`): blood, black blood, vomit and food 6000 s (100 min); explosion, burn
  and oil marks 1 000 000 s (never fade in practice).

### 2.3 Sprayer and ethanol

- `sprayer` (`Items/Tools/tools.xml`): no unique tag (`smallitem,tool,mountableweapon`), so it's found by its `Sprayer`
  component. Holds one `ethanol` or `paint` item; both hands, aim required. Preferred container: engineering cabinet.
- `ethanol` drains 0.75 condition per second of spraying (paint 1.5). A stain takes about a second, so a full bottle
  cleans a great many. Bots take the emptiest bottle that still has some left.
- **Ethanol is wanted elsewhere too:** medicine recipes, welding fuel refills (Recycle), and vanilla's autonomous
  *Refuel items* (`refuelitems`, mechanics in 8 jobs), which loads it into ethanol generators (`refuelableitem`,
  `Content/Items/Electricity/poweritems.xml`). Idle cleaning must not use up what those need (rule 7).
- Paint in the sprayer would **paint** the wall instead of cleaning it. Bots take paint out and load ethanol, as they swap
  welding fuel out of a plasma cutter (Mine Nearby rule 5).

### 2.4 Plugin and AI

- `HumanAIController.GetHullSafety(hull, visibleHulls, character, …)` is public; bots skip unsafe hulls (fire, water,
  enemies) as vanilla's idle objectives do.
- **A Core bug to fix first:** `AutonomousObjectives.AddToAllJobs` skips every job it already added *any* entry to, so a
  second autonomous order (this one) would be added to no job. It must key on job and order.
- The Mine Nearby watcher and put-away (`MiningWatcher`, `AIObjectiveMinePutAway`) already solve "give the tool back
  after dismissal"; vanilla gives order objectives no dismissal callback.

---

## 3. What vanilla lacks, and what we build

| Gap | Ours |
|---|---|
| No list of stains | `StainRegistry`: postfix on `Hull.AddDecal` (S1) |
| A bot's sprayer cleans nothing | `AIObjectiveCleanStain` calls `Hull.CleanSection` while the bot sprays (2.1) |
| No bot uses a sprayer or loads ethanol | Fetch a sprayer and ethanol, swap out paint (2.3) |
| Two bots on one stain | Reservations per stain |
| Tool left in pockets after dismissal | The Mine Nearby watcher and put-away, moved to Core (4.4) |

---

## 4. Design

### 4.1 Code layout

```text
SharedSource/
├── Core/
│   ├── AutonomousObjectives.cs     # fixed: keyed on job and order
│   ├── OrderWatcher.cs             # from MiningWatcher: notices dismissed orders, keeps put-away lists
│   ├── AIObjectivePutAway.cs       # from AIObjectiveMinePutAway
│   └── TargetReservations.cs       # + claims on stains
└── Orders/Clean/
    ├── CleanOrder.cs               # identifiers
    ├── StainRegistry.cs            # AddDecal postfix, alive check, per-sub queries
    ├── Sprayer.cs                  # finding a sprayer and ethanol, loading it
    ├── AIObjectiveCleanStains.cs   # the order (and idle entry): get ready, clean stains one by one
    ├── AIObjectiveCleanStain.cs    # one stain: walk there, aim, spray
    ├── AutonomousCleaning.cs       # who may clean when idle (like AutonomousRestock)
    └── CleanDebugCommands.cs       # cheat-only test commands
```

### 4.2 Recording stains (S1)

- Postfix on `Hull.AddDecal(Identifier, Vector2, float, bool, bool, int?)`; a non-null result is added to a per-hull list.
  Skipped on multiplayer clients (no bot AI there).
- **Alive:** hull not removed, `BaseAlpha > 0.001`, `FadeTimer < LifeTime`. Dead entries are pruned when read and every
  few seconds; at most 10 per hull, so the lists stay small.
- **Cleanable:** in the bot's sub (S5), and covering at least one background section (a stain created half outside its
  hull may cover none).
- Cleared at round end and on unload; the game removes the patch on unload.

### 4.3 The order (and the idle entry)

`AIObjectiveCleanStains`, one class for both, as Restock does:

1. **Get ready:** if there's anything to clean, fetch a sprayer (any item with a `Sprayer` component) and an ethanol
   bottle; take out paint (to storage), load the ethanol. No sprayer or no ethanol: the order says so once a minute and
   retries after 60 s; the idle entry stays silent and backs off.
2. **Clean:** pick the nearest unclaimed stain in a safe hull (`GetHullSafety`), claim it, and run `AIObjectiveCleanStain`:
   - Walk (`AIObjectiveGoTo`) to a spot in the stain's hull within 2 m, with a clear line to the stain.
   - Equip the sprayer (`TakeItem`), cursor on the stain, hold Aim and Shoot: vanilla shows the spray, plays the sound and
     uses the ethanol.
   - While the sprayer points at the stain (as the cutter's 45° check), has ethanol and nothing blocks the line, call
     `Hull.CleanSection` on the stain's sections near the cursor, at the sprayer's `CleanStrength`, as vanilla would for a
     player. Done when the stain is gone; give up after a time limit, and skip that stain for a while.
3. **Nothing left:** the order waits and says "nothing to clean" (once a minute); the idle entry has priority 0. In both
   the sprayer goes back to storage once the bot is done with it.

Idle priority: modifier about 0.25 (just below idle restocking), above idling, far below orders, emergencies and repairs.
Not at outposts. Only player-team bots (as `AutonomousRestock.MayRestock`).

### 4.4 Put-away after dismissal (moved to Core)

`MiningWatcher` and `AIObjectiveMinePutAway` become Core's `OrderWatcher` and `AIObjectivePutAway`, used by both orders:
an order registers itself and what it should put away (haul, fetched tool); when the order is no longer among the bot's
orders, the list goes to the put-away objective. Mine Nearby's behaviour stays the same; its tests are rerun in C4.

---

## 5. Rules

1. **Never paint.** Only ethanol goes into the sprayer; paint is taken out first.
2. **One bot per stain**, and bots spread out (claims, as Mine Nearby).
3. **Own sub only**, never outposts; idle cleaning only for the player crew.
4. **Safe hulls only**: no fires, flooding or enemies (`GetHullSafety`).
5. **Tools go back**: the sprayer returns to storage when the work or the order ends.
6. **Silent when idle**: only the order speaks.
7. **Ethanol reserve when idle:** idle cleaning only takes ethanol while the sub holds more than a reserve (a setting,
   default 3 bottles, counting part-used ones as their condition), and only bottles that aren't claimed or in a machine.
   The order isn't limited: a player asked for it.

---

## 6. Lifecycle and unloading

- Round end and `Dispose`: the registry and the watcher are cleared before the objectives are removed (as for Mine
  Nearby); the order is removed on `Dispose`; the patch is removed by the game.
- Uninstalling: a campaign saved with a Clean Stains order logs one load error for it and skips it
  (`CharacterInfo.LoadOrders`), as Mine Nearby does.

---

## 7. Milestones and acceptance tests

Tested in singleplayer and on a dedicated server, like the other features. Version **1.2.0** at the end.

**C1 — Foundation**
- Order, texts, settings, factory, `AutonomousObjectives` fix, `StainRegistry` and its patch, debug commands.
- ☑ The order shows in the Maintenance menu; giving it causes no errors. *(giving it: scenario; the menu icon: in game)*
- ◐ `bloat_crewexpanded_stains` lists the stains in the sub with kind, hull and alpha; it matches what's on the walls,
  also after loading a save with stains. *(listing: scenario; after a save: in game)*
- ☑ `bloat_crewexpanded_spawnstains [kind] [count]` adds test stains in the room you're in.
- ☑ Restocking still gets its idle entry (the Core fix).

**C2 — Cleaning on order**
- ☑ An ordered bot fetches a sprayer and ethanol, walks to each stain and cleans it; the stain disappears.
- ☑ Paint in the sprayer is swapped for ethanol before any spraying.
- ☑ No sprayer or no ethanol aboard: the bot says so and waits.
- ☐ Stains in a flooded or burning room are left alone until it's safe. *(in game: BaroRemote can't flood a room or start a fire)*
- ☑ Dismissing the order: the sprayer goes back to storage.

**C3 — Idle cleaning and several bots**
- ☑ An idle assistant cleans on its own and puts the sprayer back afterwards; it says nothing.
- ☐ The settings turn it off and change the jobs. *(in game: BaroRemote can't change mod settings; the preferred job is tested)*
- ☑ Two bots never clean the same stain.
- ◐ Orders, emergencies and repairs always come first. *(orders: `clean_idle_yields_to_order.json`; the rest follows from the priority below every order)*
- ☑ With only the reserve of ethanol aboard, idle bots don't clean; the order still does.

**C4 — Hardening and release**
- ☐ Dedicated server with two clients: the spray shows, stains disappear for everyone, no errors.
- ☑ Mine Nearby's dismissal tests pass again (shared watcher).
- ◐ Unload mid-cleaning (`clean_round_end_mid_cleaning.json`: plugins unload only between rounds), performance with many stains (`clean_many_stains.json`: 20 stains, no slowdown) and docs are done; the version is set at merge.

**Test helpers (cheat-only):** `bloat_crewexpanded_stains`, `bloat_crewexpanded_spawnstains`, and
`bloat_crewexpanded_cleantrace [on|off]` (decisions to the console, like the mining trace; one "cleaned" line per
stain, including a neighbour that the same spray wiped out).

---

## 8. Open questions

| # | Question | How we find out |
|---|---|---|
| SQ1 | Does cleaning only the stain's own sections at `CleanStrength` match how fast a player cleans it? | C2 test with the trace (alpha over time) |
| SQ2 | Can a bot spray a stain high on the wall from the floor (3 m range), or does it need to stand elsewhere? | C2 test with stains near the ceiling |
| SQ3 | Does the remote-player spray effect show on clients for a bot (aim and shoot synced as for vanilla tool use)? | C4 test |
| SQ4 | Is a stain on a hull edge (partly outside its hull) cleanable through its remaining sections? | C1 helper: list sections per stain |
