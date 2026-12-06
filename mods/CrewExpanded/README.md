# Crew Expanded

**Crew Expanded** is an official `.NET 8` C# plugin mod for [Barotrauma](https://barotraumagame.com/) that extends AI crewmate capabilities through a modular core library and individual crew order modules.

> Built exclusively with Barotrauma's native XML content system and official C# Plugin API (`IBarotraumaPlugin`). **No LuaCs required.**

## Architecture

- **`SharedProject/SharedSource/Core/`**: Reusable order registration (`IAIObjectiveRegistrar` / `IOrderObjectiveFactory`), settings (`ISettingsService`), multiplayer notices (`IGameNetwork`), inventory/logistics helpers, and EVA navigation/safety infrastructure.
- **`SharedProject/SharedSource/Orders/`**: Individual, self-contained order modules built on top of the Core library (each toggleable via in-game settings).

## Planned Initial Orders

1. **Restock Equipment** *(In-Sub Logistics)*: Restock oxygen tanks, batteries, and turret/station ammunition (`All`, `Oxygen`, `Batteries`, `Ammo`).
2. **Mine Nearby** *(EVA)*: Autonomous mining and gathering of nearby minerals and harvestable plants with airlock handling, safety recall, and unloading.

## Building from Source

### Prerequisites

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

### Local Setup

1. Copy `UserBuildData.props.example` to `UserBuildData.props` (ignored by Git).
2. Set `<ModDeployDir>` inside `UserBuildData.props` to your Barotrauma `LocalMods` directory (or keep `LocalMods` to build into a local folder).
3. Build for your platform:
   ```bash
   dotnet build LinuxSolution.sln -c Release
   ```
   *(Or `WindowsSolution.sln` / `MacSolution.sln`, or use `PluginToolbox` for multi-platform Steam Workshop release builds covering Windows, Linux, and macOS.)*

## License

Released under the [MIT License](../../LICENSE).
