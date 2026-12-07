# CrewExpanded — Deconstruct Plan

Status: **Planned 2026-12-07.** Fourth feature of CrewExpanded, after Restock Equipment ([PLAN.md](PLAN.md)), Mine Nearby
([MINE_NEARBY.md](MINE_NEARBY.md)) and Clean Stains ([CLEAN_STAINS.md](CLEAN_STAINS.md)). Target game version **1.15.34.1**.

Vanilla's *Deconstruct* order, taken over like Load Items: bots still put the marked items into a deconstructor, but now
they also **carry the output into storage in the sub**, from the sub's own deconstructor and from an outpost's. Nothing
piles up in the output slots, nothing spills on the floor, and nothing waits at an outpost for the end-of-visit
relocation.

Sources: the game source (`FakeFishGames/Barotrauma`, `master` at d0f6921, matching 1.15.34.1) and the installed game's
`Content/` XML. Paths are relative to `Barotrauma/BarotraumaShared/SharedSource/` unless stated otherwise.

---

## 1. Decisions

| # | Decision | Choice |
|---|---|---|
| X1 | What changes | **The output is carried into storage in both cases** (decided 2026-12-07): from the sub's own deconstructor and from a friendly outpost's |
| X2 | Where the output goes | **The nearest storage with room that suits the item** (decided 2026-12-07), in the players' sub, never an outpost: Restock's `Destinations.FindStorage` with its slot claims |
| X3 | Order | **Take over vanilla's `deconstructitems`** (decided 2026-12-07), as Restock took over `loaditems`: the vanilla button runs our behaviour. *Deconstruct this* and *Don't deconstruct* (which only mark items) stay vanilla |
| X4 | Idle deconstructing | **None, as in vanilla** (2026-12-07, see the note below). Vanilla bots only deconstruct on order |
| X5 | Reused logic | Vanilla's way of feeding the deconstructor (`AIObjectiveMoveItem` into `Deconstructor.InputContainer`, `SetActive`), Restock's `AIObjectiveDeliver` and `Destinations` for the output |

**Note on X4:** the question offered "keep idle deconstructing", based on a wrong premise. Vanilla has no autonomous
deconstruct entry in any job (`Jobs.xml`); the objective only exists while ordered (`AIObjectiveManager.cs` ~line 710).
So "same behaviour" means order only. Idle deconstructing would be a new feature, and easy to add later with
`AutonomousObjectives`, as for Restock and Clean Stains.

---

## 2. Facts

### 2.1 Vanilla's order (`Characters/AI/Objectives/AIObjectiveDeconstructItems.cs`, `AIObjectiveDeconstructItem.cs`)

- `AIObjectiveDeconstructItems` is an `AIObjectiveLoop<Item>` over `Item.DeconstructItems` (items marked with *Deconstruct
  this*), at most 10 targets. Skips items that need another item to deconstruct (unidentified genetic material), items in
  burning rooms or rooms with enemies, and items another bot is deconstructing. Checks once that a usable deconstructor
  exists, else says "no deconstructor" and abandons.
- `AIObjectiveDeconstructItem`: finds the nearest deconstructor on a friendly sub connected to the bot's (outposts
  included), moves the item into its input (`AIObjectiveMoveItem`, `RemoveExistingWhenNecessary`), starts it
  (`SetActive(true, user: character)`) and is **done**. It never looks at the output.
- At an outpost it calls `HandleRelocation` on the input and sets `Deconstructor.RelocateOutputToMainSub`: the output is
  teleported into the main sub when the campaign leaves the outpost (`HumanAIController.HandleRelocation`, `Relocate`).
  Relocation skips items a player-team character holds and items already inside the main sub, so carrying them over
  ourselves is compatible with it, and the flag stays useful as a safety net.

### 2.2 The deconstructor (`Items/Components/Machines/Deconstructor.cs`, `Content/Items/Fabricators/fabricators.xml`)

- Input 3 slots, output 5 slots. Output is spawned into the output container (combining stacks), then pushed into
  **linked containers** if the deconstructor is linked to any (`PutItemsToLinkedContainer`). When the output is full,
  items are **dropped on the floor** (`tryPutInOutputSlots`).
- **Linked to a fabricator:** many subs link the deconstructor to the fabricator. `PutItemsToLinkedContainer` skips
  fabricators on purpose, and the fabricator counts a linked deconstructor's **output** as available ingredients
  (`Fabricator.RefreshAvailableIngredients`). So in that setup the output is meant to stay where it is: it's the
  fabricator's material store.
- Output items inherit `StolenDuringRound`, `AllowStealing`, `SpawnedInNonPlayerOutpostOrSubmarine` from the input, so
  legality carries over. Bots only touch items vanilla lets them (`Item.Illegitimate`, `AIObjectiveCleanupItems.IsValidTarget`).
- The genetic research station is also a `Deconstructor` (tag `geneticresearchstation`); vanilla bots never use it, and
  neither do ours.

### 2.3 The mod

- `Destinations.FindStorage` already excludes outposts (`ItemQueries.IsInUsableSub`), fabricators and deconstructors,
  claims a free slot, and respects container restrictions. `AIObjectiveDeliver` carries an item there and re-plans when
  the slot is gone.
- The order factory takes over a vanilla order the same way as for `loaditems` (`OrderObjectiveFactory`).

---

## 3. What vanilla lacks, and what we build

| Gap | Ours |
|---|---|
| Output stays in the deconstructor, spills when full | Bots empty the output into storage, and do so before feeding more when the output is nearly full |
| Outpost output waits for relocation | Carried into the sub right away; relocation kept as a safety net |
| A dismissed bot leaves output behind | The output still in the deconstructor at dismissal is left for vanilla relocation (outpost) or the next order (sub); what the bot carries goes to the shared put-away (Clean Stains 4.4) |

---

## 4. Design

### 4.1 Code layout

```text
SharedSource/Orders/Deconstruct/
├── DeconstructOrder.cs              # identifiers
├── AIObjectiveDeconstruct.cs        # the order: feed deconstructors, empty their output
├── DeconstructorQueries.cs          # usable deconstructors, output to collect
└── DeconstructDebugCommands.cs      # cheat-only test commands
```

### 4.2 The order

`AIObjectiveDeconstruct` replaces `AIObjectiveDeconstructItems` for the `deconstructitems` order. Each update it picks
one step, in this order:

1. **Empty the output** of a deconstructor the bot may use (own sub or friendly connected outpost) when it holds
   anything that isn't being worked on by another bot (claims per item): deliver each item with `AIObjectiveDeliver` to
   `Destinations.FindStorage`. Output first, so the five slots never fill up and spill.
   **A deconstructor linked to a fabricator** (2.2) keeps its output: bots only take items out when the output can't
   take what the next deconstruction yields (so nothing spills), and then only as much as needed, the least useful
   for fabrication first (most of a stack the fabricator has plenty of).
2. **Feed a deconstructor:** the nearest marked item that's a valid target (vanilla's rules, 2.1), into the nearest
   deconstructor with room, as vanilla does (`AIObjectiveMoveItem`, start it). At an outpost, set
   `RelocateOutputToMainSub` as vanilla does.
3. **Wait for the output** while a deconstructor the bot started is still running and nothing else is to be done: stay
   near it (so the next item is collected as soon as it appears) rather than ending the order.
4. **Nothing left** (no marked items, no output, nothing running): say so once, as vanilla's order does when it runs out,
   and idle.

Output in a deconstructor linked to a container is already moved by vanilla; bots only collect what's left in the
output slots. Items on the floor next to a deconstructor (spilled before the order was given) are not picked up: that's
vanilla's *Cleanup Items*.

### 4.3 Dismissal and unloading

- Dismissed: the item in the bot's hands goes to the shared put-away (Core `OrderWatcher`, from Clean Stains 4.4).
- Round end and `Dispose`: claims and the watcher cleared, objectives removed (`ObjectiveTracker`). The takeover ends with
  the plugin: vanilla's own objective runs the order again, so uninstalling needs nothing (unlike a new order).

---

## 5. Rules

1. **Never into an outpost's storage**, and never anything that would count as stolen.
2. **One bot per output item and per input item** (claims), and never two bots feeding the same input slot.
3. **Output before input**: a deconstructor never gets fed while its output can't take more.
4. **Never the research station** or other deconstructors vanilla bots don't use.
5. **Never starve a linked fabricator**: the output of a deconstructor linked to a fabricator stays, except to prevent
   spilling (4.2).

---

## 6. Milestones and acceptance tests

Tested in singleplayer and on a dedicated server, like the other features. Version: the next minor release after the
features before it.

**X1 — Takeover and output**
- ☐ The *Deconstruct* button runs our order; marked items are deconstructed as before.
- ☐ The output ends up in storage in the sub; the output slots are empty when the bot is done.
- ☐ More than five outputs in a row: nothing is dropped on the floor.
- ☐ A deconstructor linked to a cabinet: vanilla fills the cabinet, the bot only takes what's left.
- ☐ A deconstructor linked to the fabricator: the output stays (the fabricator can use it) until it would spill; then
  only enough is stored to make room.
- ☐ Two ordered bots: no item handled twice, no collisions at the deconstructor.

**X2 — Outposts and hardening**
- ☐ Docked at an outpost with a deconstructor: the bot deconstructs there and carries the output into the sub; nothing is
  put into the outpost's storage.
- ☐ Leaving the outpost mid-job: what's left arrives through vanilla relocation.
- ☐ Dismissal mid-carry: the item goes to storage (shared put-away).
- ☐ Dedicated server with two clients, unload, docs.

**Test helpers (cheat-only):** `bloat_crewexpanded_deconstructors` (each usable deconstructor, its input, output and
who's working on it) and a trace like the mining one.

---

## 7. Open questions

| # | Question | How we find out |
|---|---|---|
| XQ1 | Does waiting near a running deconstructor keep a bot from more useful vanilla work (it's an order, so it's what the player asked for)? | X1 playtesting |
| XQ2 | Are outpost deconstructors reachable for bots through the docking port in every outpost layout? | X2 test at a few outposts |
| XQ3 | Should idle bots empty a full output on their own (no deconstructing, just storing)? | Decide after X1 |
