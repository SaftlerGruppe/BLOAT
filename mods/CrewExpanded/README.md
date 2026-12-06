# Crew Expanded

**Crew Expanded** is an official `.NET 8` C# plugin mod for [Barotrauma](https://barotraumagame.com/) that extends AI crewmate capabilities through a modular core library and individual crew order modules.

> Built exclusively with Barotrauma's native XML content system and official C# Plugin API (`IBarotraumaPlugin`). **No LuaCs required.**

## What It Does

> **Status:** the Load Items takeover and autonomous restocking (milestones M2 and M3) are tested in singleplayer and on a dedicated server. Mine Nearby is in development ([docs/MINE_NEARBY.md](docs/MINE_NEARBY.md)): bots collect plants outside (M6, tested in singleplayer); minerals with the plasma cutter too (M7, tested in singleplayer); safety rules and several bots too (M8, tested in singleplayer).

### Load Items, rewritten

Crew Expanded **replaces the behaviour of vanilla's *Load Items* order**. There is no separate button: the vanilla order, its options and its context menu entries run the mod's logic.

- **New option "Restock everything"** next to vanilla's *Battery cells*, *Oxygen tanks* and *Turret ammo*. It covers all three in one order. Its name is translated for every language the game ships with.
- **Refillers and chargers:** bots carry used tanks and cells lying around or in storage into free slots of oxygen refillers and battery chargers. They never take tanks out of stored diving suits or swap full tanks out of full shelves.
- **Turret and depth charge ammo:** unchanged from vanilla.
- **Docked at an outpost:** ordered bots standing in the station walk over to the sub and restock it there. Nothing is ever taken from the station or carried into it. (Vanilla's bots answer "Negative" there.)
- **Stored diving suits and masks:** when the tank is missing or below the threshold setting, a bot puts in a fuller one and takes the old one to a refiller (or storage, if every refiller is full).
- **Stored devices** (flashlights, scooters, handheld sonars, …): the same with battery cells and chargers.
- **No dropped tanks or cells:** every tank or cell a bot picks up goes to a container with a free slot that the bot has claimed. If that slot is gone on arrival, the bot picks another container; vanilla's own put-away is only the last resort.
- **No collisions:** two bots never work on the same target, or carry the same tank or cell. (Ammo uses vanilla's handling, see above.)

### Idle bots restock on their own

Bots with nothing better to do restock everything by themselves, at a low priority: below orders, emergencies and repairs, above idling. By default only assistants do this; any other idle bot steps in while no assistant is available. Not at outposts: there only ordered bots restock.

### Settings

Under the game's mod settings (in multiplayer the server's values apply; clients need the *Manage round* permission to change them):

| Setting | Default | |
| --- | --- | --- |
| Autonomous restocking | on | Turns autonomous restocking on or off. |
| Preferred restocking jobs | `assistant` | Comma-separated job identifiers (e.g. `assistant, mechanic`). |
| Any bot restocks if no preferred job is available | on | Any idle bot restocks while no bot with one of those jobs is available. |
| Restock threshold | 25 % | Threshold for stored diving gear and devices. A replacement must hold at least halfway between this and full. |
| Restock stored diving gear | on | Restock stored diving suits and masks. |
| Restock devices | on | Restock stored battery-powered devices. |
| Mining range | 200 m | *Mine Nearby (in development):* how far from the sub bots look for minerals and plants. |
| Mining: return at oxygen | 35 % | *Mine Nearby (in development):* bots outside head back when their suit's tank drops below this, or earlier when they are far out and the swim back needs more. |
| Mining: longest time outside | 150 s | *Mine Nearby (in development):* bots turn back after this long outside. |

### Compatibility

- Overrides vanilla's `loaditems` order. Other mods that change Load Items will conflict; whichever loads last wins the order definition, and this mod's behaviour always runs.
- Adds an autonomous objective to every job, including jobs from other mods.
- Patches one game method with Harmony, through the game's official plugin service: `AIObjectiveFindSafety.GetPriority`, so bots on a Mine Nearby trip may stay outside. The game removes the patch when the mod unloads.
- Uses the game's official per-frame plugin hook (no patch) to notice when a Mine Nearby order is dismissed, so the bot puts away what it collected.
- **To go back to vanilla behaviour, disable or unsubscribe the mod.** Load Items orders are removed from bots when the plugin unloads. A campaign saved with a "Restock everything" order still loads: vanilla then runs it as its own Load Items over all three container types, with no option name shown. Give the order again to pick a vanilla option.

### Test commands

Cheat commands (enable cheats first) for repeatable tests:

- `bloat_crewexpanded_drain [all|oxygen|batteries|ammo] [percent]`: sets spare tanks and cells, and ammo in loaders, to the given percentage.
- `bloat_crewexpanded_draingear [all|oxygen|batteries] [percent]`: the same for tanks and cells inside stored diving gear and devices.
- `bloat_crewexpanded_targets`: lists what each restocking bot is working on.
- `bloat_crewexpanded_resources [all|minerals|plants]`: lists the minerals and plants within the mining range of your sub, nearest first.
- `bloat_crewexpanded_spawnresources [minerals|plants] [count]`: attaches test minerals or plants to the level wall nearest to your sub (singleplayer only).
- `bloat_crewexpanded_minetrace [on|off]`: prints what Mine Nearby bots decide (trip states, approach phases, picks, why they give up or turn back) to the console.

## Source Layout

- **`SharedProject/SharedSource/Core/`**: reusable parts: order takeover (`IOrderObjectiveFactory`), settings, the delivery step machine (`AIObjectiveDeliver`), destination search, reservations, autonomous objectives and cleanup on round end and unload.
- **`SharedProject/SharedSource/Orders/`**: the order modules built on the core: Restock (Load Items) and Mine Nearby (in development).

## Planned Orders

1. **Load Items / Restock** *(In-Sub Logistics)*: done, version 1.0.0.
2. **Mine Nearby** *(EVA)*: on order, bots swim out to collect nearby minerals and harvestable plants, with airlock handling, safety recall and unloading. Planned in [docs/MINE_NEARBY.md](docs/MINE_NEARBY.md); M5 (order, settings, resource search) tested; M6 (plant trips) tested in singleplayer; M7 (minerals) tested in singleplayer; M8 (safety, several bots) tested in singleplayer.

See [docs/PLAN.md](docs/PLAN.md) for the development plan.

## Building from Source

### Prerequisites

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

### Local Setup

1. Copy `UserBuildData.props.example` to `UserBuildData.props` (ignored by Git).
2. Set `<ModDeployDir>` inside `UserBuildData.props` to your Barotrauma `LocalMods` directory. The default builds into `LocalMods/` inside this mod folder (ignored by Git).
3. Build and deploy for local testing on your platform (example for Linux):
   ```bash
   dotnet build ClientProject/LinuxClient.csproj -c Release
   dotnet build ServerProject/LinuxServer.csproj -c Release
   ```
   This copies the mod into `<ModDeployDir>/CrewExpanded`. Use `WindowsClient`/`WindowsServer` or `MacClient`/`MacServer` on other platforms. Building `LinuxSolution.sln` / `WindowsSolution.sln` / `MacSolution.sln` also works, but it builds the other platforms' projects in Debug.

### Release Build (Steam Workshop)

Workshop releases must contain **Release** builds for Windows, Linux, and macOS (Client and Server). Build all six with `PluginToolbox`:

```bash
dotnet run --project PluginToolbox -c Release --property:BuildProjectReferences=false -- --build
```

`BuildProjectReferences=false` stops `dotnet run` from first building the six projects into `<ModDeployDir>` as part of building `PluginToolbox` itself.

The release package goes to `Publish/CrewExpanded` inside this mod folder (ignored by Git), which is emptied at the start of every release build. It is kept apart from `<ModDeployDir>`, so local Debug builds can never end up in a release. Publish from that folder.

## License

Released under the [MIT License](../../LICENSE).
