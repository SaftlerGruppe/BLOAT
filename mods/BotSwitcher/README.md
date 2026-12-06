# BotSwitcher

**BotSwitcher** is an official `.NET 8` C# plugin mod for [Barotrauma](https://barotraumagame.com/) that brings singleplayer-style crew bot switching to multiplayer campaigns and missions.

> Built exclusively with Barotrauma's native XML content system and official C# Plugin API (`IBarotraumaPlugin`). **No LuaCs required.**

## Features

- **Crew List Switching**: Click any crew bot in the multiplayer crew list to take control of it (craft at fabricators, use research stations, manage bot inventory, use job-specific talents, etc.), and click your own character to switch right back. Drag-to-reorder in the crew list keeps working normally.
- **Idle Original Character**: While you control a bot, your own character stays completely still with AI disabled so it never wanders off or reorganizes your inventory.
- **Campaign-Safe Transitions**: Every swapped player is automatically restored to their original character before campaign saves, level transitions, submarine switches, round end, disconnects, or plugin unload — keeping `CharacterInfo`, bot inventories, and multiplayer campaign saves intact.
- **Multiplayer Conflict Protection**: Players can only control genuine crew bots on their own team (never other players' characters or outpost NPCs). A bot controlled by one player is locked against other players, with clear crew list badges and tooltips showing your own character (`[YOU]`), your controlled bot (`[BOT]`), and who controls each bot (`[PlayerName]`).
- **Host-Authoritative Settings** *(configurable in the in-game Mod Settings menu by the server or players with Manage Round permission)*:
  - **Enable multiplayer bot switching** *(default: `true`)*
  - **Allow switching while dead or incapacitated** *(default: `false` — prevents using bots as a free respawn)*
  - **Auto-return when controlled bot is incapacitated** *(default: `true`)*
  - **Admins only** *(default: `false`)*

## Architecture

- **`SharedProject/SharedSource/`**: Plugin lifecycle (`Plugin.cs`), plugin service handles (`Core/Services.cs`), host-authoritative settings (`Core/ModSettings.cs`), and typed network packets (`Core/NetProtocol.cs`).
- **`ServerProject/ServerSource/`**: Server-authoritative swap tracking and safety enforcement (`BotSwitchServer.cs`) plus Harmony lifecycle/AI-freeze patches (`ServerPatches.cs`).
- **`ClientProject/ClientSource/`**: Client swap state mirror and localized notices (`BotSwitchClient.cs`), crew list badges/tooltips (`CrewListIndicator.cs`), and crew list click handling (`ClientPatches.cs`).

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
   Use `WindowsClient`/`WindowsServer` or `MacClient`/`MacServer` on other platforms.

### Release Build (Steam Workshop)

Workshop releases must contain **Release** builds for Windows, Linux, and macOS (Client and Server). Build all six targets with `PluginToolbox`:

```bash
dotnet run --project PluginToolbox -c Release --property:BuildProjectReferences=false -- --build
```

The release package is written to `Publish/BotSwitcher` inside this mod folder (ignored by Git).

## License

Released under the [MIT License](../../LICENSE).
