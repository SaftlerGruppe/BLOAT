# EngineerExpanded — Technical Architecture & Implementation Plan

Status: **Version 0.4.2 (2026-12-11): milestones 1 to 4 are implemented for Junction Boxes**, see [section 5](#5-what-is-implemented). The server side is covered by BaroRemote scenarios; the client side is untested in game. 0.4.2 draws an open box as the vanilla Junction Box or Power Distributor with its door swung open, lights the box's lamp green (working), red (a fault) or not at all (breaker off), shows the faulty part itself in the symptom icons, and drops the OPEN badge; the art comes from `art/make_ui_sprites.py`. 0.4.1 redraws the item sprites in the vanilla style: 128 px inventory icons and separate horizontal world sprites, made by `art/make_item_sprites.py`. 0.4.0 adds the Engineer's Field Manual, a book with a multi-page reader that replaces `GUIDE.md`. 0.3.1 fixed a server crash with players connected: the electrical effect packet (shock, arc flash, wet short, breaker trip) could not be written, because `ElectricalEffectKind` was a `byte` enum and the game's packet serializer only handles `int` enums. Gameplay intent is in [`DESIGN.md`](DESIGN.md). Target game version **1.15.38.1** (NuGet reference assemblies `1.15.38.1`, matching other BLOAT plugins).

- **Mod Name:** EngineerExpanded
- **Folder:** `mods/EngineerExpanded`
- **Identifier Prefix:** `bloat_engineerexpanded_`
- **Multiplayer Sync:** `notsyncedinmultiplayer="false"` (server and all clients run the same mod version)

---

## 1. Architecture Overview

```text
 XML Content (ContentPackageBuilder/Content/)
   EngineerItems.xml    -> 8 new tools & consumables and the Field Manual (bloat_engineerexpanded_*)
   EngineerItems.png    -> 512x64 icon/sprite sheet (8 x 64x64 sprites)
   FieldManual.png      -> The Field Manual's own sprite, a worn and taped-up book in the shape and style of the game's skill books (128x128)
   FieldManualPaper.png -> Paper of the Field Manual: two worn pages (left, right) side by side, 1024x640
   Fonts/Caveat-*.ttf   -> Handwriting of the Field Manual (SIL OFL 1.1, Caveat-OFL.txt)
   English.xml          -> Item names/descriptions, mod settings, UI & status strings, the Field Manual's pages
   (Zero vanilla item XML overrides: compatible with vanilla & Workshop subs)

 SharedProject (SP + Dedicated Server + MP Client authoritative definitions)
   Core/
     Services.cs                 PluginServiceProvider accessors
     ModSettings.cs              ServerAuthority balance sliders + ReleaseGameReferences()
     ElectricalTypes.cs          DeviceArchetype, FaultSeverity, FaultKind, RepairActionKind, MultimeterReadings
     NetProtocol.cs              Device state sync, client repair action requests, effect bursts
     Texts.cs                    Lookup of the mod's English.xml keys
     ItemIds.cs                  Identifiers of the mod's and vanilla's tools, parts, skills, afflictions
     Balance.cs                  The numbers of the simulation that the Field Manual quotes
     DebugCommands.cs            ee_list, ee_inspect, ee_fault, ee_clear, ee_stress, ee_action, ee_rescan, ee_persist, ee_wear, ee_bystander, ee_traitor, ee_netcheck, ee_kit, ee_manualcheck, ee_manual (cheat commands)
   Manual/
     ManualPages.cs              The Field Manual's chapters and pages, and the page of every fault and repair action
     ManualFacts.cs              The numbers the pages quote, worked out from Balance.cs and StarterKit.cs
     ManualText.cs               [number] and {colour mark} in a page text -> the game's rich text
     ManualCheck.cs              ee_manualcheck: no fault or action without a page, no page without its texts
   Bots/
     BotMaintenance.cs           Assigns faulty boxes to bots that are on repair duty
     AIObjectiveServiceBox.cs    A bot services one box step by step, with real tools and parts
   Simulation/
     ElectricalDeviceState.cs    Per-device internal faults, stress buffers, thermal & tuning state
     ElectricalDeviceRegistry.cs Finds the Junction Boxes of the round (vanilla + modded), no XML overrides
     ElectricalSimulator.cs      Wear, tolerance buffers, cascades, overheat & fire, power cut and extra load
     SafetyAndRepair.cs          Breaker lockout, VDE/suit insulation, repair actions & their consequences
     CampaignPersistence.cs      Device state across campaign rounds, saves and loads
     StarterKit.cs               First supply of spare parts and the Field Manual for the crew's submarine
   Patches/
     RepairableAndConditionPatches.cs  Disables vanilla deterioration and repairing, turns condition damage into stress
     PowerGridPatches.cs         Replaces PowerTransfer overvoltage damage; PowerContainer/Reactor hooks for later archetypes
     EngineerSpawnPatch.cs       Gives new Engineers a Multimeter (Job.GiveJobItems postfix)

 ClientProject (UI & Audio/Visual feedback)
   UI/
     JunctionBoxUi.cs            Native PowerTransfer Multimeter extension + side-by-side ItemUI Repair Window
     RepairableHudPatches.cs     Hooks the popup, inventory drag-and-drop and hides the vanilla repair HUD
     OpenHousingRenderer.cs      Open-box art and the status lamp on managed boxes
     DiegeticCues.cs             Sparks, smoke and bubbles on faulty boxes
     ElectricalVfx.cs            Sound and particle bursts for shocks, arc flashes, wet shorts, breaker trips
     SymptomIcons.cs             Fault card icons (Content/UI/SymptomIcons.png)
     ManualHand.cs               The Field Manual's handwriting: own text layout with the Caveat font, lines drawn by hand
     FieldManualReader.cs        The Field Manual's reader: an open book, two pages, contents, page turning; opens on the aim key
     StatusMonitorPatch.cs       MiniMap.UpdateElectricalView postfix (Green/Yellow/Orange/Red only)
```

### Key Design Principles
1. **Zero Vanilla Item Overrides:** No vanilla `items.xml` or `Jobs.xml` entries are overwritten. Managed Junction Boxes (`junctionbox` tag + `PowerTransfer` + `Repairable`) are discovered dynamically at runtime, and newly spawned Engineers receive a Multimeter via a `Job.GiveJobItems` postfix.
2. **No Health Bar (`item.Condition`):** Vanilla `Repairable` deterioration and vanilla repair progress bars are bypassed for managed devices. Device output, reliability, ripple, extra load, and outages come directly from `ElectricalDeviceState` rather than `item.Condition`.
3. **Authoritative Simulation:** Singleplayer runs on the client; multiplayer runs authoritatively on the server (`GameMain.NetworkMember is not { IsClient: true }`) and syncs compact state deltas to clients.
4. **Clean Unloading:** All hooks, network handlers, console commands, Harmony patches, and static registries are cleaned up in `OnRoundEnded` / `Dispose()`, and `ModSettings.ReleaseGameReferences()` restores game delegates.

---

## 2. Verified Barotrauma Internals

Verified against `FakeFishGames/Barotrauma` (`master`):

- **`Repairable`** (`SharedSource/Items/Components/Repairable.cs`, `ClientSource/Items/Components/Repairable.cs`):
  - `RequiredItems` maps `RelatedItem.RelationType` to `List<RelatedItem>`. Screwdriver-repaired electrical items include `"screwdriver"` / `"screwdriveritem"`, whereas mechanical items require `"wrench"`.
  - `UpdateDeterioration(float deltaTime)` drives vanilla passive condition loss.
  - `StartRepairing(Character, FixActions)` handles vanilla repair/sabotage/tinkering starts.
  - `ShouldDrawHUDComponentSpecific(Character)` and `DrawHUD(SpriteBatch, Character)` render the vanilla repair HUD window.
- **`PowerTransfer`** (`SharedSource/Items/Components/Power/PowerTransfer.cs`):
  - `CanTransfer` toggles whether power flows across a Junction Box / Relay and marks connections dirty (`SetAllConnectionsDirty()`) without requiring `item.Condition <= 0`.
  - `ExtraLoad` injects additional power draw onto the grid (representing leakage/heat waste), decaying automatically when no longer updated.
  - `UpdateOvervoltage(float deltaTime)` monitors `Voltage > Math.Max(OverloadVoltage, 1.0f)` and deals condition damage + fire rolls.
- **`Powered` / `PowerContainer` / `Reactor`** (`Power/Powered.cs`, `Power/PowerContainer.cs`, `Machines/Reactor.cs`):
  - `Powered.Voltage`, `Powered.HasPower`, and `Powered.GetCurrentPowerConsumption` provide clean hooks for voltage drop, intermittent cutouts, and overload draw.
  - `PowerContainer.MinMaxPowerOut` / `GetConnectionPowerOut` / `GetCurrentPowerConsumption` allow battery/supercapacitor efficiency and ripple effects.
  - `Reactor.MinMaxPowerOut` and temperature/fission controls allow control-board/capacitor instability without breaking vanilla fuel mechanics.
- **`MiniMap`** (`ClientSource/Items/Components/Machines/MiniMap.cs`):
  - `UpdateElectricalView()` iterates `electricalMapComponents`, colors `electricalChildren[miniMapGuiComponent]` by durability, and builds tooltip `line3` (`statusmonitor.durability.tooltip`). A Harmony postfix on `UpdateElectricalView()` replaces the icon color and tooltip status text for managed devices with `FaultSeverity` (`Healthy` Green, `Advisory` Yellow, `Degraded` Orange, `Critical` Red) without exposing specific fault names.

---

## 3. Data Model (`M1`)

### `DeviceArchetype`
| Archetype | Matched Components | Control Board? | Primary Stressors |
| :--- | :--- | :--- | :--- |
| `PowerDistribution` | `PowerTransfer` (Junction Boxes, Power Distributors, Relays) | No | Overvoltage, sustained flooding, corrosion, loose terminals |
| `PowerGeneration` | `Reactor`, `PowerContainer` (Batteries, Supercapacitors) | Yes | Overvoltage, heavy discharge/charge load, high shock hazard |
| `ControlAndSensors` | `Sonar`, `Steering`, `MiniMap` (Nav Terminal, Status/Sonar Monitors, Surveillance) | Yes | EMP, voltage spikes, hull shocks |
| `ProductionAndUtility` | `op_researchterminal` and any modded Screwdriver-repaired devices (vanilla Fabricators/Deconstructors use a Wrench) | Yes | Heavy active load, overheating, blown fuses |

### `ElectricalDeviceState`
- **Identity & Enclosure:** `ItemId`, `Archetype`, `HasControlBoard`, `HousingOpen`, `BreakerOff`
- **Faults (`0.0f..1.0f` or `bool`):**
  - `Moisture` (`0..1`)
  - `Corrosion` (`0..1`)
  - `FuseBlown` (`bool`), `FuseBypassed` (`bool` — provisional copper-wire bridge)
  - `LooseTerminal` (`0..1`)
  - `CapacitorDamage` (`0..1`)
  - `InsulationDamage` (`0..1`), `InsulationTaped` (`bool` — provisional electrical tape)
  - `ControlBoardFried` (`bool`, only when `HasControlBoard == true`)
- **Tolerance Stress Buffers (`0..1`):** `MoistureStress`, `ImpactStress`, `OverloadStress`, `EmpStress`. Scaled by `HousingResilience` setting so sealed housings absorb brief splashes, minor bumps, and short spikes without immediately spamming faults.
- **Thermal & Tuning:** `TemperatureCelsius` (ambient ~`40°C`, rises with corrosion/overload/loose arcing), `FineTunedBonus` (`0..1`, degrades gradually back to `0`).
- **Severity Mapping (`FaultSeverity`):**
  - **Critical (`Red`):** `BreakerOff` or `FuseBlown` or `ControlBoardFried` or `InsulationDamage >= 0.6f` or `TemperatureCelsius >= 100f`
  - **Degraded (`Orange`):** `Moisture >= 0.25f` or `Corrosion >= 0.35f` or `LooseTerminal >= 0.35f` or `CapacitorDamage >= 0.4f` or `InsulationDamage >= 0.2f` or `TemperatureCelsius >= 80f`
  - **Advisory (`Yellow`):** `HousingOpen` or `FuseBypassed` or `InsulationTaped` or any minor wear `>= 0.05f`
  - **Healthy (`Green`):** None of the above

---

## 4. Mod Settings (`ServerAuthority`)

| Key | Type | Default | Range | Effect |
| :--- | :--- | :--- | :--- | :--- |
| `wearrate` | `FloatSetting` | `1.0` | `0.0 – 3.0` | Multiplier for slow passive wear & corrosion buildup |
| `housingresilience` | `FloatSetting` | `1.0` | `0.5 – 3.0` | Tolerance buffer against flooding, impacts, and spikes |
| `shockdamage` | `FloatSetting` | `1.0` | `0.0 – 2.0` | Multiplier for live-work / mistake shock & burn damage |
| `repairduration` | `FloatSetting` | `1.0` | `0.5 – 2.5` | Multiplier for repair action duration |

---

## 5. What Is Implemented

Scope is **Junction Boxes only** (`junctionbox` tag + `PowerTransfer` + `Repairable`). The other archetypes of section 3 exist as types and as two dormant patches, nothing more.

**How it works**

- **Condition:** a managed box stays at full condition. A drop in `Item.Condition` is intercepted on the server and turned into impact or EMP stress. Damage a box already carries when it is first managed (beacon stations lower devices to 60–80 %, wrecks, saves from before the mod) becomes corrosion, plus a blown fuse at zero condition, and the condition is restored: vanilla repairing is switched off for managed boxes, so it could not be repaired otherwise.
- **Power:** the server sets `PowerTransfer.CanTransfer` (breaker, fuse, loose-terminal cutouts) and `ExtraLoad` (corrosion, scorched insulation, capacitor ripple) every 0.25 s. The game does not sync `CanTransfer` and clients compute the grid themselves, so clients apply the same from the synced device state, including the length of a cutout.
- **A cut-off box reads 0 V** (its connections leave the grid). "Live" therefore only means something for a box that transfers; the wet-fuse rule goes by the breaker, and the wait between cutouts only counts down while the box has power.
- **Surge buffer:** fills while the voltage is above the box's overload voltage and drains only between surges. An intact fuse blows when it is full; a bridged fuse lets the surge damage capacitor and insulation.
- **Repairs with nothing to repair** (fuse into an intact slot, wire bridge without a blown fuse, tape or new wire on sound wiring, spray in a dry box) are refused before a part is used. Swapping a capacitor or scrubbing contacts on a guess still costs the part: those faults are not visible without measuring.
- **Campaign:** `CampaignPersistence` holds the crew submarine's non-default devices between rounds (taken when a round ends, because the game saves after the round-end hook), writes them on every save and applies them at round start. A device is found again by prefab, submarine name and its position in the submarine, not by entity id.
- **Passive wear:** a powered box under way (not at a friendly outpost) reaches the advisory threshold after about 55 minutes at wear rate 1. Each box has its own pace, 0.5 to 1.5 times that, fixed by its place in the submarine, so boxes turn yellow one by one (37 to 111 minutes). Loose terminals take about twice as long. Wear below the threshold is saved with the campaign.
- **Open-housing shock:** an open, live box shocks a character in the same room whose feet are in water at least 8 px deep and who is within 150 px along the floor, with a 5 s pause between shocks (stun 1.5 s).
- **Sabotage:** `RepairActionKind.Sabotage`, for characters with `IsTraitor` only (checked on the server), with the housing open and a Screwdriver: loose terminal to 80 %, insulation damage to 30 %, fine-tuning lost; live work can shock. Vanilla `StartRepairing` is refused for sabotage as for repair, because both work on the condition.
- **Bots:** `Bots/BotMaintenance.cs` assigns every box with a degraded or critical fault to the nearest bot of the players' crew that repairs electrical devices in vanilla terms (an `AIObjectiveRepairItems` order or own-accord objective with no skill or the electrical skill). `Bots/AIObjectiveServiceBox.cs` works out each next step from the box's state and runs it through `TryExecuteAction`: breaker off, open, dry, fuse, clean, tighten, capacitor, rewire, close, breaker on (not on wet internals). Missing tools and parts are fetched with `AIObjectiveGetItem`; what cannot be found is skipped and the box is left alone for 120 s. A box a bot switched off or opened is remembered until it is closed and on again: it goes to another bot on repair duty, or back to the same bot for closing up only.
- **Protected boxes:** an `Indestructible` box (outposts in multiplayer) is not managed; an `InvulnerableToDamage` box (an active beacon station, known to the server only) takes no flood, wear, surge, impact, heat damage or fire.
- **Drift sync:** besides states marked dirty, the server once a simulated second sends every state whose packet differs from the last one sent (temperature rounded to a degree).
- **`condition_out`:** a prefix on `Repairable.Update` puts the severity (100/80/40/0) into the signal the component sends.
- **Starting parts:** `Simulation/StarterKit.cs` queues a kit (the parts and one Field Manual) into the crew submarine's cabinets at round start, once per submarine name and campaign (kept in the campaign save next to the device states). The game's own cabinet stocking was not used for this: it runs only for a submarine's first outfitting and drops an item when the cabinet is full. `PreferredContainer` only adds loot to wrecks, outposts and beacon stations.
- **Field Manual:** the item `bloat_engineerexpanded_fieldmanual` is a plain holdable; `UI/FieldManualReader.cs` opens when the local player presses the aim key with the book in the hands (how a vanilla skill book is read; the use key works too), and closes on a press beside the open book. It watches the keys itself each frame (`Character.IsKeyDown`, rising edge, nothing under the mouse) and patches nothing. The reader is a frame of its own, added to the interface through the game's `PluginGameModeAddToGUIUpdateListDelegate` hook, and closed by Escape through `PluginHandleEscapeKeyDelegate`, by its close tab, when the book leaves the player's hands, and when the round ends. It shows two pages of `Manual/ManualPages.cs` at a time, after a first spread with the title and the contents. It looks like a heavily used notebook, not a printed book: worn paper with stains, a fold and a dog-ear (`FieldManualPaper.png`), handwriting, and frames, arrows and underlines in pencil: loose loops and lines that wander, each drawn as a few faint graphite strokes over each other (`UI/ManualHand.cs`; every wobble comes from a seed, so nothing flickers). The game's text blocks only take the game's fonts, so `ManualHand` loads Caveat as a `ScalableFont`, breaks the text into lines itself and draws them, each a little off level; a text in a script Caveat lacks falls back to the game's font. A page is a title, an optional fault icon, an optional diagram (a row of steps with arrows), an optional line of what a repair needs, the text, and an optional note or warning at the foot. A text that does not fit (a translation, a large interface scale) is set smaller, down to 70 %. Page texts carry `[name]` for a number (`Manual/ManualFacts.cs`, from `Core/Balance.cs` and the starter kit) and short colour marks (`{t}` tool, `{f}` fault, `{k}` key term, `{w}` warning, `{g} {y} {o} {r}` Status Monitor colours), which `Manual/ManualText.cs` turns into the game's rich text. Reading sends nothing over the network. `FriedControlBoard` and `ReplaceControlBoard` have no page on purpose: a Junction Box has no control board.
- **Texts:** every interface text and action message is a key in `English.xml` (`Core/Texts.cs`). The server sends the key of an action's result, so each client shows it in its own language.
- **Unloading:** `Dispose()` lets every box transfer power again and rebuilds the vanilla popups.

**Differences from DESIGN.md**

- Multimeter readouts show in the power popup whenever a Multimeter is carried, also with the housing closed. Shown are voltage, resistance, leakage, temperature and the fuse state; there is no control-signal reading, since a Junction Box has no control board.
- Corrosion does not lower the voltage a box passes on: it adds load to the grid and heats the box.
- Fine-tuning a box halves its wear and makes it take surges better; it gives no output bonus.
- A breaker trips by itself at 105 °C or 70 % moisture unless the fuse is bridged.

**Tests** (`tests/`, BaroRemote scenarios, run at `--time-scale 16`): items and registry, condition interception by a written property and by a real explosion, flood buffer, overvoltage with intact and bridged fuse, surge buffer, loose-terminal cutouts, capacitor ripple, repair workflow and mistakes, repair guards, wet fuse, pre-damaged boxes, the campaign state written and read back in a new round, passive wear, the open-housing shock, sabotage, protected boxes, starting parts, the Field Manual in the kit (one, no second one while it is aboard, none again in the same campaign), the Field Manual's coverage (every fault and repair action has a page, every page its texts and numbers), drift sync, the condition signal, parts in a carried toolbox, and bots servicing a box: on an order, of their own accord, without the part, interrupted, and rewiring. The game writes a plugin packet only for a connected client, which a test server never has, so `network_packets` writes every packet with every enum value through the game's serializer (`ee_netcheck`).

**Keeping the Field Manual true**

- A number in a page text is always `[name]`, never typed in. A new number goes into `Core/Balance.cs`, is used by the simulation from there, and gets a line in `Manual/ManualFacts.cs`.
- A new `FaultKind` or `RepairActionKind` gets a page in `Manual/ManualPages.cs` (or a place in the two sets of values without a page, with the reason). `ee_manualcheck` fails otherwise.
- When the mod's behaviour changes, read the chapters on what changed again. When the pinned game version changes (`BarotraumaReferenceVersion`, `gameversion`), read the chapters on the game's side again: stores and loot, the Status Monitor, bots, what counts as live. The README lists this under *Before a release*.

**Open**

- Nothing on the client is tested in game: interface, Status Monitor, effects, the Field Manual's reader, and what a multiplayer client sees. The reader's layout was only checked in a mock built from the same texts and fonts.
- A campaign whose submarine had its starter kit before 0.4.0 gets no Field Manual from the kit.
- Saving in a real campaign is untested (BaroRemote starts no campaigns); the hook order was read in the game's code.
- Milestone 5 below.

---

## 6. Milestones & Acceptance Criteria (original plan)

### Milestone 1 — Scaffold, Items, Registry & Diagnostics Core
- Complete `BaseBaroPlugin` multi-target layout (`SharedProject`, `ClientProject`, `ServerProject`, `ContentPackageBuilder`, `PluginToolbox`, `.sln` files).
- 8 new XML items + `EngineerItems.png` icon sheet + `English.xml` localization + `ModSettings`.
- `ElectricalDeviceRegistry` auto-discovering all Screwdriver-repaired items on round start and `DebugCommands` (`ee_list`, `ee_inspect`, `ee_fault`, `ee_clear`).
- **Acceptance (`BaroRemote`):** `tests/m1_smoke.json` spawns all 8 items, verifies managed devices across archetypes on Dugong, injects/clears a fault via console, and passes with zero errors.

### Milestone 2 — Core Simulation & Grid/Device Effects
- Disable vanilla `Repairable` deterioration and intercept vanilla repair starts for managed devices.
- Implement `ElectricalSimulator`: tolerance stress buffers (water exposure, overvoltage spikes, hull impacts/explosions, EMP, gentle mission wear), heat buildup, and fault cascades.
- Hook `PowerTransfer`, `Powered`, `PowerContainer`, and `Reactor` so faults produce real grid/device effects (breaker/fuse shutoff via `CanTransfer`/power gating, resistance power waste via `ExtraLoad`, voltage ripple/cutouts, battery/reactor instability, fire ignition on critical overheat).
- Persist per-device states across campaign saves (`PluginCampaignSaveDelegate` / `PluginCampaignLoadDelegate`).
- **Acceptance (`BaroRemote`):** Automated scenarios verifying brief splash tolerance vs. sustained flood moisture, overvoltage blowing fuses instead of destroying boxes, copper-wire bypass surviving until next spike, and campaign persistence.

### Milestone 3 — Safety, Repair Actions & Multiplayer Networking
- Implement all `RepairActionKind` actions, tool/consumable consumption (`Condition` drain or stack consumption), skill scaling, and mistake consequences (live shock with VDE/suit mitigation, conductive Steel Wool short, live Soldering Iron arc flash/burn, wet fuse blow-out).
- Implement `NetProtocol` sync: server broadcasts state deltas, client sends repair action requests, server validates tools/distance/safety and replies with results.
- **Acceptance (`BaroRemote`):** End-to-end automated repair sequences (post-flood recovery + live combat triage) and mistake consequence tests.

### Milestone 4 — Neurotrauma-Style Maintenance UI & Status Monitor
- Implement `MaintenancePanel` (Client-only GUI): opens with Screwdriver/maintenance button without blocking normal `E` operation; displays local Breaker switch, housing latch, visual defects, Multimeter 6-reading display, and contextual action buttons for held tools/parts.
- Implement `StatusMonitorPatch` (`MiniMap.UpdateElectricalView` postfix): shows Green/Yellow/Orange/Red severity and generic status tooltip without spoiling the exact fault.
- Audio/visual external cues (sparks, steam/hiss when wet, hum/smoke on overheat).
- **Acceptance:** Client verification + `BaroRemote` UI/state check and full 6-target Release build check.

### Milestone 5 — Polish, Translations & Steam Workshop Packaging
- Balance pass across vanilla subs (Dugong, Humpback, Winterhalter), `README.md`, `docs/WORKSHOP.md`, `preview.jpg`, and 6-target Release build via `PluginToolbox`.
