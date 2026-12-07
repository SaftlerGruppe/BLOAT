# CrewExpanded — Recycle Plan

Status: **Planned 2026-12-07.** Fifth feature of CrewExpanded, after Restock Equipment ([PLAN.md](PLAN.md)), Mine Nearby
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
| R4 | Who starts it | **Order only** (decided 2026-12-07): it uses up materials, so only when a player asks. No idle entry |
| R5 | Order | A **new order**, `bloat_crewexpanded_recycle`, *Recycle*, category Maintenance, options per R2 |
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
  anyone). Never from turret loaders (Restock's job) or from someone's hands.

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
SharedSource/Orders/Recycle/
├── RecycleOrder.cs              # identifiers, options
├── RefillRecipes.cs             # refill recipes per empty item and option, ingredient checks
├── FabricatorAccess.cs          # the one private call (R1), looked up once, reports if missing
├── AIObjectiveRecycle.cs        # the order: pick a job, gather, load, start, store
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
4. **Start** (R1) and wait near the fabricator; then store the refilled item.
5. **Nothing to do:** say why once (no empties, missing ingredients with their names, no fabricator, no power) and wait.

### 4.3 Safety

- Never start a recipe the bot can't finish: ingredients all in the input, output has room, fabricator powered.
- Never block a player: skip a fabricator someone has selected; stop if a player selects it mid-job.
- Dismissed mid-job: what the bot carries goes to the shared put-away; what's in the input stays (players can use it).

---

## 5. Milestones and acceptance tests

Tested in singleplayer and on a dedicated server. Version: the next minor release after the features before it.

**R1 — Fuel tanks**
- ☐ *Fuel tanks*: an empty welding fuel tank and ethanol in storage; the bot refills it and stores the full tank.
- ☐ A low-skill bot also manages, slower.
- ☐ Missing ethanol: the bot says what's missing and waits.
- ☐ A player using the fabricator: the bot waits.
- ☐ The private call missing (simulated): a clear message, no errors.

**R2 — Ammo and the rest**
- ☐ *Ammo*: an empty coilgun box becomes a coilgun box; the same for another box type.
- ☐ *Everything*: oxygenite tanks and fuel rods too; *Ammo* never touches them.
- ☐ Two bots, two fabricators: no item or fabricator used twice.
- ☐ Dismissal mid-job; dedicated server with two clients; unload.

**Test helpers (cheat-only):** `bloat_crewexpanded_refills` (refill recipes the sub could run now, and what's missing for
the others) and a trace like the mining one.

---

## 6. Open questions

| # | Question | How we find out |
|---|---|---|
| RQ1 | Do bots need to "select" the fabricator for anything else (e.g. skill gain only for a selecting user)? | R1 test with the trace and the skill values |
| RQ2 | Should empty tanks inside stored tools be swapped for full ones afterwards (Restock's job, or this order's)? | Decide after R1 |
| RQ3 | Final option names and grouping (R2) | Before R1 |
