# CrewExpanded — Recycle Plan

Status: **Planned 2026-12-07; implemented and tested on a dedicated server 2026-12-08.** Fifth feature of CrewExpanded, after Restock Equipment ([PLAN.md](PLAN.md)), Mine Nearby
([MINE_NEARBY.md](MINE_NEARBY.md)), Clean Stains ([CLEAN_STAINS.md](CLEAN_STAINS.md)) and the Deconstruct overhaul
([DECONSTRUCT.md](DECONSTRUCT.md)). Target game version **1.15.34.1**.

A new order: bots collect **empty ammo boxes, fuel tanks and the like**, take them to a fabricator with the other
ingredients, and **refill them with the fabricator's recycle recipe**, as a player would. The refilled items go to storage,
where Restock picks them up. Nothing in vanilla does this: no bot ever uses a fabricator.

Sources: the game source (`FakeFishGames/Barotrauma`, `master` at d0f6921, matching 1.15.34.1) and the installed game's
`Content/` XML. Paths are relative to `Barotrauma/BarotraumaShared/SharedSource/` unless stated otherwise.

---

## 1. Decisions

| # | Decision | Choice |
|---|---|---|
| R1 | Starting the fabricator | **Call vanilla's private `Fabricator.StartFabricating(recipe, user)` through Harmony's `AccessTools`** (decided 2026-12-07). It's what the player's button runs (via `ServerEventRead`), so time, skill, quality, skill gain, power, the progress bar and multiplayer sync are all vanilla's. This is reflection on one private method, which AGENTS.md restricts; the user chose it over reimplementing fabrication. Looked up once at load; if a game update renames or changes it, the order says so and does nothing (no crash), as the FindSafety patch does |
| R2 | What is refilled | **Chosen by order options** (decided 2026-12-07). Proposed: *Ammo* (ammo boxes), *Fuel tanks* (welding fuel, incendium fuel), *Everything* (also oxygenite tanks and fuel rods, which use valuable ingredients) |
| R3 | Ammo box type | **The same type as the empty box** (decided 2026-12-07): an empty coilgun box becomes a coilgun box again, using the first of its recipes whose ingredients are aboard |
| R4 | Who starts it | **Order only** (decided 2026-12-07): it uses up materials, so only when a player asks. No idle entry. **Since 1.8.0** an optional idle mode, off by default, that never uses the last of an ingredient (2026-12-08, [SETTINGS.md](SETTINGS.md#idle-modes)) |
| R5 | Order | A **new order**, `bloat_crewexpanded_recycle`, *Recycle*, category Maintenance (**Operate since 1.9.0**: it works a machine), options per R2 |
| R7 | Tanks from tools | **Go back into the tool they came from** (decided 2026-12-07): an empty fuel tank taken out of a stored welding tool or flamer is refilled and put back into that tool (or, if the tool is gone or full, stored). Otherwise the order would leave a pile of empty tools, since Restock only refills oxygen and batteries |
| R8 | Fabricator core | **Shared, not Recycle-only** (decided 2026-12-07): the private call, recipe lookup, loading the input and storing the output live in Core (`Core/Fabrication/`), so a later *Fabricate* order (keep N of an item in stock, e.g. medicine or munition parts) builds on it |
| R6 | Reused logic | Fetching and carrying (`AIObjectiveGetItem`, `AIObjectiveDeliver`, `Destinations`, slot claims), the shared put-away after dismissal (Clean Stains 4.4), the deconstructor's output handling ideas (Deconstruct 4.2) |

---

## 2. Facts

### 2.1 Recycle recipes (`Content/Items/**`)

- A recycle recipe is a `<Fabricate displayname="recycleitem">` on the **full** item, with one `RequiredItem` for the
  **empty** one: `mincondition="0.0" maxcondition="0.1" usecondition="false"` (empty means ≤ 10 % condition), plus other
  ingredients. Examples:
  - Welding fuel tank: empty `weldingfueltank` + `ethanol`; mechanical 15; 5 s (`Items/Tools/tools.xml`).
  - Incendium fuel tank: empty `incendiumfueltank` + `incendium`; mechanical 30; 10 s.
  - Oxygenite tank: empty `oxygenitetank` + 2 `liquidoxygenite`; mechanical 40.
  - Fuel rod: empty `fuelrod` + `uranium` (thorium rods + `thorium`); electrical 15.
  - Ammo boxes: **any** empty box with tag `ammobox` (`defaultitem` only picks the UI's default) + munition parts
    (`munition_core`, `munition_jacket`, `munition_propulsion`, advanced parts for some); several recipes per box type
    (`Items/Weapons/*.xml`). Defense bot ammo uses tag `defensebotammo`.
- Other `recycleitem` recipes turn materials into other materials; they have no empty item and are **not** refills.
  Refill recipes are found in code by the rule above (a required item with `MaxCondition ≤ 0.1` and `UseCondition` false),
  so modded refill recipes work too.
- Recipes are public: `ItemPrefab.FabricationRecipes` (`FabricationRecipe.RequiredItems`, `RequiredSkills`,
  `SuitableFabricatorIdentifiers`, `RecipeHash`), `RequiredItem.IsConditionSuitable`.

### 2.2 The fabricator (`Items/Components/Machines/Fabricator.cs`)

- **No public way to start it.** `StartFabricating(FabricationRecipe, Character user, bool addToServerLog)` is private;
  the player's button reaches it through the client UI (`BarotraumaClient/.../Fabricator.cs`) or the server's
  `ServerEventRead`. Its recipe list and `amountRemaining` are private too.
- `StartFabricating` checks the output has room, takes the ingredients from what's **available**: the input container
  (5 slots), linked containers (a linked deconstructor's output), and the user's inventory **only while the user has the
  fabricator selected**. So the bot puts the empty item and the ingredients into the input container itself (public
  inventory calls), then starts it. It locks input and output while running, and sets `State`, which the server syncs.
- When done: the item spawns in the output container, the user gains skill, and `amountRemaining` decides whether to
  repeat; it's 0 unless set by the UI, so one start makes one item.
- Time and quality depend on the user's skill (`GetRequiredTime`, `FabricationDegreeOfSuccess`); a low-skill bot is slower,
  as a player is. The fabricator needs power.

### 2.3 Where empties are

- Restock (Load Items) takes empty ammo boxes out of loaders and puts them into storage; welding and incendium fuel tanks
  run empty inside welding tools and plasma cutters, or are stored empty.
- Bots take empties lying in the sub's storage or on the floor, and empty tanks inside **stored** tools (not held by
  anyone). Never from turret loaders (Restock's job) or from someone's hands. A tank taken from a tool goes back into
  it once refilled (R7).
- **Ingredients other features want too:** ethanol is also used by Clean Stains (its idle cleaning keeps a reserve),
  vanilla's autonomous *Refuel items* (ethanol generators) and medicine. The order uses what it needs, because a player
  asked; when it's the last ethanol aboard, the bot says so before using it.

---

## 3. What vanilla lacks, and what we build

| Gap | Ours |
|---|---|
| No bot uses a fabricator | `AIObjectiveRecycle` loads the fabricator and starts it (R1) |
| Empties pile up in storage | Collected and refilled, per the order's option |
| Refilled items stay in the fabricator | Carried into storage, where Restock finds them |

---

## 4. Design

### 4.1 Code layout

```text
SharedSource/
├── Core/Fabrication/                # shared with a later Fabricate order (R8)
│   ├── FabricatorAccess.cs          # the one private call (R1), looked up once, reports if missing
│   ├── Recipes.cs                   # recipe lookup, ingredient availability
│   └── AIObjectiveFabricate.cs      # one job: gather into the input, start, wait, store the output
└── Orders/Recycle/
    ├── RecycleOrder.cs              # identifiers, options
    ├── RefillRecipes.cs             # which recipes are refills, per empty item and option
    ├── AIObjectiveRecycle.cs        # the order: find empties, run fabrication jobs, put tanks back into tools
    ├── RecycleTrace.cs              # the trace switched by bloat_crewexpanded_recycletrace
    └── RecycleDebugCommands.cs      # cheat-only test commands
```

### 4.2 The order

One job at a time per bot:

1. **Store the output** of a fabricator the bot may use, if it holds anything (claims per item, as in Deconstruct 4.2).
2. **Pick a job:** an empty item the option covers (2.3), with a refill recipe (R3 for ammo) whose other ingredients are
   aboard, and a usable fabricator (powered, not running, input and output with room, not in use by a player or another
   bot). Claim the empty item, the ingredients and the fabricator.
3. **Gather:** bring the empty item and each ingredient to the fabricator and put them into its input (take out what a
   player left there first, to storage). Ingredients are taken from storage, emptiest/most common first, never from
   someone's hands or turret loaders.
4. **Start** (R1) and wait near the fabricator; then put the refilled item back into the tool it came from (R7), or
   store it.
5. **Nothing to do:** say why once (no empties, missing ingredients with their names, no fabricator, no power) and wait.

### 4.3 Safety

- Never start a recipe the bot can't finish: ingredients all in the input, output has room, fabricator powered.
- Never block a player: skip a fabricator someone has selected; stop if a player selects it mid-job.
- Dismissed mid-job: what the bot carries goes to the shared put-away; what's in the input stays (players can use it).

---

## 5. Milestones and acceptance tests

Tested in singleplayer and on a dedicated server. Version: the next minor release after the features before it.

**R1 — Fuel tanks**
- ☑ *Fuel tanks*: an empty welding fuel tank and ethanol in storage; the bot refills it and stores the full tank (`recycle_toolfuel_refills_tank`, reactor power).
- ☑ A low-skill bot also manages, slower (`recycle_low_skill_slower`).
- ☑ Missing ethanol: the bot says what's missing and waits (`recycle_missing_ingredient_waits`).
- ☑ A player using the fabricator: the bot waits (`recycle_waits_for_player`; a crew member with the screen open stands in for the player). Mid-job too: the bot neither loads nor starts it until they leave (`recycle_waits_for_player_mid_job`).
- ☑ An empty tank in a stored welding tool: refilled and back in the same tool (`recycle_tank_back_into_tool`).
- ☑ The private call missing (simulated): a clear message, no errors (`recycle_unsupported_says_so`).

**R2 — Ammo and the rest**
- ☑ *Ammo*: an empty coilgun box becomes a coilgun box; the same for another box type (`recycle_ammo_refills_boxes_only`, chaingun).
- ☑ *All*: oxygenite tanks and fuel rods too (`recycle_all_refills_tank_and_rod`); *Ammo* never touches them (`recycle_ammo_refills_boxes_only`).
- ☑ Two bots, two fabricators: no item or fabricator used twice (`recycle_two_bots_two_fabricators`).
- ☑ Pulled away mid-job (vanilla resets the order objective when it is selected again): what the bot held is put away and the job redone (`recycle_interrupted_while_carrying`); a refilled item left in the output is collected (`recycle_interrupted_while_running`, plan 4.2 step 1).
- ◐ Dismissal mid-job ☑ (`recycle_dismiss_mid_job`). Open: a dedicated server with two clients (a headless test server has none) and a hand check in singleplayer. Unload is covered only by the shared cleanup (the order is in `Plugin.OrderIdentifiers`), not by a Recycle scenario.

**Test helpers (cheat-only):** `bloat_crewexpanded_refills` (refill recipes the sub could run now, and what's missing for
the others) and a trace like the mining one (`bloat_crewexpanded_recycletrace`). Also added: `bloat_crewexpanded_fabricatoraccess`
(simulates the missing private call), `bloat_crewexpanded_fabricate` (starts a recipe directly) and `bloat_crewexpanded_puppet`
(opens or closes an item's screen for a character, sets a skill, dismisses one of its orders and keeps the others). All scenarios run at `--time-scale 16`.

---

## 6. Open questions

| # | Question | How we find out |
|---|---|---|
| RQ1 | ~~Do bots need to "select" the fabricator for anything else (e.g. skill gain only for a selecting user)?~~ | **Answered (2026-12-08, from the source):** no. `Fabricate` grants skill to any non-null `user` with `Info`; selection only decides whether the user's own inventory counts as available ingredients (`RefreshAvailableIngredients`). The bot puts everything into the input, so it never selects the fabricator |
| RQ2 | ~~Should empty tanks inside stored tools be swapped for full ones afterwards?~~ | **Answered (2026-12-07):** the refilled tank goes back into its tool (R7) |
| RQ3 | ~~Final option names and grouping (R2)~~ | **Answered (2026-12-08, user):** *Ammo* / *Tool fuel* / *All* (identifiers `ammo`, `toolfuel`, `all`). *Ammo* is all ammunition, handheld magazines included; *Tool fuel* the welding and incendium fuel tanks; *All* adds oxygenite tanks and fuel rods. Using the last of an ingredient aboard: the bot says so, then uses it (as 2.3) |

---

## 7. Findings (implementation, 2026-12-08)

- **The refill rule needs the target too.** "A required item with `MaxCondition` ≤ 0.1 and `UseCondition` false" also
  matches recipes that turn an empty item into something else: `depletedfuel` (engineer talent) takes an empty fuel rod
  plus steel. A refill recipe is one whose empty requirement matches the recipe's **own target** (`ItemPrefabs` contains
  `TargetItem`). The same check gives R3: an empty coilgun box only takes the coilgun box recipe, though that recipe
  accepts any `ammobox`. `RefillRecipes` builds the index from `ItemPrefab.FabricationRecipes`, so modded refills count.
- **Grouping by category (RQ3).** *Ammo*: category `Weapon` or a tag ending in `ammo` (defense bot ammo declares
  `category="Weapons,Machine"`, which the game doesn't parse, so it reads as `Misc`; its tag `defensebotammo` catches it).
  *Tool fuel*: categories `Fuel` and `Equipment` (welding and incendium fuel tanks; oxygenite tanks are `Diving`, fuel
  rods aren't equipment). Everything else only under *All*. `bloat_crewexpanded_refills` prints category, tags and the
  option for every refill recipe.
- **Ingredients need full condition.** `RequiredItem.MinCondition` defaults to 1.0, so a part-used ethanol bottle (from
  Clean Stains) doesn't count. Every candidate is checked with `MatchesItem` and `IsConditionSuitable`; one item never
  serves two requirements.
- **`StartFabricating` (R1).** Looked up once with `AccessTools.Method(typeof(Fabricator), "StartFabricating",
  [FabricationRecipe, Character, bool])` (`Core/Fabrication/FabricatorAccess.cs`). It returns silently when the output
  has no room and never checks the ingredients itself; the fabricator cancels on its next update instead. So the job
  checks the output before the start and treats "stopped without output" as a failure (the empty item is then left
  alone for 30 s). It's never called on a client or on a running fabricator (vanilla's `ServerEventRead` makes that
  check, not `StartFabricating`). Only recipes the fabricator itself holds are passed (same `SuitableFabricatorIdentifiers`
  filter, `MissingRequiredRecipe`, no money, no traitor recipes), because clients look the synced recipe hash up in
  their own table. A missing method or an exception switches the call off for the session with one console message;
  the order then says it can't work the fabricator.
- **One start, one item.** `amountRemaining` is 0 unless a player set an amount in the UI. A fabricator a player left
  mid-series (cancelled with `amountRemaining` > 0) could repeat once if the input still held a second set of
  ingredients; the bot only ever loads one set, so this needs a player's leftovers and is left as it is.
- **The output is a new item.** The refilled item is spawned into the output (spawn-queued, so a moment after
  `IsActive` drops) and the empty one removed; the job finds it by comparing the output with a snapshot taken at the
  start. The game reuses entity ids, so the refilled item often has the empty one's id: scenarios check prefab,
  container and condition, never the id.
- **Power.** An idle fabricator draws nothing; `HasPower` reads the grid's voltage, which the scenarios get from the
  vanilla `power` cheat (the reactor at full power). Only the two-fabricator scenario sets `PowerConsumption` to 0,
  because its spawned second fabricator isn't wired.
- **One trip.** The bot picks up every ingredient first (free pockets, then free hands, never putting down what it
  holds), then loads the input at once; only with no free pocket or hand does it carry one item at a time.

- **A stand-in for a player at the fabricator.** A headless server has no players. A crew bot with the fabricator's
  screen open (`Character.SelectedItem`) is the same to the order, but vanilla's AI closes the screen whenever the bot
  walks (`AIObjectiveGoTo`) or idles (`AIObjectiveIdle`), which made the first version of `recycle_waits_for_player`
  flaky (passed alone, failed in the suite). `bloat_crewexpanded_puppet ... select` therefore switches the character's
  AI off (`AIController.Enabled`) until `deselect`.
- **Vanilla resets an order objective whenever it is selected again** (`AIObjective.OnSelected` calls `Reset`, which
  clears the subobjectives): after a fire, a leak or a higher order, the job is gone. `AIObjectiveRecycle.Reset` first
  moves what the job held into the order's own list, which is put away before the next job, and stops the job's claims.
  A fabricator left running finishes on its own; its refilled item is then collected by plan step 4.2.1, which takes
  refilled items the option covers out of idle fabricators nobody else uses or claims (other output stays where it is).
  Known gap: after an interruption, a tank that came from a tool goes to storage, not back into the tool (R7 only holds
  within one uninterrupted job).
- **A screen opened mid-job.** The bot waits at the fabricator before it puts anything into the input, not only before
  the start (4.3), and goes on once the screen is closed. A fabricator that is *running* something else is still only
  waited for after loading (a player's leftovers in the input are moved out first, so nothing mixes).
- **Input capacity.** A recipe fits when the input has a slot per *requirement* (as `Fabricator` checks it), since
  several items of one kind stack; counting single items refused the 6-item flak cannon boxes on a 5-slot input.
- **"The last X aboard" with two bots.** An ingredient another bot has claimed doesn't count as aboard, so two bots
  refilling at once can both say they use the last ethanol. Only the wording is off; left as it is.
