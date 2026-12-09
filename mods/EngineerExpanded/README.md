# Engineer Expanded

**Engineer Expanded** is an official `.NET 8` C# plugin mod for [Barotrauma](https://barotraumagame.com/) that replaces the repair bar of Junction Boxes with faults you find and fix: you switch the breaker off, open the housing, read a Multimeter and apply the right tool or part.

> Built exclusively with Barotrauma's native XML content system and official C# Plugin API (`IBarotraumaPlugin`). **No LuaCs required.**

## What It Does

> **Status:** version 0.3.0, in development. The simulation, the repair actions and the console commands are tested on a dedicated server with [BaroRemote](../BaroRemote/README.md) scenarios (`tests/`). The interface, multiplayer with real players and saving in a real campaign are **not tested in game yet**. See [Known gaps](#known-gaps).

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

The full player guide is [docs/GUIDE.md](docs/GUIDE.md).

### Items

Insulated Screwdriver, Multimeter, Soldering Iron, Steel Wool, Compressed Air Spray, Electrical Fuse, Capacitor and Electrical Tape. All are craftable at the fabricator and sold at outposts. Vanilla Screwdriver, Wire and Copper are used as well.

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

The crew's submarine gets a starter kit in its cabinets, once per submarine and campaign: 4 fuses, 2 Steel Wool, a Compressed Air Spray, 2 Electrical Tape, 2 Capacitors and a Soldering Iron. This also happens the first time a running campaign is loaded with the mod. What is aboard already counts, so nothing is doubled. After that, parts come from outpost shops and the fabricator; wrecks, abandoned outposts and beacon stations sometimes hold some as well.

## Known gaps

- **Not tested with a game client:** the Maintenance window, the Multimeter readouts, the Status Monitor colours, particles and sounds, and what other players see in multiplayer.
- **Not tested in a real campaign:** device state is written to and read from the campaign save by tested code, but the game's own save and load around it have only been read in its source.
- No `preview.jpg` and no Workshop page yet.

## Console commands

Cheat commands for testing (`enablecheats` first): `ee_list`, `ee_inspect <id>`, `ee_fault <id> <fault> [0..1]`, `ee_clear <id>`, `ee_stress <id> <kind> <amount>`, `ee_action <id> <action> [characterId]`, `ee_rescan`, `ee_traitor <characterId> <0|1>`, `ee_persist <save|load>`, `ee_wear <seconds>`, `ee_bystander <id> <characterId> <dx> [waterDepth]`. `help <command>` shows the details.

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

## Documentation

- [docs/GUIDE.md](docs/GUIDE.md): player guide.
- [docs/DESIGN.md](docs/DESIGN.md): the gameplay design, including parts that are not built.
- [docs/PLAN.md](docs/PLAN.md): architecture and what is implemented.
