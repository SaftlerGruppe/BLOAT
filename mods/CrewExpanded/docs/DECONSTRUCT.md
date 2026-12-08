# CrewExpanded — Deconstruct Plan

Status: **X1 and X3 done on a dedicated server 2026-12-07** (singleplayer and X2 outposts still open). Fourth feature of CrewExpanded, after Restock Equipment ([PLAN.md](PLAN.md)), Mine Nearby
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
| X4 | Idle deconstructing | **None, as in vanilla** (2026-12-07, see the note below). Vanilla bots only deconstruct on order. **Since 1.8.0** an optional idle mode for the marked items, off by default (2026-12-08, [SETTINGS.md](SETTINGS.md#idle-modes)) |
| X5 | Reused logic | Vanilla's way of feeding the deconstructor (`AIObjectiveMoveItem` into `Deconstructor.InputContainer`, `SetActive`), Restock's `AIObjectiveDeliver` and `Destinations` for the output |
| X6 | Carrying | **Several items per trip, both ways** (asked by the user, option A decided 2026-12-07): a **load** of marked items is what one deconstructor's input takes now (3 slots, a stack takes one) and what its output can take the yield of (rule 3); the bot picks it all up, feeds it in one go and starts the machine. The output is collected once the deconstructor is done (earlier only to keep it from spilling) and carried off in one go. Both use the bot's free pockets, then free hands; what the bot already holds stays where it is |

**Note on X6:** the rejected option B was to fill every pocket and hand with marked items, wait at the
deconstructor and top it up as slots free. Fewer walks to the marked items, but the bot's pockets stay full while it
waits, so it can't take the output meanwhile: the output would pile up and spill, against rules 3 and 5. With A the
input is the limit, and the bot carries away the output of one load while the next can already be gathered.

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

- Input 3 slots, output 5 slots. A stackable item stacks in an input slot. A regular deconstructor works through its
  input one item at a time (the last slot first) and stays active until the input is empty (`Update`, `MoveInputQueue`).
  Output is spawned into the output container (combining stacks), then pushed into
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
├── DeconstructDebugCommands.cs      # cheat-only test commands
└── DeconstructTrace.cs              # the decision trace (bloat_crewexpanded_deconstructtrace)
```

### 4.2 The order

`AIObjectiveDeconstruct` replaces `AIObjectiveDeconstructItems` for the `deconstructitems` order. Each update it picks
one step, in this order:

0. **Finish the load** under way (X6): pick up the marked items still missing, walk to the deconstructor, put in all
   that fits and start it. Items that don't fit (a player filled a slot meanwhile) stay in hand for the next load.
1. **Empty the output** of a deconstructor the bot may use (own sub or friendly connected outpost) when it holds
   anything that isn't being worked on by another bot (claims per item): take as much as free pockets and hands hold,
   then deliver each item with `AIObjectiveDeliver` to `Destinations.FindStorage`. A running deconstructor is emptied
   only when its output couldn't take the rest of its input; otherwise the bot waits for the whole output (X6).
   **A deconstructor linked to a fabricator** (2.2) keeps its output: bots only take items out when the output can't
   take what the next deconstruction yields (so nothing spills), and then only as much as needed, the least useful
   for fabrication first (most of a stack the fabricator has plenty of).
2. **Plan a load (X6):** the nearest marked item that's a valid target (vanilla's rules, 2.1; those the bot already
   holds first) and the nearest deconstructor with an empty input slot that no other bot is loading. Then more marked
   items, each time the nearest to the last one, as long as the input has the slots and the output can take the yield
   (rule 3). All of them are claimed. How much the bot can carry is found out while picking them up: when pockets and
   hands are full, it goes with what it has. With not even one free pocket or hand, it falls back to vanilla's one
   item at a time (`AIObjectiveMoveItem`). At an outpost, set `RelocateOutputToMainSub` as vanilla does.
3. **Wait for the output** while a deconstructor the bot started is still running and nothing else is to be done: stay
   near it (so the next item is collected as soon as it appears) rather than ending the order.
4. **Nothing left** (no marked items, no output, nothing running): say so once, as vanilla's order does when it runs out,
   and idle.

Output in a deconstructor linked to a container is already moved by vanilla; bots only collect what's left in the
output slots. Items on the floor next to a deconstructor (spilled before the order was given) are not picked up: that's
vanilla's *Cleanup Items*.

### 4.3 Dismissal and unloading

- Dismissed: everything the bot carries for the order (collected output, the marked items of a load) goes to the
  shared put-away (Core `OrderWatcher`, from Clean Stains 4.4). Marked items stay marked for the next order.
- Round end and `Dispose`: claims and the watcher cleared, objectives removed (`ObjectiveTracker`). On `Dispose` the
  Deconstruct orders are removed from bots too, like Load Items (the order's objective is ours). Given again without
  the mod, vanilla's own objective runs it; a saved campaign with the order loads as in vanilla, since the order is
  vanilla's.

---

## 5. Rules

1. **Never into an outpost's storage**, and never anything that would count as stolen.
2. **One bot per output item and per input item** (claims), and **one bot loading a deconstructor at a time**: its
   load may take the whole input (X6).
3. **Output before input**: a deconstructor never gets fed while its output can't take more.
4. **Never the research station** or other deconstructors vanilla bots don't use.
5. **Never starve a linked fabricator**: the output of a deconstructor linked to a fabricator stays, except to prevent
   spilling (4.2).

---

## 6. Milestones and acceptance tests

Tested in singleplayer and on a dedicated server, like the other features. Version: the next minor release after the
features before it.

**X1 — Takeover and output**
- ☑ The *Deconstruct* button runs our order; marked items are deconstructed as before. *(dedicated server: `deconstruct_output_to_storage.json`)*
- ☑ The output ends up in storage in the sub; the output slots are empty when the bot is done. *(dedicated server: `deconstruct_output_to_storage.json`)*
- ☑ More than five outputs in a row: nothing is dropped on the floor. *(dedicated server: `deconstruct_no_spill.json`)*
- ☑ A deconstructor linked to a cabinet: vanilla fills the cabinet, the bot only takes what's left. *(dedicated server: `deconstruct_linked_container.json`)*
- ☑ A deconstructor linked to the fabricator: the output stays (the fabricator can use it) until it would spill; then
  only enough is stored to make room. *(dedicated server: `deconstruct_linked_fabricator.json`)*
- ☑ Two ordered bots: no item handled twice, no collisions at the deconstructor. *(dedicated server: `deconstruct_two_bots.json`)*

**X2 — Outposts and hardening**
- ☐ Docked at an outpost with a deconstructor: the bot deconstructs there and carries the output into the sub; nothing is
  put into the outpost's storage. *Not automated: outside the campaign an outpost is only its docking module, without a
  deconstructor. Tried in a mission round, docked with the `teleportsub endoutpost` cheat and a deconstructor placed in
  the outpost with `bloat_crewexpanded_spawnfixture`: the bot finds it, marks it as an outpost's and picks up the ore,
  but can't get through that cheat-made dock (the same "Can't reach" a vanilla bot gets). Open for a test in the real
  game, at an outpost with an engineering module.*
- ☐ Leaving the outpost mid-job: what's left arrives through vanilla relocation. *(in game: needs a real outpost, as above)*
- ☑ Dismissal mid-carry: the item goes to storage (shared put-away). *(dedicated server: `deconstruct_dismiss_puts_output_away.json`)*
- ☐ Dedicated server with two clients: bots carry loads and output for everyone, no errors. *(in game: BaroRemote has
  no clients. Round end and plugin reload mid-job are covered: `deconstruct_round_end_reload.json`, dedicated server)*
- ☐ Singleplayer: the same behaviour as on the dedicated server. *(in game: every scenario so far ran on a dedicated
  server)*

**X3 — Several items per trip (X6)**
- ☑ Three marked items arrive in one trip and go into the input together; the whole output goes to storage in one
  trip. *(dedicated server: `deconstruct_load_one_trip.json`)*
- ☑ Pockets full: the bot carries in its free hands and keeps everything it held. *(dedicated server:
  `deconstruct_load_full_pockets.json`)*
- ☑ Dismissed while carrying a load: every marked item goes back into storage, none into the deconstructor, none left
  with the bot. *(dedicated server: `deconstruct_load_dismissed.json`)*

**Test helpers (cheat-only):** `bloat_crewexpanded_deconstructors` (each usable deconstructor, its input, output and
who's working on it) and a trace like the mining one.

---

## 7. Open questions

| # | Question | How we find out |
|---|---|---|
| XQ1 | Does waiting near a running deconstructor keep a bot from more useful vanilla work (it's an order, so it's what the player asked for)? | X1 playtesting |
| XQ2 | Are outpost deconstructors reachable for bots through the docking port in every outpost layout? | X2 test at a few outposts |
| XQ3 | Should idle bots empty a full output on their own (no deconstructing, just storing)? | Decide after X1 |
