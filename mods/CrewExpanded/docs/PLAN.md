# CrewExpanded — Development Plan

Status: **M0 and M1 done** (M1 tested in singleplayer; the two-bot and multiplayer checks are repeated in M4) · Written 2026-12-06 · Target game version **1.15.34.1**

This plan covers the first milestone order, **Restock Equipment**, and the minimal Core it needs.
**Mine Nearby** is only sketched (section 10) and gets its own plan later.

Sources used: the game source (`FakeFishGames/Barotrauma`, `master` at d0f6921, 2026-12-04, which matches
1.15.34.1), the installed game's `Content/` XML, and the official docs (`Regalis11/BaroModDoc`, `docs/Plugins/`).
Paths below are relative to `Barotrauma/BarotraumaShared/SharedSource/` unless stated otherwise.

---

## 1. Decisions

| # | Decision | Choice |
|---|---|---|
| D1 | Play modes | Singleplayer **and** multiplayer from the first release |
| D2 | First order | Restock Equipment |
| D3 | Relation to vanilla "Load Items" | **New order** that reuses vanilla's objectives; vanilla `loaditems` stays untouched |
| D4 | Autonomous restocking | **On by default**, can be turned off in the mod settings |
| D5 | Plan location | This file, versioned with the code |
| D6 | Which jobs restock autonomously by default | **Assistants, falling back to any idle bot** when no assistant is available (section 4.4) |

---

## 2. Facts

### 2.1 Checked directly in the source or game files

**Plugin API**
- Order → bot behaviour has an official extension point: `IAIObjectiveRegistrar.RegisterObjectiveFactory(IOrderObjectiveFactory)`.
  The factory gets `(AIObjectiveManager, Order, Character, float priorityModifier)` and returns an `AIObjective` or `null`.
  Factories are asked **before** the vanilla `switch` in `AIObjectiveManager.CreateObjective` (`Characters/AI/Objectives/AIObjectiveManager.cs` ~line 490).
- Plugin settings are loaded **after** `OnContentLoaded()` (`ContentManagement/ContentFile/PluginInfoFile.cs` `FinalizeLoad`),
  so `OnContentLoaded` must not read setting values.
- Settings have **no change event**: `BaseSetting<T>.Value` is a plain property (`Plugins/Services/Implementation/SettingsService/SettingTypes/BaseSetting.cs`).
  Code that depends on a setting has to read it when it needs it.

**Orders**
- Orders are defined in an `<Orders>` content file (vanilla: `<Orders file="Content/Orders.xml" />` in `Content/ContentPackages/Vanilla.xml`).
- Display text comes **only** from text files: `OrderName.<id>`, `OrderNameContextual.<id>` and `OrderOptions.<id>`
  (comma-separated, one per option). The `name` / `optionnames` attributes are ignored (`Characters/AI/Order.cs` lines 174, 241).
- `category` must be one of `Emergency`, `Movement`, `Power`, `Maintenance`, `Operate` (enum `OrderCategory`, `Order.cs` line 11).
- `<OptionSprites>` are matched to options **by position**; options past the last sprite get none (`Order.cs` lines 249-263).
- The server **rejects hidden orders issued by clients** (`BarotraumaServer/ServerSource/Networking/ChatMessage.cs` line 54), so our order must not be `hidden`.

**Vanilla classes we reuse** (all `public`, so no publicized assemblies are needed)
- `AIObjectiveLoop<T>`: abstract members `GetList`, `IsValidTarget`, `ObjectiveConstructor`, `OnObjectiveCompleted`, `GetTargetPriority`.
- `AIObjectiveLoadItem(Item container, ImmutableArray<Identifier> targetTags, AIObjectiveLoadItems.ItemCondition, Identifier option, Character, AIObjectiveManager, float)`.
- `AIObjectiveContainItem`, `AIObjectiveMoveItem`: public constructors.
- `AIObjectiveManager.AddObjective`, `GetObjective<T>`, `GetActiveObjectives<T>`: public.

**How vanilla `AIObjectiveLoadItem` behaves** (`AIObjectiveLoadItem.cs`, `AIObjectiveLoadItems.cs`)
- Conditions are fixed: `Empty` means condition ≤ 0.1, `Full` means full condition (`ItemMatchesTargetCondition`).
- For chargers and refillers (`Full`), **any non-full** cell or tank is a valid item to load. So vanilla already tops those up.
  For ammo (`Empty`), only empty ammo is replaced.
- It works without an `AIObjectiveLoadItems` parent, with one difference: it only fetches diving gear for flooded paths
  when the bot has a vanilla Load Items order (`AllowToFindDivingGear = objectiveManager.HasOrder<AIObjectiveLoadItems>()`, line 284).
- Neither it nor `AIObjectiveLoop` keeps two bots from picking the same target. We have to do that ourselves.

**Autonomous objectives**
- `AIObjectiveManager.CreateAutonomousObjectives()` **clears all objectives** and rebuilds them from `JobPrefab.AutonomousObjectives`.
  It runs often: when the manager is created, after orders end, during idle retries, and when a bot is incapacitated.
  An objective added once from a hook is therefore wiped on the next rebuild.
- `JobPrefab.AutonomousObjectives` is a `public readonly List<AutonomousObjective>`. The list itself can be modified.
  `AutonomousObjective` has a public `XElement` constructor (`Characters/Jobs/JobPrefab.cs` lines 11-40, 165).

**Multiplayer**
- Bot AI only runs for characters that aren't remotely controlled (`AICharacter.cs` line 126). On clients every other character is remote, so bot AI runs on the server.

### 2.2 From the research reports, not re-checked line by line

These come from two research passes over the same sources. Treat them as very likely, and confirm them in M0.
- Factories are deregistered automatically on unload; unload order is `Dispose()` → hooks and registrations cleared → load context unloaded (`Plugins/Loader/PluginLoader.cs` 271-309).
- Other services: `ISettingsService` (sync modes incl. `ServerAuthority`; the game builds a per-mod settings UI),
  `ISimpleHookService` (round start/end, per-frame update, character created), `IDebugConsole`, `IHarmonyProvider` (patches removed on unload).
- Every non-hidden order with a category shows up in the command wheel (`CrewManager.CreateOrderNodes`, client).
- Orders are sent by identifier plus option index, so the order XML must exist on clients and server.
- Clients also call `CreateObjective` when an order is set, so the factory must be registered on both sides (shared code).
- Clients cannot download plugins from a server. Every player must subscribe on the Workshop.
- Client and server packages are matched by a hash over the XML files and `modversion`, **but not the DLL bytes**.
  So `modversion` must be bumped on every DLL change.

---

## 3. Vanilla baseline and the gaps we fill

Vanilla `loaditems` (options `batterycells`, `oxygentanks`, `turretammo`; job: assistant; not autonomous):
- **Battery cells / oxygen tanks:** bots carry any *non-full* cell or tank into chargers and refillers (`batterycellrecharger`,
  `oxygentankrefiller` container tags) and take full ones out.
- **Turret ammo:** bots replace *empty* ammo in loaders (`turretammosource`, `depthchargeammosource`).
- Removed items are stored where they belong (new in 1.15.34.1).

What Restock Equipment adds:

| Gap | What the bot does | Targets | Supply | "Needs restock" when |
|---|---|---|---|---|
| G1 Stored diving gear | Put a fuller oxygen tank into suits and masks stored in lockers/cabinets; take the old tank to a refiller | Diving suits and masks **not worn or carried by anyone** | Oxygen tanks in the own sub, not in a character's inventory, above the threshold | Tank missing, or below the threshold |
| G2 Devices | Swap low battery cells in stored devices and tools for charged ones | Items with a battery cell slot, **not carried by anyone** | Charged cells in the own sub, not in a character's inventory | Cell missing, or below the threshold |
| G3 Top-ups | Swap stored gear and devices before they run fully empty | G1 and G2 only. Vanilla categories keep vanilla's rules (chargers already take any non-full item; ammo is replaced when empty) | — | Below the `RestockThreshold` setting |
| G4 "All" | One order that covers every category | — | — | — |
| G5 Autonomous | Idle bots restock on their own (D4) | — | — | — |

Tags for suits, masks and devices are not confirmed yet (section 9, Q3).

---

## 4. Design

### 4.1 Content (XML)

- **Order** `bloat_crewexpanded_restock` in `Content/Orders/Orders.xml`
  - `category="maintenance"`, `appropriatejobs="assistant"` (any bot can still be ordered manually), `ignoreatoutpost="true"`, **not** hidden.
  - `options="all,oxygen,batteries,ammo"`.
  - Icons: reuse the vanilla Load Items sprites (`Content/UI/CommandUIBackground.png`) at first; custom art later.
    Option sprites match options by position, so list four: the main Load Items sprite for `all`, then the oxygen,
    battery and ammo sprites.
- **Texts** in `Content/Texts/English.xml`: `OrderName.`, `OrderNameContextual.` and `OrderOptions.bloat_crewexpanded_restock`,
  plus the setting labels and any bot chat lines.
- `filelist.xml` gains `<Orders file="%ModDir%/Content/Orders/Orders.xml" />` and `<Text file="%ModDir%/Content/Texts/English.xml" />`.

### 4.2 Code layout

```text
SharedProject/SharedSource/
├── Plugin.cs                      # Init / OnContentLoaded / Dispose; wires Core and orders together
├── Core/                          # Only what Restock needs; grows with later orders
│   ├── Services.cs                # Static access to the plugin services
│   ├── ModSettings.cs             # Setting definitions (ISettingsService, ServerAuthority)
│   ├── OrderObjectiveFactory.cs   # One IOrderObjectiveFactory; maps our order identifiers to objective constructors
│   ├── AutonomousObjectives.cs    # Adds/removes our entries in JobPrefab.AutonomousObjectives (section 4.4)
│   ├── ItemQueries.cs             # "Items in the own sub, not held by a character", condition checks
│   └── TargetReservations.cs      # Keeps two bots from targeting the same item (section 5)
└── Orders/
    └── Restock/
        ├── RestockOrder.cs        # Identifier and option constants
        ├── AIObjectiveRestock.cs  # AIObjectiveLoop<Item> over all targets for the chosen option
        └── RestockTargets.cs      # Target finding for vanilla categories and gaps G1-G3
```

There is no client- or server-only code in milestone 1. Everything is shared, so it runs in singleplayer and on the server.

### 4.3 Objective tree

```text
AIObjectiveRestock (AIObjectiveLoop<Item>, option = all | oxygen | batteries | ammo)
├── vanilla category targets → vanilla AIObjectiveLoadItem   (chargers, refillers, ammo loaders)
├── G1 stored diving gear    → AIObjectiveContainItem (fuller tank in), AIObjectiveMoveItem (old tank to a refiller)
└── G2 devices               → AIObjectiveContainItem (charged cell in), AIObjectiveMoveItem (old cell to a charger)
```

- **One loop over all targets**, not several vanilla `AIObjectiveLoadItems` loops side by side. Vanilla loops never
  complete and each sorts its own targets; one loop of our own gives a single priority order and simpler unload handling.
- The vanilla category targets reuse vanilla's per-target `AIObjectiveLoadItem`, so those behave like Load Items.
  One known difference: without a vanilla Load Items order, it won't fetch diving gear to cross flooded rooms (Q9).
- `GetTargetPriority` ranks: empty before low, oxygen before batteries before ammo while the sub is in danger (to be tuned).

### 4.4 Autonomous restocking (D4)

**Recommended: append to `JobPrefab.AutonomousObjectives`.**
`AutonomousObjectives.cs` adds an `AutonomousObjective` (order `bloat_crewexpanded_restock`, option `all`, low
`prioritymodifier`, `ignoreatoutpost`) to **every** job prefab. Who actually restocks is decided at run time (D6):
- **Preferred jobs** (`AutonomousJobs`, default `assistant`) always restock when idle.
- **Any other bot** restocks only while no bot with a preferred job is available: alive, conscious, on our team and
  aboard the sub. Otherwise its objective keeps priority 0.
- This check runs inside `AIObjectiveRestock`, so the fallback switches on and off by itself when the assistant dies,
  is incapacitated or leaves, without rebuilding anything.
- **When:** at round start (settings are loaded by then; they aren't yet in `OnContentLoaded`), and again whenever a
  throttled check (every few seconds, via the post-update hook) sees `AutonomousEnabled` changed.
  Settings have no change event, so this check is how a toggle takes effect without a restart.
- **Bookkeeping:** it remembers the exact `JobPrefab` instances and entries it added, and removes exactly those
  when the setting is turned off and in `Dispose()`, even if another mod has replaced job prefabs in the meantime.
- **Stopping running bots:** removing the entry only affects the next rebuild, and our loop never completes on its own.
  So `AIObjectiveRestock` checks the setting itself: when it was created autonomously (not from an explicit order)
  and `AutonomousEnabled` is off, its priority drops to 0 and it abandons.

This needs no Harmony and no Jobs.xml override, so it doesn't clash with other mods that change jobs.
Vanilla picks the change up on the bot's next `CreateAutonomousObjectives()` rebuild.

**Plan B if that turns out unreliable (Q1):** a Harmony postfix on `AIObjectiveManager.CreateAutonomousObjectives` that
adds our objective. Harmony is officially supported and unpatched on unload.

**Rejected:** a Jobs.xml override. It replaces vanilla job prefabs (clashes with other mods), can't be toggled at runtime,
and throws if the order prefab is missing.

### 4.5 Settings (`ISettingsService`, `ServerAuthority`)

| Setting | Type | Default | Purpose |
|---|---|---|---|
| `AutonomousEnabled` | bool | `true` | D4 |
| `AutonomousJobs` | string | `assistant` | Preferred jobs (comma-separated) that restock when idle; other bots only step in when none of these is available |
| `AutonomousFallback` | bool | `true` | D6: let any idle bot restock when no preferred-job bot is available |
| `RestockThreshold` | float | `0.25` | G3: items below this fraction count as needing a restock |
| `RestockStoredDivingGear` | bool | `true` | G1 on/off |
| `RestockDevices` | bool | `true` | G2 on/off |

In multiplayer the server's values apply. The game generates the settings UI.

**Why the fallback (D6):** vanilla aims Load Items at assistants, but with assistants only, crews without one would get
no autonomous restocking at all, which undercuts "on by default".

### 4.6 Multiplayer

- No custom networking and no Harmony in milestone 1. Vanilla already syncs orders, item moves and bot actions.
- The factory is registered in shared code, so clients don't log "Failed to create an objective for the order".
- `PluginInfo.xml` keeps `notsyncedinmultiplayer="false"`: the server requires the mod, and clients must have it installed.

---

## 5. Behaviour rules

1. **Priority:** below emergencies (fires, leaks, combat, safety) and below any explicit order. The autonomous version runs only
   when the bot would otherwise idle.
2. **Own sub only:** targets and supply must be in the player sub (and subs docked to it). Never take from outposts or wrecks:
   that counts as theft in vanilla.
3. **Hands off characters:** never take items from, or put items into, a character's inventory. That includes worn gear and other bots.
4. **No double work:** two bots never target the same item or container at once (`TargetReservations`, short expiry).
   *M1 covers containers only:* two bots can still pick the same spare item to carry; vanilla's item search then makes
   one of them look again. Revisit if it shows up in testing.
5. **No supply, no busywork:** if there is no usable supply, the target is skipped and retried later. No loops of picking up
   and dropping items.
6. **Don't make things worse:** never swap an item for one in worse condition.
7. **Store what is removed:** old tanks and cells go to a refiller or charger if possible, otherwise to a fitting container,
   like vanilla does.

---

## 6. Lifecycle and unloading

- `Init()`: get the services, register the factory, settings, hooks and console commands.
- `OnContentLoaded()`: our order XML is loaded now. Settings are not, so nothing setting-dependent happens here.
- Round start: apply the autonomous entries (section 4.4).
- `Dispose()`: remove the recorded autonomous entries from job prefabs, remove our objectives and orders from all bots
  (otherwise live `AIObjectiveRestock` instances keep referencing the unloaded assembly), and clear the reservations.
  The factory, hooks and Harmony patches are deregistered by the game.
- The game's unload verifier must report the plugin as **fully unloaded** (no leaked references).

---

## 7. Milestones and acceptance tests

Every milestone is tested in singleplayer **and** on a dedicated server (`DedicatedServer` from the game folder) with a client
joining. The server DLL has not been exercised yet, so M0 must prove it.

**M0 — Foundation** (done 2026-12-06: tested in singleplayer, hosted multiplayer and unload)
- Core skeleton, settings, factory, Orders XML and English texts; `AIObjectiveRestock` as a stub that does nothing.
- ✅ The order shows in the command wheel with proper names and options, in SP and as an MP client.
- ✅ Ordering a bot produces no errors on client or server (watch for "Failed to create an objective").
- ✅ The settings appear in the game's mod settings; in MP the server's values apply.
- ✅ Disabling the mod (or leaving the server) logs "successfully unloaded".

**M1 — Vanilla parity through our order**
- Options `oxygen`, `batteries`, `ammo` and `all` via vanilla `AIObjectiveLoadItem` inside our loop.
- ✅ Each option does what Load Items does for its category; `all` covers all three.
- ✅ Two bots with the order never work on the same container.
- ✅ Nothing is taken from outposts.

**M2 — Gap features**
- G1 stored diving gear, G2 devices, G3 thresholds.
- ✅ A suit in a locker with an empty or low tank gets a fuller tank; the old one ends up in a refiller.
- ✅ A stored flashlight or tool with a low cell gets a charged one.
- ✅ Worn suits and carried devices are never touched.
- ✅ With no supply, the bot idles instead of shuffling items.

**M3 — Autonomous restocking**
- ✅ An idle assistant restocks without an order; it drops it at once for emergencies and explicit orders.
- ✅ Turning `AutonomousEnabled` off stops running autonomous restocking within a few seconds, and turning it on restores it, both without a restart.
- ✅ With an assistant aboard, other jobs never restock on their own.
- ✅ Without an available assistant (none in the crew, dead or unconscious), other idle bots restock; when an assistant
  becomes available again, they stop.
- ✅ With `AutonomousFallback` off, only `AutonomousJobs` restock.

**M4 — Hardening and release**
- Full SP campaign round and MP round with two clients; unload/reload by toggling the mod mid-session.
- Performance: target searches are throttled (vanilla loops use a target update timer); no frame spikes on large subs.
- Bump `modversion`, build with `PluginToolbox` into `Publish/`, write the Workshop description (needs all players to subscribe;
  source link; no LuaCs).

**Test helpers (cheat-only console commands, added in M1):**
`bloat_crewexpanded_drain [all|oxygen|batteries|ammo]` empties spare tanks and cells (loose or in storage, not in
refillers, chargers, diving gear or devices) and the ammo in loaders, and `bloat_crewexpanded_targets` lists what every
bot with the order is restocking. They make the scenarios above repeatable.

---

## 8. Release rules (from AGENTS.md and the research)

- Bump `modversion` in `filelist.xml` on **every** release with a changed DLL (the package hash ignores DLL bytes).
- Release builds only, all three platforms, client and server, built with `PluginToolbox` into `Publish/`.
- `gameversion` matches the game version the "Detected Barotrauma version" build message reports.
- Identifiers use the `bloat_crewexpanded_` prefix.

---

## 9. Open questions (to settle during M0/M1)

| # | Question | How we find out |
|---|---|---|
| Q1 | Do job prefabs get reloaded after our `OnContentLoaded` (losing our autonomous entries)? Is re-applying at round start enough? | M3 prototype; else use Plan B (Harmony postfix) |
| Q2 | When the package unloads, how do bots that hold our order (whose prefab is gone) behave? | M0 unload test |
| Q3 | Exact tags for diving suits, masks, oxygen tanks and devices with battery slots | Read `Content/Items` XML |
| Q4 | ~~How vanilla `AIObjectiveLoadItem` picks supply~~ **Answered in M1:** it searches the bot's reachable items for ones the container accepts (`AllowBotRefills`), skipping items held by others, in `DontTakeItems` containers, already in a valid target container, or recently refilled; it prefers items in the right condition and of the same kind as those already inside. | — |
| Q5 | Does `PluginRoundEndedDelegate` fire on MP clients? (Only matters if we use it client-side) | M0 test |
| Q6 | Is `RestockThreshold` = 0.25 a good default, and what about dangerous items (e.g. fulgurium cells)? | M2 playtesting |
| Q7 | Since 1.15.34.1, lockers and tank shelves only refill when linked to an oxygen generator or vent. Does vanilla's target search already skip unlinked ones, or must G1 check that itself? | Read `AIObjectiveLoadItems.IsValidTarget` before M2 |
| Q8 | ~~Who may change the mod settings in multiplayer?~~ **Decided in M0:** the game's default lets no client change `ServerAuthority` settings, so `ModSettings` allows the server itself and clients with the *Manage round* permission (as in the official example). | Confirm in the M0 MP test |
| Q9 | Bots on our order don't fetch diving gear for flooded paths (vanilla only allows it under its own Load Items order). Acceptable, or do we add the diving-gear step ourselves? | M1 test with a flooded room |
| Q10 | Bots standing inside a friendly outpost answer "Negative" and wait (the order has `ignoreatoutpost`, like vanilla's Load Items); bots aboard the docked sub may work. Should restocking before departure work for bots in the outpost too? | M2/M3 playtesting |

---

## 10. Later: Mine Nearby (known blockers only)

Not part of this milestone. What the research found so far:
- **No vanilla bot mines anything.** Minerals are `LevelResource` items attached to level walls and need cutting equipment
  (plasma cutter) aimed at them for about 4 s (`RepairTool.cs` ~line 791). Aiming and firing at the wall is new code.
- **Staying outside:** `AIObjectiveFindSafety` pulls bots outside back in unless an allowed objective is active.
  Options: subclass the public `AIObjectiveExploreOutside` (the check uses `is T`), or a Harmony postfix on `AIObjectiveFindSafety.GetPriority`.
- **Reusable parts:** `AIObjectiveGoTo { AllowGoingOutside = true }` fetches diving gear automatically and handles airlocks;
  `AIObjectiveReturn` brings bots home; `AIObjectiveExploreOutside` already has health checks and a 150 s time limit.
- **Not reusable outside:** `AIObjectiveGetItem` abandons when the bot is not in a sub, so picking up loose minerals outside needs new code.
- Plants (`fiberplant`, `elastinplant`, `aquaticpoppy`, `yeastshroom`, `slimebacteria`) need no tool.
- Open: how `GoTo` reaches a wall point off the waypoint graph.
