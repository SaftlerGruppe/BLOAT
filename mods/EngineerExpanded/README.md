# Engineer Expanded

**Engineer Expanded** is an official `.NET 8` C# plugin mod for [Barotrauma](https://barotraumagame.com/) that replaces the repair bar of Junction Boxes with faults you find and fix: you switch the breaker off, open the housing, read a Multimeter and apply the right tool or part.

> Built exclusively with Barotrauma's native XML content system and official C# Plugin API (`IBarotraumaPlugin`). **No LuaCs required.**

## What It Does

> **Status:** version 0.4.2, in development. The simulation, the repair actions and the console commands are tested on a dedicated server with [BaroRemote](../BaroRemote/README.md) scenarios (`tests/`). The interface, multiplayer with real players and saving in a real campaign are **not tested in game yet**. See [Known gaps](#known-gaps).

Only **Junction Boxes** are covered (items tagged `junctionbox` with a `PowerTransfer` and a `Repairable`, vanilla or modded). Every other device stays vanilla.

### No health bar

A managed Junction Box always stays at full condition. Damage, wear and water turn into faults instead:

| Fault | Comes from | Effect | Repair |
| --- | --- | --- | --- |
| Internal moisture | Long submersion, or any water while the housing is open | Corrodes the contacts; a wet live box shorts and blows its fuse | Compressed Air Spray |
| Corroded contacts | Moisture, slow wear | Wastes power as extra load, heats the box | Steel Wool (dry, breaker off) |
| Blown fuse | Overvoltage, wet short, live-work mistakes | Box carries no power | Electrical Fuse, or a Wire as a provisional bridge |
| Loose terminal | Explosions and heavy hits | Short power cutouts, heat | Screwdriver, or Soldering Iron for a lasting fix |
| Failed capacitor | A surge through a bridged fuse, an arc flash | The box draws an unsteady extra load: the grid's voltage wavers | Capacitor + Soldering Iron |
| Scorched insulation | Overheating, a surge through a bridged fuse | Large extra load, heat, fire | Wire + Screwdriver, or Electrical Tape as a provisional patch |

Sealed housings have buffers: a short flood, a small hit or a brief voltage spike does nothing. A box that is already damaged when the mod first sees it (a beacon station, a wreck, a save from before the mod) gets corroded contacts, and a blown fuse if it was broken, in place of the lost condition.

### Working on a box

- Interacting with a Junction Box opens the vanilla power popup with a **Maintenance** window beside it: breaker switch, cover state and, once the housing is open, a card per visible fault.
- Carrying a **Multimeter** adds voltage, resistance, leakage and temperature readouts and fuse lights to the popup. Engineers spawn with one.
- Drag a tool or part from your inventory onto the Maintenance window to use it. Each action takes a few seconds, less with a higher Electrical skill.
- Working on a live box can shock you. Steel Wool or a Soldering Iron on a live box always goes wrong. The breaker makes work safe; an Insulated Screwdriver, Engineer clothing and dry feet lower the risk.
- An open housing floods at once. While it is live it shocks anyone wading or swimming in the same room within about 150 px of it, at most once every 5 seconds.
- A **traitor** gets a SABOTAGE button in the open housing (Screwdriver needed). It works the terminals loose and nicks the insulation: the box starts cutting out and runs hot, and both faults are repaired the usual way. The game's own sabotage does not apply to managed boxes.
- A healthy box can be **fine-tuned** (Electrical 65+, Screwdriver and Multimeter): it wears half as fast and takes surges better until the tuning fades.
- The Status Monitor's electrical view shows green / yellow / orange / red per box, not the fault itself.
- The lamp on a managed box shows its state from outside: green while it works, red while it has a fault (or an open housing, or a provisional fix), dark with the breaker off or with no power. An open box is drawn open, its door swung out on the hinges and its inside showing.

All of this is explained in the game, in the [Engineer's Field Manual](#the-engineers-field-manual).

### The Engineer's Field Manual

A book in the submarine's starter kit. Hold it in your hands and press the aim key (right mouse button), the way a vanilla skill book is read; the use key works as well. It opens as somebody's well-used notebook: two stained, dog-eared pages of handwriting with frames and arrows in pencil, drawn without a ruler, which you can turn with the arrow buttons or the arrow keys, with a contents page whose entries jump to their chapter. Escape, the close tab, aiming again beside the book or putting it away closes it. You can read while you walk, anywhere, with no Junction Box nearby. Reading is local to each player.

It has 30 pages in 10 chapters: how a managed box works, tools and parts and where to get them, reading the Multimeter, one page per cause (flooding, wear, overvoltage, impacts, heat, sabotage), one page per fault with its proper repair, the workarounds and what they cost, the two fault cascades, safety, what bots do, and fine-tuning.

The book describes the mod as it is built, and is kept from going stale:

- **Numbers come from the simulation.** A page text names a number as `[trip_temp]`; the value is worked out from the constants the simulation uses (`Core/Balance.cs`, through `Manual/ManualFacts.cs`). They are the values at the default mod settings.
- **Every fault and repair action has a page.** `Manual/ManualPages.cs` maps each `FaultKind` and `RepairActionKind` to a page. The console command `ee_manualcheck` (scenario `tests/field_manual_coverage.json`) fails when one has none, when a page lacks a text in `English.xml`, or when a text uses a number or a colour mark that does not exist.
- **Handwriting.** The pages are written in [Caveat](https://github.com/googlefonts/caveat) (SIL Open Font License 1.1, licence text in `Content/Fonts/Caveat-OFL.txt`), which ships with the mod. It covers Latin and Cyrillic; a translation into another script is shown in the game's own font.
- **One text.** The manual replaces the former `docs/GUIDE.md`. To read it outside the game, see the `manual_` keys in [`English.xml`](ContentPackageBuilder/Content/Texts/English.xml), which is also all a translation needs.

### Items

Insulated Screwdriver, Multimeter, Soldering Iron, Steel Wool, Compressed Air Spray, Electrical Fuse, Capacitor and Electrical Tape. All are craftable at the fabricator and sold at outposts. Their sprites are drawn by [`art/make_item_sprites.py`](art/make_item_sprites.py) (pycairo and ImageMagick): a 128 px inventory icon and a world sprite at vanilla pixel density for each item. Change the drawing there and run it again rather than editing `EngineerItems.png` by hand. The symptom icons on the fault cards and the open Junction Box and Power Distributor come from [`art/make_ui_sprites.py`](art/make_ui_sprites.py) in the same way. The Engineer's Field Manual is sold at outposts as well, cheapest at engineering stores. Vanilla Screwdriver, Wire and Copper are used as well.

### Settings

In the game's mod settings, set by the host: passive wear rate, housing resilience, electrical shock damage and repair duration.

### Compatibility

- No vanilla XML is overridden. Works with vanilla and Workshop submarines and can be added to a running campaign.
- Synced in multiplayer: **everyone on a server must have the same version**, because servers cannot send plugins to players.
- **Bots** service faulty boxes if they are on a repair order (Repair Systems or Repair Electrical), or of their own accord where the vanilla game has them repair electrical devices, as engineers do. A bot goes out for a box that is orange or red on the Status Monitor, switches the breaker off, opens the housing, fixes what it finds, closes up and switches the breaker back on. It needs the same tools and parts as a player, uses them up and fetches them from the submarine's cabinets. Without a part it leaves that fault, says which part is missing and comes back two minutes later. A bot that is called away in the middle does not leave the box open and dead: another bot on repair duty carries on, or the same bot goes back to close the housing and switch the breaker on. For rewiring a bot only takes loose wire, never one that is connected in the submarine. Bots also undo a traitor's sabotage this way, as they do in the vanilla game.
- Tools and parts are also found inside a container the character carries (toolbox, toolbelt), for players and bots.
- Boxes the game protects are left alone: an outpost's indestructible devices are not managed at all, and the devices of an active beacon station take no new faults.
- The `condition_out` pin of a managed box carries its health: 100 healthy, 80 advisory, 40 degraded, 0 critical.

## Spare parts

The crew's submarine gets a starter kit in its cabinets, once per submarine and campaign: 4 fuses, 2 Steel Wool, a Compressed Air Spray, 2 Electrical Tape, 2 Capacitors, a Soldering Iron and the Engineer's Field Manual. This also happens the first time a running campaign is loaded with the mod. A campaign that had its kit from an earlier version of the mod does not get the manual afterwards: buy one at an outpost. What is aboard already counts, so nothing is doubled. After that, parts come from outpost shops and the fabricator; wrecks, abandoned outposts and beacon stations sometimes hold some as well.

## Known gaps

- **Not tested with a game client:** the Field Manual's reader (how it looks, turning pages, Escape), the Maintenance window, the Multimeter readouts, the Status Monitor colours, particles and sounds, and what other players see in multiplayer.
- **Not tested in a real campaign:** device state is written to and read from the campaign save by tested code, but the game's own save and load around it have only been read in its source.
- No `preview.jpg` and no Workshop page yet.

## Console commands

Cheat commands for testing (`enablecheats` first): `ee_list`, `ee_inspect <id>`, `ee_fault <id> <fault> [0..1]`, `ee_clear <id>`, `ee_stress <id> <kind> <amount>`, `ee_action <id> <action> [characterId]`, `ee_rescan`, `ee_traitor <characterId> <0|1>`, `ee_persist <save|load>`, `ee_wear <seconds>`, `ee_bystander <id> <characterId> <dx> [waterDepth]`, `ee_netcheck`, `ee_kit [new]`, `ee_manualcheck`, and in a game client `ee_manual [page]`, which opens the Field Manual without the book. `help <command>` shows the details.

## Building and testing

Standard [`BaseBaroPlugin`](https://github.com/FakeFishGames/BaseBaroPlugin) layout. Copy `UserBuildData.props.example` to `UserBuildData.props` and set `ModDeployDir` to your `Barotrauma/LocalMods` folder.

```bash
dotnet build LinuxSolution.sln
```

Run the scenarios from `mods/BaroRemote/`:

```bash
tools/barotest.sh --time-scale 16 --mod EngineerExpanded ../EngineerExpanded/tests/*.json
```

A Workshop release needs all six targets, see [AGENTS.md](../../AGENTS.md) section 5.

### Before a release

- When the mod's behaviour changed: read the Field Manual's chapters on what changed again (`manual_` keys in `English.xml`). A changed number follows by itself if the text quotes it as `[name]`; a changed rule does not.
- When the pinned game version changed (`BarotraumaReferenceVersion`, `gameversion`): read the chapters that describe the game's side again: stores and loot, the Status Monitor, bots, what counts as live.
- Run `tests/field_manual_coverage.json` with the rest of the scenarios.

## Documentation

- The player guide is the Engineer's Field Manual in the game (see above).
- [docs/DESIGN.md](docs/DESIGN.md): the gameplay design, including parts that are not built.
- [docs/PLAN.md](docs/PLAN.md): architecture and what is implemented.
