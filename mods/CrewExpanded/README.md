# Crew Expanded

**Crew Expanded** is an official `.NET 8` C# plugin mod for [Barotrauma](https://barotraumagame.com/) that extends AI crewmate capabilities through a modular core library and individual crew order modules.

> Built exclusively with Barotrauma's native XML content system and official C# Plugin API (`IBarotraumaPlugin`). **No LuaCs required.**

## Planned Architecture

> Milestones M0 and M1 are implemented: the Restock Equipment order and its settings; bots restock oxygen, battery cells and turret ammo the way vanilla's *Load Items* does, with "all" covering every category. The gap features and autonomous restocking are not implemented yet.

- **`SharedProject/SharedSource/Core/`**: Reusable order registration (`IAIObjectiveRegistrar` / `IOrderObjectiveFactory`), settings (`ISettingsService`), multiplayer notices (`IGameNetwork`), inventory/logistics helpers, and EVA navigation/safety infrastructure.
- **`SharedProject/SharedSource/Orders/`**: Individual, self-contained order modules built on top of the Core library (each toggleable via in-game settings).

## Planned Initial Orders

1. **Restock Equipment** *(In-Sub Logistics)*: Restock oxygen tanks, batteries, and turret/station ammunition (`All`, `Oxygen`, `Batteries`, `Ammo`). Builds on vanilla's *Load Items* order and adds stored diving gear, devices, top-ups before items run empty, and optional autonomous restocking.
2. **Mine Nearby** *(EVA)*: Autonomous mining and gathering of nearby minerals and harvestable plants with airlock handling, safety recall, and unloading.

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
