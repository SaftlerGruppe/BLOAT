# CrewExpanded — Development Plan

Status: **Reworked 2026-12-06 (D3): Restock takes over vanilla Load Items.** M0 and M1 were done and tested with a separate order; M2 was in testing when the design changed. The takeover, M2 and M3 passed their tests in singleplayer and on a dedicated server with two clients on 2026-12-06, unloading included. Next: the M4 release. · Target game version **1.15.34.1**

This plan covers the first feature, **Restock Equipment** (vanilla's *Load Items* order, taken over and extended), and the
minimal Core it needs.
**Mine Nearby** has its own plan: [MINE_NEARBY.md](MINE_NEARBY.md).

Sources used: the game source (`FakeFishGames/Barotrauma`, `master` at d0f6921, 2026-12-04, which matches
1.15.34.1), the installed game's `Content/` XML, and the official docs (`Regalis11/BaroModDoc`, `docs/Plugins/`).
Paths below are relative to `Barotrauma/BarotraumaShared/SharedSource/` unless stated otherwise.

---

## 1. Decisions

| # | Decision | Choice |
|---|---|---|
| D1 | Play modes | Singleplayer **and** multiplayer from the first release |
| D2 | First order | Restock Equipment |
| D3 | Relation to vanilla "Load Items" | **Take it over** (decided 2026-12-06, replacing "new order that reuses vanilla"): our factory answers vanilla's `loaditems` order, so the vanilla button runs our behaviour. An order override adds the `all` option. No toggle back to vanilla (uninstall instead); clashes with other mods that change Load Items are accepted |
| D7 | How much vanilla bot logic we reuse | Reuse what doesn't collide with our behaviour: walking (`AIObjectiveGoTo`), vanilla's take-item helper (`TakeItem`), ammo loading (`AIObjectiveLoadItem`). Our own step machine decides what to carry where, reserves it and recovers from failures; vanilla's item search, contain and put-away objectives are no longer used for tanks and cells |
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

What Restock Equipment adds (all under the vanilla button):

| Gap | What the bot does | Targets | Supply | "Needs restock" when |
|---|---|---|---|---|
| G1 Stored diving gear | Put a fuller oxygen tank into stored suits and masks; store the old tank | Diving suits and masks (`diving` tag) **not worn or carried by anyone**. Suits in a working diving suit locker refill by themselves (see Q7) and are skipped while their tank is refilling | Oxygen tanks in the own sub, loose or in storage or a refiller (never out of other gear), at least halfway between the threshold and full | Tank missing, or below the threshold and not refilling |
| G2 Devices | Swap low battery cells in stored devices and tools for charged ones | Pickable items with a slot that asks for `mobilebattery`, **not carried by anyone**, not attached; never chargers, containers, `donttakeitems`, traitor items or explosives | Cells in the own sub, loose or in storage or a charger (never out of other devices), at least halfway between the threshold and full | Cell missing, or below the threshold and not charging |
| G3 Top-ups | Swap stored gear and devices before they run fully empty | G1 and G2 only. Vanilla categories keep vanilla's rules (chargers already take any non-full item; ammo is replaced when empty) | — | Below the `RestockThreshold` setting |
| G4 "All" | A fourth option on the vanilla order that covers every category | — | — | — |
| G5 Autonomous | Idle bots restock on their own (D4) | — | — | — |

Tags were checked in M2 (section 9, Q3).

---

## 4. Design

### 4.1 Content (XML)

- **Order override** in `Content/Orders/Orders.xml`: `<Override>` of vanilla's `loaditems` (same attributes as vanilla)
  with a fourth option: `options="batterycells,oxygentanks,turretammo,all"`. `targetitems` is per option (`;`-separated,
  `Order.cs` line 204), so `all` lists every container tag. `all` comes **last** so the first three option indices match
  vanilla (orders are networked as identifier plus option index). Its sprite is vanilla's main Load Items sprite.
- **Option names:** `OrderOptions.loaditems` is one comma-separated text per language, read by position. A language whose
  text has only vanilla's three names throws when the fourth option is shown (`ListDictionary` indexes past the list).
  So `Content/Texts/` has one small file per vanilla language with an `<Override>` of that text (vanilla's three
  names plus "all" in that language). The order's name stays vanilla's.
- **Texts** in `Content/Texts/English.xml`: setting labels and tooltips.
- Old saves: bots that held the removed `bloat_crewexpanded_restock` order log one error on load and drop it
  (`CharacterInfo.cs` ~line 2003); nothing else breaks.

### 4.2 Code layout

```text
SharedProject/SharedSource/
├── Plugin.cs                      # Init / OnContentLoaded / Dispose; wires Core and orders together
├── Core/                          # Only what Restock needs; grows with later orders
│   ├── Services.cs                # Static access to the plugin services
│   ├── ModSettings.cs             # Setting definitions (ISettingsService, ServerAuthority)
│   ├── OrderObjectiveFactory.cs   # One IOrderObjectiveFactory; maps order identifiers to objective constructors
│   ├── AutonomousObjectives.cs    # Adds/removes our entries in JobPrefab.AutonomousObjectives (section 4.4)
│   ├── ObjectiveTracker.cs        # Every AIObjectiveManager that got one of our objectives, for clean unloading
│   ├── ItemQueries.cs             # "Held by a character", plain storage, no-take containers, usable sub
│   ├── TargetReservations.cs      # Keeps two bots from targeting the same item (section 5)
│   └── AIObjectiveDeliver.cs      # The step machine: carry one item into one container slot (section 4.3)
└── Orders/
    └── Restock/
        ├── RestockOrder.cs        # Vanilla's loaditems identifier and options, plus "all"
        ├── RestockKind.cs         # Base: which items are targets, when they need work, which objective does it
        ├── RestockCategory.cs     # Vanilla Load Items containers (refillers, chargers, loaders)
        ├── GearRestock.cs         # G1 stored diving gear, G2 devices, G3 threshold
        ├── AIObjectiveSwapSupply.cs # One G1/G2 swap (deliver new, then deliver the old one away)
        ├── AIObjectiveRestock.cs  # AIObjectiveLoop<Item> over all targets for the chosen option
        ├── AutonomousRestock.cs   # D6: which bots may restock on their own right now
        └── RestockDebugCommands.cs # Cheat-only test commands (section 7)
```

There is no client- or server-only code in milestone 1. Everything is shared, so it runs in singleplayer and on the server.

### 4.3 Objective tree

```text
AIObjectiveRestock (AIObjectiveLoop<Item>, vanilla loaditems: batterycells | oxygentanks | turretammo | all)
├── refillers and chargers   → AIObjectiveDeliver (used spare from storage into a free slot)
├── ammo loaders             → vanilla AIObjectiveLoadItem (no collision found)
├── G1 stored diving gear    → AIObjectiveSwapSupply: AIObjectiveDeliver (fuller tank in, old one taken out),
│                               then AIObjectiveDeliver (old tank to a refiller with room, else storage)
└── G2 devices               → AIObjectiveSwapSupply: the same with a charged cell and a charger
```

- **One loop over all targets**, not several vanilla `AIObjectiveLoadItems` loops side by side. Vanilla loops never
  complete and each sorts its own targets; one loop of our own gives a single priority order and simpler unload handling.
- Ammo loaders reuse vanilla's per-target `AIObjectiveLoadItem`. It no longer finds an `AIObjectiveLoadItems` order
  (ours replaces it), so it won't fetch diving gear to cross flooded rooms (Q9). Our deliveries fetch diving gear for
  explicit orders, like vanilla Load Items did.
- **`AIObjectiveDeliver` (the step machine, D7)** carries one item into one container (optionally one slot), and can
  first take out the item it replaces. It derives its step from the world on every update, so resets and interruptions
  are harmless: item in place → done; bot holds it → walk to the container (vanilla `AIObjectiveGoTo`), take out the
  old item, put it in; otherwise → walk to the item and take it (vanilla `TakeItem`, never wearing it). The destination
  is re-checked every step; if it's gone or full, the objective picks a new one (refiller/charger with room, then
  plain storage that accepts the item) and only as a last resort hands the item to vanilla's put-away. It never drops
  items on purpose.
- G1/G2 (`AIObjectiveSwapSupply`) are two deliveries: the fuller tank or cell into the gear's slot (taking the old
  one out), then the old one away. Supply rules stop bots from taking a tank out of their own mask or other gear.
- The vanilla objectives that caused trouble in M1/M2 testing are gone for tanks and cells: vanilla's
  `AIObjectiveLoadItem` took tanks out of stored suits (fighting G1) and swapped full tanks out of full shelves, and its
  put-away dropped items in front of shelves that had filled up meanwhile. Trade-off: with every slot taken, used
  spares wait until a slot frees up instead of being rotated in.
- A player can also give Load Items on one container (context order): then only that container is a target, as in vanilla.
- Gear without usable supply is never a target (one supply search per target search, not per target).
- `GetTargetPriority` is vanilla Load Items' (order priority under an order, `RunPriority - 0.5` otherwise). Ranking
  targets (empty before low, oxygen first in danger) is left for after testing.

### 4.4 Autonomous restocking (D4)

**Append to `JobPrefab.AutonomousObjectives`.**
`AutonomousObjectives.cs` adds an `AutonomousObjective` (order `loaditems`, option `all`, `prioritymodifier` 0.3, which
puts it well below vanilla's autonomous repairs and leaks but above idling; `ignoreatoutpost`) to **every** job prefab.
Who actually restocks is decided at run time (D6):
- **Preferred jobs** (`AutonomousJobs`, default `assistant`) always restock when idle.
- **Any other bot** restocks only while no bot with a preferred job is available: alive, conscious, on our team and
  aboard the sub. Otherwise its objective keeps priority 0.
- This check runs inside `AIObjectiveRestock`, so the fallback switches on and off by itself when the assistant dies,
  is incapacitated or leaves, without rebuilding anything.
- **`AutonomousEnabled`** is checked by the objective itself at run time (priority 0 and no item searches while off),
  so toggling needs no rebuild and no restart. The entries stay in place either way.
- **Non-player characters** (outpost NPCs, pirates) also get the entry, because it's on every job. For them the factory
  returns an objective that is abandoned at once and reports `CanBeCompleted = false`, so vanilla doesn't add it
  (vanilla loops always report `true`, hence the override).
- A job that already has a `loaditems` entry (another mod's Jobs.xml) keeps its own and gets none from us.
- **When:** in `OnContentLoaded` (job prefabs exist then) and again at round start (in case content was reloaded, Q1).
  If entries were added at round start, the crew's autonomous objectives are rebuilt once so bots pick them up.
- **Bookkeeping:** it remembers the exact `JobPrefab` instances and entries it added and removes exactly those in
  `Dispose()`. Without our order override the `all` option no longer exists, so the entries must not outlive the mod.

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

- No custom networking and no Harmony. Vanilla already syncs orders, item moves and bot actions.
- The factory is registered in shared code, so clients don't log "Failed to create an objective for the order".
- `PluginInfo.xml` keeps `notsyncedinmultiplayer="false"`: the server requires the mod, and clients must have it installed.

---

## 5. Behaviour rules

1. **Priority:** below emergencies (fires, leaks, combat, safety) and below any explicit order. The autonomous version runs only
   when the bot would otherwise idle.
2. **Own sub only:** targets and supply must be in the player sub (and subs docked to it). Never take from outposts or wrecks
   (theft in vanilla), and never carry anything into them, the players' own outposts included. Ordered bots standing in an
   outpost still work: they walk over to the docked sub (Q10).
3. **Hands off characters:** never take items from, or put items into, a character's inventory. That includes worn gear and other bots.
4. **No double work:** two bots never target the same item or container at once (`TargetReservations`, short expiry).
   Since the takeover this covers the items being carried too, and destinations are claimed per free slot.
5. **No supply, no busywork:** if there is no usable supply, the target is skipped and retried later. No loops of picking up
   and dropping items.
6. **Don't make things worse:** never swap an item for one in worse condition.
7. **Store what is removed:** old tanks and cells go to a refiller or charger if possible, otherwise to plain storage that
   accepts them; vanilla's put-away is the last resort. Never drop on purpose.

---

## 6. Lifecycle and unloading

- `Init()`: get the services, register the factory, settings, hooks and console commands.
- `OnContentLoaded()`: our order XML is loaded now; add the autonomous entries. Settings are not loaded yet, so nothing
  setting-dependent happens here.
- Round start: re-apply the autonomous entries (section 4.4). Round end: take our objectives off every bot (the round's
  characters may be kept alive by vanilla lists after the round).
- `Dispose()`: remove the recorded autonomous entries, then remove our objectives from **every manager that ever got
  one** (`ObjectiveTracker`), not just from `Character.CharacterList` (empty in the main menu), including ones still
  waiting in `DelayedObjectives`, and every `loaditems` order (the `all` option disappears with the mod); clear the
  reservations and restore the setting delegates. Round end removes objectives only: the campaign saves the orders.
  The factory, hooks and console commands are deregistered by the game.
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

**Takeover (D3/D7)** (done 2026-12-06: tested in singleplayer)
- ✅ The vanilla Load Items button shows four options in English and one other language, with no errors; `all` works.
- ✅ Ordering Load Items gives our behaviour (check with `bloat_crewexpanded_targets`).
- ✅ Loading a save from before the takeover: one error about the old order, nothing else.
- ✅ No tanks or cells end up dropped in front of full refillers; spares in suits are never taken.
- ✅ Docked at an outpost (Q10, tested 2026-12-06): a bot standing in the station takes the order, walks to the sub and
  restocks it; nothing in the station is used; idle bots don't restock there.

**M2 — Gap features** (done 2026-12-06: tested in singleplayer)
- G1 stored diving gear, G2 devices, G3 thresholds.
- ✅ A suit in a locker with an empty or low tank gets a fuller tank; the old one ends up in a refiller.
- ✅ A stored flashlight or tool with a low cell gets a charged one.
- ✅ Worn suits and carried devices are never touched.
- ✅ With no supply, the bot idles instead of shuffling items.
- ✅ Threshold: with the default 25 %, gear at 20 % gets a new tank or cell and gear at 30 % doesn't.
- ✅ Suits in a working diving suit locker are left alone; a suit in an unpowered locker or a cabinet gets a tank.
- ✅ The removed tank or cell goes straight to a refiller or charger with room (else into storage); no tanks are
  dropped in front of full shelves by our swaps.

**M3 — Autonomous restocking** (done 2026-12-06: tested in singleplayer)
- ✅ An idle assistant restocks without an order; it drops it at once for emergencies and explicit orders.
- ✅ Turning `AutonomousEnabled` off stops running autonomous restocking within a few seconds, and turning it on restores it, both without a restart.
- ✅ With an assistant aboard, other jobs never restock on their own.
- ✅ Without an available assistant (none in the crew, dead or unconscious), other idle bots restock; when an assistant
  becomes available again, they stop.
- ✅ With `AutonomousFallback` off, only `AutonomousJobs` restock.

**M4 — Hardening and release** (multiplayer and performance tested 2026-12-06; release pending)
- Full SP campaign round and MP round with two clients; unload/reload by toggling the mod mid-session.
- Performance: target searches are throttled (vanilla loops use a target update timer); no frame spikes on large subs.
- Bump `modversion`, build with `PluginToolbox` into `Publish/`, write the Workshop description (needs all players to subscribe;
  source link; no LuaCs).

**Automated scenarios** ([tests/](../tests/README.md), BaroRemote on a headless dedicated server). The ✅ items above
were tested by hand; these scenarios repeat the ones a server without clients can check:

| Item | Scenario |
| --- | --- |
| M1 oxygen / batteries / ammo / all | `loaditems_refills_oxygen_tank`, `loaditems_batteries_charges_cell`, `loaditems_ammo_replaces_empty_box`, `loaditems_all_option` |
| Takeover: Load Items runs our objective | the `loaditems_*` scenarios assert `AIObjectiveRestock` |
| M1 two bots never on the same container | `loaditems_two_bots_one_refiller` |
| M2 stored suit gets a fuller tank | `restock_gear_suit_tank` |
| M2 stored device, threshold 25 %, carried device untouched | `restock_gear_device_threshold` |
| M2 no supply: the bot leaves the gear alone | `restock_gear_no_supply_idles` |
| M2 suit in a working locker left alone | `restock_gear_locker_left_alone` |
| M3 idle assistant restocks | `restock_idle_refills_oxygen_tank` |
| M3 `AutonomousEnabled` off and on | `restock_setting_autonomous_toggle` |
| M3 assistant first, others while none is available | `restock_setting_preferred_jobs` |
| M3 `AutonomousFallback` off | `restock_setting_no_fallback` |
| M3 only the players' crew restocks on its own | `restock_idle_skips_npc_team` |
| M0/M4 unload and reload | `core_reload_restores_idle_entry`, `core_unload_after_removed_bot` |

Manual only:
- **UI and texts**: the command wheel, the fourth option in other languages, the settings menu.
- **Real clients** (M0, M4): the server's values on a client, a client giving orders, leaving a server.
- **Old saves**: loading a save from before the takeover.
- **Outposts** (M1, Q10): BaroRemote can't start a round docked at an outpost.
- **Worn suits**: a suit spawned into a bot is worn, and vanilla's AI takes it off again indoors, so a scenario can't
  tell our code from vanilla's.
- **Emergencies and orders** interrupting idle restocking (vanilla's priorities), an unpowered locker, performance.

**Test helpers (cheat-only console commands, added in M1):**
- `bloat_crewexpanded_drain [all|oxygen|batteries|ammo] [percent]` sets spare tanks and cells (loose or in storage, not
  in refillers, chargers, diving gear or devices) and the ammo in loaders to a percentage (default 0).
- `bloat_crewexpanded_draingear [all|oxygen|batteries] [percent]` (M2) does the same for the tanks in stored suits and
  masks and the cells in stored devices.
- `bloat_crewexpanded_targets` lists what every bot with the order (or the autonomous objective) is restocking.

---

## 8. Release rules (from AGENTS.md and the research)

- Bump `modversion` in `filelist.xml` on **every** release with a changed DLL (the package hash ignores DLL bytes).
- Release builds only, all three platforms, client and server, built with `PluginToolbox` into `Publish/`.
- `gameversion` matches the game version the "Detected Barotrauma version" build message reports.
- Identifiers use the `bloat_crewexpanded_` prefix.

---

## 9. Open questions

| # | Question | How we find out |
|---|---|---|
| Q1 | ~~Do job prefabs get reloaded after our `OnContentLoaded`?~~ **Answered in M3:** the entries added in `OnContentLoaded`, re-applied at round start for jobs loaded later, hold for whole campaigns; idle restocking passed its tests. | — |
| Q2 | ~~How do bots that hold our order behave when the package unloads?~~ **Answered:** `Dispose` removes our objectives and the `loaditems` orders from every bot; unloading tested in singleplayer, on a dedicated server and on clients leaving it. | — |
| Q3 | ~~Exact tags for diving suits, masks, oxygen tanks and devices with battery slots~~ **Answered in M2:** suits and masks have `diving` (`deepdiving`/`lightdiving`), tanks `oxygensource` (refillable ones also `refillableoxygensource`), cells `mobilebattery`. Devices are found by a slot asking for `mobilebattery` (flashlight, sonars, scooters, stun baton, some weapons); suits also accept welding fuel, which G1 leaves in place. | — |
| Q4 | ~~How vanilla `AIObjectiveLoadItem` picks supply~~ **Answered in M1:** it searches the bot's reachable items for ones the container accepts (`AllowBotRefills`), skipping items held by others, in `DontTakeItems` containers, already in a valid target container, or recently refilled; it prefers items in the right condition and of the same kind as those already inside. | — |
| Q5 | ~~Does `PluginRoundEndedDelegate` fire on MP clients?~~ **Answered:** irrelevant in practice: clients run no objectives, and their unload was clean in the dedicated-server test. | — |
| Q6 | ~~Is `RestockThreshold` = 0.25 a good default, and what about special cells (e.g. fulgurium battery cells)?~~ **Decided 2026-12-06:** 0.25 held up in testing, and bots use special cells like any other cell; that's fine as it is. | — |
| Q7 | ~~Do lockers only refill when linked, and does vanilla's target search know?~~ **Answered in M2:** the diving suit locker refills through a `Vent` component linked to an oxygen generator and needs power; it refills tanks inside the suits it holds (`TargetContainedRecursively`). Vanilla's target search only checks power, not the link. G1 doesn't check either: it skips a tank whose condition is rising (`ConditionIncreasedRecently`), which covers power, links and fire. At full power a locker adds about 1 condition per second (0.5 % of a tank, 10 % to full in about 3 min). On flickering power (a reactor still warming up, an overloaded grid) it refills only in short bursts, which the check misses; the bot then swaps the tank, which is wanted (decided 2026-12-08): a full tank now beats a refill that hardly moves. | — |
| Q8 | ~~Who may change the mod settings in multiplayer?~~ **Decided in M0, confirmed on a dedicated server (M4):** the server itself and clients with the *Manage round* permission (`ModSettings`); the game's default would let no client change `ServerAuthority` settings. | — |
| Q9 | ~~Diving gear for flooded paths~~ **Decided at the takeover:** our deliveries fetch diving gear under an explicit order (as vanilla Load Items did), not when autonomous. Vanilla's ammo objective no longer does (it checks for its own order type). | **Tested 2026-12-06:** works across a flooded room |
| Q10 | ~~Should ordered bots restock before departure while they stand in an outpost?~~ **Decided 2026-12-06: yes, but only on the sub.** `loaditems` gets `ignoreatoutpost="false"` and our objectives `AllowInFriendlySubs`, so ordered bots walk from the station to the docked sub. Targets, supplies and destinations are never in an outpost (`ItemQueries.IsInUsableSub`; vanilla counts the players' own outposts as home, so outposts are excluded explicitly). Vanilla's ammo objective can't run from an outpost, so loaders wait until the bot is aboard. Idle restocking still skips outposts (`AutonomousRestock.MayRestock`). | **Tested 2026-12-06:** works from the station, nothing taken from it |
| Q11 | What holds the plugin in memory after unloading in the main menu? Snapshot (2026-12-06): the Home & Harbor DLC (itself a plugin) keeps the old campaign UI alive through its statics; through it, a bot whose round-end re-sort threw still had our objective as `CurrentObjective`. Fixed: `ObjectiveTracker` clears such a bot's lists and re-sorts the empty ones. | **Resolved:** retested 2026-12-06, "successfully unloaded" |

---

## 10. Later: Mine Nearby

Planned separately in [MINE_NEARBY.md](MINE_NEARBY.md) (draft 2026-12-06): facts, decisions, design, milestones M5–M9.
