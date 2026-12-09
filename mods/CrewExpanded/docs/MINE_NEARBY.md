# CrewExpanded — Mine Nearby Plan

Status: **M6 (plants) tested 2026-12-06 in singleplayer. M7 (minerals) tested 2026-12-06 in singleplayer. M8 (safety and several bots) tested 2026-12-07 in singleplayer. M9 (hardening, release 1.1.0) tested 2026-12-07 on a dedicated server. Mine Nearby is done.** Second feature of CrewExpanded, after Restock Equipment ([PLAN.md](PLAN.md)).
Target game version **1.15.34.1**.

Bots put on diving suits, leave the submarine through an airlock, collect minerals and harvestable plants near the sub,
and bring them back to storage. Nothing in vanilla does this: no bot mines, and no bot works outside the sub except when
exploring.

Sources: the game source (`FakeFishGames/Barotrauma`, `master` at d0f6921, matching 1.15.34.1) and the installed game's
`Content/` XML. Paths are relative to `Barotrauma/BarotraumaShared/SharedSource/` unless stated otherwise.

---

## 1. Decisions

| # | Decision | Choice |
|---|---|---|
| E1 | Who starts it | **Order only** (decided 2026-12-06). Leaving the sub is risky, so the player stays in control. No autonomous mining in this version. **Since 1.8.0** an optional idle mode, off by default and without the any-bot fallback (2026-12-08, [SETTINGS.md](SETTINGS.md#idle-modes)) |
| E2 | What is collected | **Minerals and harvestable plants** (decided 2026-12-06). Plants need no tool, so bots without a plasma cutter can still help |
| E3 | When bots may go outside | **Only while the sub is stopped** (decided 2026-12-06). Bots are called back as soon as it moves |
| E4 | Where the haul goes | **Nearest storage with room** (decided 2026-12-06), like Restock's put-away. No marked containers |
| E5 | Order | A **new order**, `bloat_crewexpanded_minenearby`: vanilla has no mining order to take over |
| E6 | Staying outside | **Decided 2026-12-06:** a **Harmony postfix** on `AIObjectiveFindSafety.GetPriority`, through the official `IHarmonyProvider` (section 4.3). Restock needed no Harmony; this would be the mod's first patch. The no-patch alternative and its cost are in 4.3 |
| E7 | How much vanilla logic we reuse | As in Restock (D7): walking and airlocks (`AIObjectiveGoTo`), diving gear (`AIObjectiveFindDivingGear`, called by GoTo), taking items (`TakeItem`). Aiming, cutting, picking, the trip and its safety rules are ours. Unloading reuses Restock's `AIObjectiveDeliver` and `Destinations` |

---

## 2. Facts

### 2.1 Checked directly in the source or game files

- **Minerals** carry `<LevelResource deattachduration="4">` with `<RequiredItem items="cuttingequipment" type="Equipped"/>`
  (`Content/Items/Materials/minerals.xml`, e.g. lines 34–41). Only items tagged `cuttingequipment` can free them.
- **Cutting** happens in `RepairTool.FixBody` (`Items/Components/Holdable/RepairTool.cs:791-800`): while the tool's ray hits an
  attached resource and the user has the required item equipped, `DeattachTimer` grows by `deltaTime × DeattachSpeed × …`.
  Partial progress is kept.
- **Aiming is required:** `RepairTool.Use` returns early unless the user holds Aim (`RepairTool.cs:242`). Each frame can also
  fail on a skill roll (`:248`), so low-skill bots cut slower.
- **Vanilla's AI aiming can't target ore:** `RepairTool.CrewAIOperate` only handles a `Gap` or a `Planter`; anything else
  resets and counts as done (`RepairTool.cs:892-900`). We need our own aiming loop.
- **`AIObjectiveGetItem` gives up outside:** `if (character.Submarine == null) { Abandon = true; }`
  (`Characters/AI/Objectives/AIObjectiveGetItem.cs:219-224`). Picking things up outside needs our own code.
- **FindSafety pulls bots inside** (`AIObjectiveFindSafety.cs:50-67`): when `CurrentHull == null`, its priority is 0 only with
  a "legitimate" reason (current order is `AIObjectiveGoTo` or `AIObjectiveReturn`, an active rescue, combat or return
  objectives with priority, or an active `AIObjectiveExploreOutside`) **and** protection (diving suit, or not low on oxygen
  and immune to pressure). Otherwise it's `EmergencyObjectivePriority - 10`.
- **Visibility:** `AIObjectiveGoTo` and `AIObjectiveExploreOutside` are public and not sealed; `AIObjectiveReturn` and
  `AIObjectiveRescue` are internal, so a plugin can't use them directly.
- **Objectives are disallowed outside by default:** when `character.Submarine == null`, `IsAllowed` returns
  `AllowOutsideSubmarine` (`AIObjective.cs:320-323`), which defaults to false; a disallowed objective gets priority 0 and is
  abandoned. Our objectives must override it, and `KeepDivingGearOn` (`AIObjective.cs:41`, default false), or the bot may take
  its suit off. `AIObjectiveExploreOutside` overrides both (`AIObjectiveExploreOutside.cs:15-20`).
- `GetFirstActiveObjective<T>` searches the current objective's whole subobjective chain with an `is T` check
  (`AIObjectiveManager.cs:836-837`).
- `AIObjective.Priority` has a public setter and `CalculatePriority` assigns `Priority = GetPriority()`
  (`AIObjective.cs:108, 413-419`), so a postfix can change the result.
- **Every item with a `<LevelResource>` in the 1.15.34.1 content** (offline scan of `Content/Items`): 5 plants (tag `plant`,
  no required item), 33 minerals (required item `cuttingequipment`), piezocrystal (never minable), and the traitor item
  `dementonite_mindsunraveled` (bare element, no `plant` tag; not a level resource). Plants are recognised by the tag.
- **`LevelResource` is internal** (`Items/Components/Holdable/LevelResource.cs:9`, no access modifier), so a plugin can't use
  `GetComponent<LevelResource>()`. Resources are recognised from public data instead: the prefab's `<LevelResource>` element
  (`ItemPrefab.ConfigElement`) and `Holdable.Attached` (`Holdable.cs:99`). `Holdable`, `Pickable` and `RepairTool` are public.
- **Harmony is part of the official plugin API:** `IHarmonyProvider` (`Plugins/Services/Interface/IHarmonyProvider.cs:47`)
  hands out one Harmony instance per plugin, and every patch made with it is removed automatically when the plugin unloads.

### 2.2 From the research reports, not re-checked line by line

- **Which items:** 28 ores in `minerals.xml` (tag `ore`, plus biome tags), 4 alien ores in `materials.xml` (`ore,alienore`) and
  `paralyxis` in `medmaterials.xml:370`. `piezocrystal` has `deattachduration="Infinity"` and requires a nonexistent item:
  never minable, skip it.
- **Plants** (fiberplant, elastinplant, aquaticpoppy, yeastshroom, slimebacteria; tag `plant`) are `LevelResource` items
  without a required item: picked by hand with `pickingtime="1.0"` through `Pickable.Pick` and its `WaitForPick` coroutine
  (`Pickable.cs:211-230`). The cutter does nothing to them.
- **Freeing:** at `DeattachDuration` the resource calls `Holdable.DeattachFromWall()` (`Holdable.cs:1298`); it becomes a normal
  loose item with physics enabled. A loose item is picked up instantly (`Holdable.cs:1050-1054`).
- **Tools:** the plasma cutter (`Content/Items/Tools/tools.xml:221`, range 150 px) needs an `oxygensource` or
  `weldingtoolfuel` inside and drains it. **A welding fuel tank inside a plasma cutter explodes** (`tools.xml:257`): bots must
  load oxygen tanks only. The alien "ancient weapon" also cuts but is rare; not supported.
- **Where resources spawn** (`Map/Levels/Level.cs`, `GenerateItems()` from line 3011): clusters of 3–6 on level walls facing
  tunnels, one cluster point every **192–384 m** along tunnels (30–60 % chance each) and every 96–192 m in caves (always), plus
  10–40 clusters in the abyss. They're placed with `submarine: null` and attached to the wall. **Resources are sparse: a small
  radius will often find nothing.**
- **Finding them:** `Item.ItemList`, filtered as in 2.1 (`LevelResource` itself is internal), or
  `Level.Loaded.PathPoints[].ClusterLocations[].Resources` and `Level.Loaded.AbyssResources`.
- **Not stolen goods:** level resources are never marked `SpawnedInNonPlayerOutpostOrSubmarine`, so `Illegitimate` is false.
- **Moving outside:** `AIObjectiveGoTo { AllowGoingOutside = true }` fetches a diving suit suitable for the depth
  (`AIObjectiveGoTo.cs:433-510`), opens doors and airlocks, and paths over sub and level waypoints. For an item target the end
  node must see the target; after the path it steers straight at it, and without a path it seeks with wall avoidance
  (`AIObjectiveGoTo.cs:706-765`, `HumanAIController.cs:332-450`).
- **No vanilla "tank low" return:** FindSafety only reacts once the suit tank is empty (`HumanAIController.cs:2010-2060`). We
  need our own threshold.
- **Monsters:** bots outside spot enemies within 800 px in a 70° cone and fight; combat is a legitimate outside reason.
- **Multiplayer:** bot AI runs only on the server (`Characters/AICharacter.cs:123-128`). The server decides resource detaching
  and syncs it (`LevelResource.cs:25-66`, server and client `LevelResource.cs`). No custom networking needed.

---

## 3. What vanilla lacks, and what we build

| Gap | Our part |
|---|---|
| No mining order | New order with options *Minerals*, *Plants*, *All* (section 4.1) |
| FindSafety drags bots back in | Harmony postfix: priority 0 while our trip is the current order and the bot is safe (4.3) |
| No AI aiming at ore | Own aiming loop, modelled on `RepairTool.CrewAIOperate`'s leak branch (4.4) |
| No picking up outside | Own pick-up step (cut or pick, then take into inventory) |
| No "tank low" return | Own safety rules: tank level, health, time limit, enemies, sub moving (section 5) |
| Plasma cutter with the right fuel | Fetch a cutter; if it has no oxygen tank, load one with Restock's `AIObjectiveDeliver` (never welding fuel) |

---

## 4. Design

### 4.1 Content (XML)

- `Content/Orders/Orders.xml`: a new `<Order identifier="bloat_crewexpanded_minenearby">` with options `minerals`, `plants`,
  `all`, category `maintenance` (`movement` since 1.9.0: the bots head out of the sub), `appropriatejobs="mechanic,assistant"` (the cutter uses mechanical skill), not ignored at
  outposts (outpost levels have no resources anyway).
- `Content/Texts`: order name, option names and the bot's spoken replies, in English. A text missing in the current
  language falls back to English (`Text/LocalizedString/TagLString.cs:86-90`), as the settings already do; the Load Items
  translations were only needed because vanilla translates that order's first three options.
- New settings (`ServerAuthority`, as in Restock):

| Setting | Default | Meaning |
|---|---|---|
| `MiningRange` | 200 m (slider 50–400 m) | How far from the sub bots look for resources |
| `MiningReturnOxygen` | 35 % | Head back when the suit's tank drops below this |
| `MiningMaxTripTime` | 150 s | Turn back after this long outside, counted from leaving the airlock (vanilla's exploring turns around after 150 s too); the swim home comes on top |

### 4.2 Code layout

```text
SharedSource/
├── Core/                           # existing; reused: AIObjectiveDeliver, Destinations, TargetReservations, ObjectiveTracker
│   ├── OrderWatcher.cs             # notices dismissed orders (M8; moved from Orders/Mine/MiningWatcher.cs)
│   └── AIObjectivePutAway.cs       # puts away what a dismissed order left (M8; was AIObjectiveMinePutAway)
└── Orders/Mine/
    ├── MineOrder.cs                # identifiers, options
    ├── MiningTargets.cs            # finds attached resources in range, filters (piezocrystal, depth, reserved)
    ├── AIObjectiveMineNearby.cs    # the order: prepare → trip → unload, repeated
    ├── AIObjectiveHarvest.cs       # one resource: reach, cut or pick, take
    ├── MiningSafety.cs             # when to turn back (section 5)
    ├── PlasmaCutter.cs             # the cutter and its tank (M7)
    ├── FindSafetyPatch.cs          # Harmony postfix (4.3)
    └── MineDebugCommands.cs        # cheat-only test commands
```

### 4.3 Staying outside (E6)

Two things keep a bot outside:

1. **Our objectives allow it.** `AIObjectiveMineNearby`, `AIObjectiveHarvest` and any of our own subobjectives override
   `AllowOutsideSubmarine => true` and `KeepDivingGearOn => true` while a trip is under way (as `AIObjectiveExploreOutside`
   does). Without this they'd be abandoned the moment the bot leaves the airlock.
2. **FindSafety lets it.** A postfix on `AIObjectiveFindSafety.GetPriority`: when the bot is outside, its **current order** is
   our `AIObjectiveMineNearby` in the *trip* or *return* state, and `MiningSafety` says it's safe, set the priority to 0. The
   postfix stays active on the way back, so our own return isn't overridden halfway. In every other case vanilla's value
   stands: a bot whose order ends or whose safety check fails (and every bot once the plugin unloads, which removes the patch)
   is brought home by vanilla's FindSafety and `AIObjectiveReturn`.

**The no-patch alternative:** make `AIObjectiveMineNearby` a subclass of `AIObjectiveGoTo` (public, not sealed), so vanilla's
`CurrentOrder is AIObjectiveGoTo` check passes. Cost: GoTo's own movement, priority and completion logic runs in our order
object and has to be overridden piece by piece, and every vanilla change to GoTo can break it. Subclassing
`AIObjectiveExploreOutside` has the same problem plus its private 150 s turnaround. The postfix is narrow, explicit and
removed by the game on unload, so it's the recommendation.

### 4.4 Objective tree

```text
AIObjectiveMineNearby (order)
├── Prepare (inside):
│   ├── minerals wanted and no cutter in hand → fetch a plasma cutter; load an oxygen tank if it has none
│   └── diving suit: AIObjectiveGoTo fetches one itself when the path leads outside
├── Trip (outside), repeated per resource:
│   └── AIObjectiveHarvest
│       ├── AIObjectiveGoTo(spot in front of it) { AllowGoingOutside }, then steer to the stand point (4.5)
│       ├── minerals: hold the cutter, CursorPosition = ore, Aim + Shoot from the stand-off, until detached
│       ├── plants: pick (MQ3)
│       └── take the freed item into the inventory
└── Unload (inside): AIObjectiveDeliver each collected item → Destinations.FindStorage
```

The trip ends when the inventory is full, nothing is left in range, or a safety rule fires (section 5). Then the bot
swims back, unloads, and starts the next trip if there's still something in range. With nothing in range the bot says so
and the order stays active, waiting. With *All* and no plasma cutter aboard, the bot collects plants only and says so.

**The way back (MQ11):** first choice is `AIObjectiveGoTo` to the storage destination with `AllowGoingOutside`, which paths
through the airlock over sub and level waypoints. Vanilla itself uses the internal `AIObjectiveReturn` for this, which adds
airlock targeting and retry/unstuck logic. Fallbacks, in order: create vanilla's `return` order objective through the public
`AIObjectiveManager.CreateObjective` as a subobjective; or end the exemption and let vanilla's FindSafety bring the bot in.

**Dismissed mid-trip:** the bot comes home through vanilla's FindSafety, and once inside puts the haul and the cutter away
(the cleanup step of the order, run as a short-lived objective as Restock's put-away does).

### 4.6 A swim that gets stuck outside

Found while fixing 4.5 (`mine_claims` failed in about half of all server processes, on main too).
Outside, `AIObjectiveGoTo` paths over waypoints, and the sub's own outer waypoints count as level waypoints for a
swimmer outside (`PathFinder.FindPath`, `includeOutsideSubWaypoints`). Now and then the path ends at the Dugong's stern
waypoints, 50 m short of the spot; the GoTo reaches that end, plans the same short path again every second or so
(`IndoorsSteeringManager.CalculateSteeringSeek`) and never completes, until the trip's time limit sends the bot home.
Whether it happens differs from process to process (the replanning timer is random), not from run to run.

The harvest now watches its swim (`AIObjectiveHarvest.Update`, since `Act` doesn't run while the GoTo does): outside a
hull, if the bot hasn't got 1 m closer to the spot for 8 s and there's open water (no rock or sub wall) on the straight
line to the spot, the GoTo is dropped and the bot swims straight at the spot at 2 m/s. If the straight line closes or
that swim stalls for 8 s too, it goes back to a pathed swim (which counts against the 3 swims per resource). The trace
prints the swim's position and path node every 5 s, and "swim stuck ... swimming straight at it" when this kicks in.

### 4.7 Resources in a cave (issue #30)

Found in a singleplayer campaign (Cold Caverns): an assistant put on a suit and then stood still, giving up on every
mineral in a cave with "no path". The level was rebuilt on the server from the campaign's level data (BaroRemote's
`level_data`), and `tests/mine_minerals_in_cave.json` reproduces it. Two things stop vanilla's path search:

1. **From inside the sub.** A sub's waypoints are linked only to each other and the level's only to each other
   (`WayPoint.linkedTo`), so a path from inside ends at one of the sub's own waypoints. `PathFinder.FindPath` also only
   takes an end node within about 31.6 m of the target from inside (it skips nodes more than 100 m away and multiplies
   a level node's squared distance by 10). A spot deep in a cave has no such node, so there is no path at all. The bot
   now first swims out to its sub's outer waypoint nearest the spot, then on to the spot over the level's waypoints only
   (`AIObjectiveHarvest.FindExitWaypoint`).
2. **Ice.** Level generation fills some cave cells with ice chunks (`DestructibleLevelWall`, 50 health,
   `Level.CreateIceChunk`), and a cave waypoint inside intact ice counts as blocked (`PathNode.IsBlocked`). In the test
   level one chunk seals the cave: only 14 waypoints can be reached from outside, and vanilla returns "unreachable" with
   and without its visibility check. When a swim outside finds no path, the bot now searches the level's waypoints
   itself, with waypoints in intact ice allowed but costly, and takes the first ice chunk on that route
   (`AIObjectiveHarvest.FindBlockingIce`). It swims to the free waypoint in front of it, aims the plasma cutter just
   into the ice from the mineral stand-off (4.5) and fires until the chunk breaks (the vanilla cutter does 5 damage a
   second to level walls, `levelwallfixamount`), then swims on. A destroyed chunk no longer blocks its waypoints, so the
   next path search goes through. Limits: at most 3 chunks per resource, 90 s for the whole ice phase, and the ice is
   given up if its health doesn't drop for 10 s. A bot without a cutter (plants only) gives up on a cave sealed by ice.
   The trace prints "ice seals the way at ..." and "cut through ice".

The ice time isn't part of the oxygen budget for a target (`WorkSeconds`); the usual turn-back checks during the trip
cover it.

### 4.5 Cutting a mineral: stand-off and aiming

Added after 1.2.2, after players saw bots swim right up to a mineral, push their hands and the cutter into the rock, and
cut without the mineral ever coming loose.

**Why being close fails.** `RepairTool.Use` (`Items/Components/Holdable/RepairTool.cs:283-309`) starts the beam at the
muzzle (`item.WorldPosition + TransformedBarrelPos`) only if nothing solid (`CollisionWall | CollisionLevel |
CollisionItemBlocking`) lies between the shoulder (`AnimController.AimSourceSimPos`) and the muzzle. Otherwise the beam
starts where that line enters the rock and runs on from there for `Range`, so it can begin beside or past the mineral;
the arms, pushed about by the rock, also spoil the aim. The order
used to work from half of `RepairTool.CalculateReach` (`:870-879`), which is `Range + BarrelPos.X + ArmLength * 2`; but
`ArmLength` is in physics units (about 0.6) and the rest in pixels, so the reach is about 205 px and the spot ended up
about 1 m from the mineral's centre, with the body. The shoulder-to-muzzle length of an aiming bot alone is more than
that (arm, `aimpos="60,0"`, `barrelpos="55,10"`), so the muzzle was in the rock. Level generation also sinks minerals
up to 40 px deeper than the spawn helper did (`RandomOffsetFromWall="80"`, applied as ±half, `Level.cs:3680-3682`).
Measured with the trace on the old code (scenario below): the bot worked with the muzzle about 0.4-0.5 m from the
mineral's centre and fired with it in the rock on every mineral. On the test wall the protruding mineral still took
enough hits to come loose; how often it doesn't depends on the wall's shape and the bot's arrival, which is what
players saw.

**The vanilla numbers** (`Content/Items/Tools/tools.xml`, plasma cutter): `range="150"` (the beam's length from the
muzzle, in pixels), `barrelpos="55,10"`, no `spread` (the beam runs straight along the cutter), `repairmultiple="true"`.
With `repairmultiple` the beam is not stopped by level rock or by a neighbouring mineral: the hit loop
(`RepairTool.Repair`, `:450-512`) only breaks when the kind of body changes after an item or a structure. Rock (a level
cell, for which `FixBody` returns true) never ends it, and an attached mineral (a sensor in `CollisionWall` with the
item as user data, `LevelResource.CreateTriggerBody`) followed by another mineral doesn't either: both are cut. A sub
wall ends it (`maxoverlappingwalldist="0"`).

**Where the bot stands.**
- The stand point is out along the wall normal (from the item's rotation, as level generation sets it). If that isn't
  open, points 25° and 50° to either side of it, then the side facing the bot. A point counts as open when there's no
  rock or sub wall from the mineral to it, 40 px to each side of it, and 100 px behind it (the body).
- Distance: the **shoulder** stays `muzzle length + 0.5 × Range` from the mineral's centre, so the muzzle hangs about
  75 px in front of it, clear of the rock, with the other half of the beam to spare. The muzzle length is measured on
  the bot itself once it aims the cutter (shoulder to `cutter.WorldPosition + TransformedBarrelPos`, smoothed), and
  estimated before that (arm length + barrel offset + 40 px).
- The point the bot steers to is recomputed every update from that length and the shoulder's current offset from the
  body, so it holds whatever pose the bot is in and pulls the bot back out if it drifts in (faster when the muzzle is in
  the rock).
- The cutter is taken in hand and aimed from the start of closing in, so its pose is real by the time the bot cuts.

**When it fires** (all must hold, checked every update):
1. The muzzle is clear: vanilla's own shoulder-to-muzzle check above finds nothing.
2. The mineral is between 0.3 × and 0.9 × `Range` from the muzzle. Closer, the bot backs out to the stand-off first
   (it otherwise started on the next mineral of a cluster from wherever it was, muzzle a few cm from it).
3. The beam's line passes through the mineral: along the cutter's forward direction, within half the mineral's body
   extent (at least 15 px) of its centre.
4. No sub wall and no friendly character on the line from the muzzle to the mineral (as before, like vanilla's leak
   welding). Level rock and neighbouring minerals on the line don't count, since they don't stop the beam.

**Blocked line.** If the muzzle stays in the rock, or a sub wall stays in the way, for 3 s while the bot is at the
stand point, it gives up that direction and works from the next open one; after 3 such moves, or with no open point
left, it gives up the mineral.

**Full physics.** Unchanged: `FullPhysics` holds the bot from closing in until the cut ends. The trace reports the
muzzle's distance from the mineral every 2 s while cutting, and "fired with the muzzle in the rock" if that ever happens.

---

## 5. Behaviour rules

1. **Sub stopped:** no trip starts while the main sub moves faster than about 0.5 m/s (MQ9). If it starts moving during a
   trip, every bot turns back at once.
2. **Turn back when:** the suit tank can't cover the swim home plus a margin (with `MiningReturnOxygen` as a floor, MQ12),
   health below 75 %, `MiningMaxTripTime` reached, an enemy spotted nearby, or the cutter's tank empty with only minerals
   left. Turning back = the same return as a finished trip.
3. **Depth:** skip resources deeper than the bot's suit is rated for (`IsSuitablePressureProtection`).
4. **No double work:** one bot per resource (`TargetReservations`), and bots prefer different clusters.
5. **Never welding fuel in a cutter.** Only `oxygensource` items are loaded into it.
6. **Range is measured from the sub**, not the bot, so bots don't drift away cluster by cluster.
7. **No items left outside:** a freed resource the bot couldn't take is left alone; nothing the bot carries is dropped outside.
8. **Unloading** uses Restock's rules: claimed free slots, re-plan when full, vanilla's put-away only as the last resort.

---

## 6. Lifecycle and unloading

- Round end and `Dispose`: `ObjectiveTracker` already removes all objectives from this assembly; the new order's orders are
  removed on `Dispose` like `loaditems`.
- Harmony patches are removed by the game on unload; bots outside at that moment fall back to vanilla FindSafety and swim home.
- Settings are registered through the existing `ModSettings` (released in `Dispose`).
- **Uninstalling:** unlike Load Items, Mine Nearby has no vanilla order to fall back on. A campaign saved with a Mine Nearby
  order will log a load error for it without the mod, as the old separate restock order did. README must say so when the
  feature ships.

---

## 7. Milestones and acceptance tests

Tested in singleplayer and on a dedicated server, like Restock.

**M5 — Foundation** (tested 2026-12-06)
- Order, options, texts, settings, factory, Harmony patch scaffold, `MiningTargets`.
- ✅ The order shows with its options in English and one other language; giving it causes no errors.
- ✅ `bloat_crewexpanded_resources` lists the resources in range with distance and kind; piezocrystal never appears.
- ✅ Unloading logs "successfully unloaded".

**M6 — Plants (first trips outside)** (tested 2026-12-06, singleplayer)
- Built: `AIObjectiveHarvest` (swim to a plant, pick it with vanilla's `Holdable.Pick`) and the Inside → Trip → Return cycle
  in `AIObjectiveMineNearby`. All three options collect plants only for now; minerals come with M7.
- ✅ A bot ordered *Plants* puts on a suit, leaves through an airlock, picks a plant, returns and stores it.
- ✅ The bot isn't dragged back by FindSafety mid-trip; after the trip it comes back by itself.
- ✅ With nothing in range the bot says so and waits, without leaving the sub.
- ✅ Starting the engine while the bot swims to a plant: it turns back at once.
- ✅ A very short `MiningMaxTripTime`: the bot turns back after that long outside.
- ✅ A suit tank at about 20 % or health below 75 %: the bot stays in and says why, without going in and out of the airlock.
- ✅ A plant where the nearest room on the way back isn't the airlock: the bot still gets in.
- ✅ Dismissing the order outside: the bot comes back in (vanilla FindSafety).

Turn-back details built in M6 (the full rule set is M8): the checks run every update, also halfway to a plant. A trip cut
short for safety keeps the bot in for 30 s. Before a trip a worn suit needs `MiningReturnOxygen` + 10 points in its tank
(vanilla fetches suits with as little as 10 %, `AIObjectiveFindDivingGear.GetMinOxygen`). A plant the bot couldn't reach is
skipped for 60 s, doubling with each further failure. The swim back goes to the hull of the home sub's nearest waypoint;
after two failed attempts FindSafety is let through to bring the bot in.

First test (2026-12-06): bots reached the plants but flailed in front of them without picking. Two causes, both fixed:
GoTo's "close enough" for an item is its interact distance plus half its size plus swimming/outside slack, so the swim
ended out of reach; and removing the GoTo kept its last steering (`SteeringManager` holds it until `Reset`), so the bot
drifted off and `WaitForPick` cancelled. `AIObjectiveHarvest` now swims the last stretch itself (`SteeringSeek`) and
resets steering every update while picking.

Second test: the bots still turned rapidly and picked only by chance. The pick/approach switch depended on
`CanInteractWith`, which flips with the swimming body's rotation, so the bot alternated every update; cancelled picks
used up the three attempts and the bot moved to the next plant. The indoor steering manager, still active outside after
a swim, also turns `SteeringSeek` into waypoint pathfinding. `AIObjectiveHarvest` now has fixed phases (swim, close in,
pick) switched on distance with a margin, steers manually and slows down near the plant, restarts cancelled picks within
a 12 s limit, and logs its decisions to `bloat_crewexpanded_minetrace`.

Third test (trace): the bot never left the swim phase. A GoTo to an item only completes once the bot can interact with it
(`AIObjectiveGoTo.CheckObjectiveState`), and outside its wall avoidance pushes the bot off the wall the plant grows on,
so it circles. The swim now targets an `OrderTarget` 0.7 m in front of the plant, out along the wall normal (from the
item's rotation, as `Level.cs` sets it), checked with a raycast.

Fourth test: works. One fix after it: after a pick the next target is searched right away (the 5 s search throttle
had returned the cleared result, so a trip ended after two plants). Then the whole M6 list passed.

**M7 — Minerals** (tested 2026-12-06, singleplayer)
- Built:
  - `PlasmaCutter`: finds a carried cutter, the tank it may fire on (an `oxygensource` that isn't `weldingtoolfuel`), and a
    spare `oxygentank` (≥ 50 %) in the bot's pockets or in storage, never out of a suit, mask or tool (vanilla's item
    search would also look inside the bot's own suit).
  - Before a trip, if minerals are wanted and in range: fetch a cutter (vanilla `AIObjectiveGetItem`), then fetch a tank
    and load it directly, taking out whatever was in the cutter. A loaded tank under 20 % is swapped. No cutter or tank:
    minerals are left alone for 60 s and the trip goes ahead with plants.
  - `AIObjectiveHarvest` for minerals: the spot is half the cutter's reach (`RepairTool.CalculateReach`) out from the
    wall (replaced after 1.2.2 by the stand-off in 4.5: that spot put the muzzle in the rock). Cut phase: cutter in both hands (`AIController.TakeItem`), cursor on the mineral, Aim and Shoot held, so the
    game fires it as for a player (`Character.Control`). It fires only when pointing at the mineral (within 45°) with no
    friendly or sub wall on the line, as vanilla's leak welding. Once the mineral comes loose: take it in the same
    update (instant pick when detached), or follow it for up to 10 s. The cutter goes back to a pocket on every exit.
  - A give-up caused by the cutter (gone, empty, can't hold it) doesn't count against the mineral.
  - Simple physics (fixed after M9): vanilla disables a bot's limbs ("simple physics", `AICharacter.Update`) when it's
    more than about 100 m outdoors from every player (server: closest client; singleplayer: controlled character or
    camera), and then the held cutter can't aim: it fires, but the mineral never comes loose. The order's range is
    200 m, and on a server without clients every bot is always that far. `FullPhysics` keeps the bot in full physics
    from closing in on a mineral until the cut ends, by raising the bot's own `Params.SimplePhysicsDistance*` (a
    per-character instance, so nobody else is affected; vanilla re-decides the mode every frame before the AI runs, so
    setting `SimplePhysicsEnabled` directly would flip it every frame). The hold is renewed every update and lapses
    0.5 s after the bot stops cutting; dead and incapacitated bots are never held. Swimming, picking plants, taking a
    freed mineral and the way back don't need limbs (positions and `CanInteractWith` use the collider), so they stay
    as vanilla decides. Tested by `tests/mine_minerals_fuel_swap_then_cut.json`.
- Facts checked for M7: the cutter's beam hits sensors (`RepairTool.Repair`, `ignoreSensors: false`), so it reaches the
  mineral's trigger body; a swimming, aiming bot turns towards the cursor by itself (`HumanoidAnimController`); the AI
  clears all inputs at the start of each update, so a bot pulled off a cut stops firing; vanilla only puts away held items
  while the bot is in a hull, never outside.
- ✅ Cutting one `bloat_crewexpanded_spawnresources minerals` ore by hand works (checks the test helper first).
- ✅ A bot ordered *Minerals* fetches a plasma cutter, loads an oxygen tank if needed (never welding fuel), cuts an ore free and
  brings it back.
- ✅ A cutter with welding fuel in it: the bot swaps it for an oxygen tank before going out.
- ✅ A low-skill bot also manages, just slower.
- ✅ With *All* and no plasma cutter aboard, the bot collects plants only and says so.

**M8 — Safety and several bots** (tested 2026-12-07, singleplayer)
- Built:
  - **Oxygen by distance (MQ12):** the tank must cover the swim back from where the bot is: distance to the sub's hull ×
    1.3 (paths aren't straight) ÷ 2 m/s × the drain, plus 10 points, and never less than the `MiningReturnOxygen`
    setting. The drain starts at vanilla's 0.3 %/s and is measured on every trip of 20 s or more. Each target must
    also be affordable: swim there, work there (10 s for a plant, 30 s for a mineral), and still have the return reserve
    from there. Targets the tank doesn't cover aren't started. The same rule drives the FindSafety patch.
  - **Before a trip:** the bot puts on a suit first (vanilla `AIObjectiveFindDivingGear`), then searches with its real
    suit rating and tank. If the suit's tank is short for the chosen target (plus a 10-point start margin), it swaps in a
    fuller spare `oxygentank` from storage (≥ 20 points fuller). If none, it stays in and says why, and checks again after
    60 s. The suit stays on between trips, so it isn't taken off and on at every return.
  - **Depth:** resources deeper than the worn suit's rating less vanilla's 500 m warning margin are skipped.
  - **Enemies:** a hostile, conscious creature outside (not inside a wreck) within 15 m of the bot makes it turn back;
    within 15 m of the sub it keeps the bot in. Filtered like vanilla's `SpotEnemies`.
  - **Several bots:** besides the per-resource claims, a resource within 5 m of another bot's claim counts as 15 m
    farther away, so bots spread over different clusters. Bots of one sub leave at least 4 s apart (MQ8). A give-up
    because another bot claimed the resource doesn't put it on the ignore list.
  - **Interruptions:** when another objective takes over (a fight, FindSafety), the cutter goes back to a pocket and
    steering stops; the harvest carries on afterwards.
  - **Dismissal:** vanilla gives an order no callback when it's dismissed, so Core's `OrderWatcher` (on the plugin's
    post-update hook, every 0.5 s) checks whether each Mine Nearby order is still among the bot's orders. If not: the
    harvest and claims are dropped, the cutter is pocketed, and `AIObjectivePutAway` puts the haul and the cutter
    (if the order fetched it) into storage once the bot is back inside. If the bot still has another Mine Nearby order,
    that order takes the haul over. Vanilla may clear the put-away objective (`CreateAutonomousObjectives`); the watcher
    adds it back while items are left.
    Since 1.10.1 a dismissed objective does nothing more: vanilla keeps running its current objective until it sorts
    its objectives again, and an order changed in the middle of a pick went on collecting into a haul nobody unloaded
    (`tests/core_mine_order_changed_mid_pick.json`). The harvest's target counts as haul when the bot already holds
    it, and a plant whose timed pick is still running is put away (or taken over) once it arrives. While a rebuilt
    idle entry of the same order is still scheduled (vanilla adds it after up to 0.5 s), the watcher waits for it
    to take the items over instead of starting the put-away, which could store a sprayer first
    (`tests/clean_idle_yields_to_order.json`).
  - The trace logs, per target, the distance, the oxygen budget and the tank, and after it the time and tank used; per
    trip the measured drain.
- Facts checked for M8: suit tanks drain 0.3 %/s (oxygenite 0.5, `divinggear.xml`); bots swim fast outside once more
  than 3 m from their goal, 2.5 m/s less 20 % in a suit; `Level.GetRealWorldDepth` adds 80 000 outside the campaign, so
  the depth rule is barely testable outside it; vanilla takes a suit off inside unless the current objective keeps it
  on (`HumanAIController.UnequipUnnecessaryItems`); `AIObjectiveManager.SetOrder` clears the bot's other objectives when
  its last order is dismissed; `PluginOnPostUpdateDelegate` runs on client and server (`GameMain.Update`).
- ✅ Each turn-back rule works: tank low, health, time limit, enemy, sub moving.
- ✅ A single target near the edge of the range: the trace's oxygen budget matches what the trip used.
- ✅ Every spare tank aboard is low: the bot stays in, says so, and doesn't put the suit on and off over and over.
- ✅ Too-deep resources are skipped (campaign only).
- ✅ Three bots never work on the same resource, spread over different clusters and don't crowd the airlock.
- ✅ A bot dying or being knocked out outside leaves no stuck claims.
- ✅ Dismissing the order mid-trip: the bot swims home, puts the haul and the cutter away, nothing stays in its hands or
  is dropped outside. Also while it's already being brought home as unsafe.
- ✅ Mine Nearby as a second order, dismissed; and giving the order again (other option) before the put-away is done.

**M9 — Hardening and release** (tested 2026-12-07, dedicated server with two clients)
- Done:
  - Multiplayer review: bot AI, and with it every mining step, runs only on the server (`AICharacter.Update`). Clients
    also build the order objective (`Character.SetOrder` runs everywhere) but never act on it; a dismissal seen on a
    client finds no harvest, claim or haul there and moves no items. Cutting uses the same held Aim/Shoot inputs and
    cursor as vanilla's own tool use (`AIObjectiveExtinguishFire`, `AIObjectiveCombat`), which the game syncs. Picking,
    detaching and inventory moves go through vanilla calls that create their own network events. No custom networking.
  - Unloading: shared state (watcher, drains, enemy checks, airlock times, reservations) is cleared before the
    objectives are removed; the game removes the patch and the hook. A bot outside then swims back in with vanilla's
    FindSafety and keeps its haul.
  - Performance: the level-wide resource search runs at most every 5 s per bot; the enemy checks (per bot and at the
    sub) are cached for 1 s; the watcher ticks every 0.5 s and returns at once when nothing is watched.
  - Old saves: without the mod, a saved Mine Nearby order logs one error and is skipped (`CharacterInfo.LoadOrders`).
  - README: a Mine Nearby section, settings and uninstall notes. Version 1.1.0.
- ✅ Dedicated server with two clients: both see the bots leave, pick plants and cut minerals (beam and sparks), the
  resources come loose and end up in storage; speech lines show; no errors on server or clients.
- ✅ A client gives and dismisses the order; the put-away happens on the server.
- ✅ Unloading mid-trip (leave the server with a bot outside, or disable the mod between rounds): no errors, the
  bot comes back in on the next start; "successfully unloaded" in the log.
- ✅ Performance: three bots mining, no noticeable frame drop on the server (`showperf` on the client host).

**Automated scenarios** ([tests/](../tests/README.md), BaroRemote on a headless dedicated server). The ✅ items above
were tested by hand; these scenarios repeat the ones a server without clients can check:

| Item | Scenario |
| --- | --- |
| M6 suit up, go out, pick, return, store | `mine_plants_full_trip` |
| M6/M8 sub moving: turns back at once, mid-harvest | `mine_turnback_sub_moving` |
| M6/M8 time limit, counted from leaving the sub | `mine_turnback_rules` |
| M6/M8 hurt bot stays in; hurt outside turns back | `mine_turnback_rules` |
| M8 tank low outside turns back | `mine_turnback_rules` |
| M8 enemy nearby turns back | `known_failing/mine_turnback_enemy` (known failing, see tests/README.md) |
| M8 every spare tank low: stays in | `mine_low_spare_tank_stays_inside` |
| M8 three bots, own targets | `mine_claims` |
| M8 a bot dying outside leaves no claim | `mine_claims` |
| M7 cut a mineral free and collect it | `mine_minerals_fuel_swap_then_cut` |
| 4.5 stand-off: a mineral sunk into the wall, cut with the muzzle clear, in full physics | `mine_minerals_wall_standoff` |
| M7 welding fuel swapped for an oxygen tank | `mine_minerals_fuel_swap_then_cut` |
| M7 All with no cutter aboard: plants only | `mine_all_without_cutter_picks_plants` |
| M7 the cutter fetched for the order goes back | `core_mine_dismiss` |
| M8 dismissal, put-away, re-order, option change | `core_mine_*` |

Manual only:
- **UI and texts**: the order in the command wheel, other languages, speech lines (BaroRemote sees no chat or speech;
  the trace covers the decisions behind them).
- **Real clients** (M9): what clients see, a client giving or dismissing the order, leaving a server mid-trip.
- **A low-skill bot** cutting minerals (M7): slower is a matter of degree, not a pass or fail.
- **Too deep** (campaign levels only; BaroRemote starts sandbox and mission rounds), the airlock stagger and crowding
  (timing, not observable), the oxygen budget matching a real trip, a way back whose nearest room isn't the airlock
  (depends on the level), performance.

**Test helpers (cheat-only):**
- `bloat_crewexpanded_resources` lists resources in range.
- `bloat_crewexpanded_spawnresources [minerals|plants] [count] [offset]` attaches test resources to the nearest wall, so tests don't depend on
  level luck (MQ10). `offset` (±50 px) moves them out of or into the wall, as level generation's random offset does. Singleplayer, or a server nobody has joined (automated tests): the attached state
  isn't synced to clients.
- `bloat_crewexpanded_fullphysics [on|off]` keeps every bot out of simple physics for the round, as a player next to
  it would; on a server without players this is the stand-in for a real game with a client nearby.
- `bloat_crewexpanded_minetrace [on|off]` prints the bots' decisions (states, approach phases, picks, give-up and
  turn-back reasons) to the console.

---

## 8. Open questions

| # | Question | How we find out |
|---|---|---|
| MQ1 | How does a freed ore move (sinks, drifts)? Can the bot take it right away? | M7 test: the bot tries the instant pick in the update the ore comes loose, then follows it for 10 s |
| MQ2 | Does `TakeItem` work outside the sub, for an item with `Submarine == null`? | M6 prototype |
| MQ3 | Best way for a bot to pick a plant: `Pickable.Pick` (needs the select key held through `WaitForPick`) or detaching ourselves; does it sync in MP? | **Answered (M6):** vanilla `Holdable.Pick` with the Aim input cleared; the bot waits through `WaitForPick` like a player. The server decides the pick and syncs it; confirmed on a dedicated server in M9 |
| MQ4 | Holding and aiming the cutter outside: equipping it in both hands, `CursorPosition` in world coordinates | M7 test: `TakeItem(equip)`, world cursor, Aim+Shoot inputs; trace shows firing and tank use |
| MQ5 | Can GoTo reach resources in side caves off the main path, and from which waypoint? | **Answered (issue #30, 4.7):** not from inside the sub, and not past intact ice; the bot goes out first and cuts the ice |
| MQ6 | Is 200 m a good default range given how sparse resources are? | M6 playtesting with `bloat_crewexpanded_resources` |
| MQ7 | Does the patch target (`AIObjectiveFindSafety.GetPriority`) match the shipped 1.15.34.1 DLL? | **Answered (M5 test):** the patch applies without errors |
| MQ8 | Does the airlock become a bottleneck with several bots? | **Answered (M8 test):** bots of one sub leave at least 4 s apart; no crowding with three bots |
| MQ9 | What counts as "stopped" (speed threshold), and is docked fine? | M6 |
| MQ10 | Can a debug command attach a resource to a wall the way level generation does (`AttachToWall`)? | **Answered (M5 test):** yes, `bloat_crewexpanded_spawnresources` attaches them with `AttachToWall` |
| MQ11 | Does a plain `AIObjectiveGoTo` (`AllowGoingOutside`) reliably bring a bot back in through the airlock, or do we need vanilla's `return` order objective (retry/unstuck logic)? | M6 test: GoTo to the hull of the nearest home-sub waypoint, two tries, then FindSafety |
| MQ12 | Is a fixed 35 % tank floor enough at the maximum range (400 m)? Needs a suited bot's swim speed and tank use; then turn back on "tank for the way home + margin" | M6: measure swim speed and tank drain |
