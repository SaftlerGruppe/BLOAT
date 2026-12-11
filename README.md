# BLOAT — Barotrauma Mods Collection

A public collection of mods for [Barotrauma](https://barotraumagame.com/) by **SaftlerGruppe**, built for transparency, stability, and Steam Workshop release.

## Guiding Principles

- **Native Only (XML & Official C# Plugins):** Every mod in this repository uses only Barotrauma's native XML content packages and/or the official `.NET 8` C# plugin system (`IBarotraumaPlugin`). **No LuaCs** dependencies.
- **Open & Safe:** Zero telemetry, zero tracking, and no obfuscated code. All source code is publicly auditable right here under the [MIT License](LICENSE).
- **Clean & Maintainable:** Each mod is self-contained in its own folder under `mods/` with clean structure, readable code, and Steam Workshop compatibility in mind.

## Repository Layout

```text
BLOAT/
├── AGENTS.md        # Guidelines for AI-assisted development in this repository
├── LICENSE          # MIT License
├── README.md        # Repository overview
└── mods/            # Individual Barotrauma mods (one folder per mod)
```

## Mods

| Mod | Type | Status | Description |
| :--- | :--- | :--- | :--- |
| [CrewExpanded](mods/CrewExpanded/README.md) | C# Plugin (.NET 8) + XML | In Development | Extends AI crewmate capabilities with a modular order framework and new crew commands (logistics & EVA). |
| [BotSwitcher](mods/BotSwitcher/README.md) | C# Plugin (.NET 8) + XML | Beta | Enables campaign-safe multiplayer switching to crew bots directly from the crew list, with idle-parked player characters and host fairness rules. |
| [DeathSyncFix](mods/DeathSyncFix/README.md) | C# Plugin (.NET 8) | Untested in live play | Stops creatures in multiplayer from standing back up with a sliver of health right after being killed: the server reports the exact result of every hit, and clients stop guessing damage by themselves. |
| [SonarExpanded](mods/SonarExpanded/README.md) | C# Plugin (.NET 8) + XML | In Development (0.1.0) | Makes passive sonar a real tool: hydrophones with a waterfall display, single pings that reveal you and blind your listening, creatures the crew learns to recognise, and walls kept on screen by dead reckoning. Runs alongside Real Sonar. |
| [EngineerExpanded](mods/EngineerExpanded/README.md) | C# Plugin (.NET 8) + XML | In Development (0.4.0), interface untested in game | Replaces the repair bar of Junction Boxes with faults you diagnose and fix: breaker, housing, Multimeter readings, fuses, corrosion, loose terminals and the right tool for each. Comes with the Engineer's Field Manual, a book you read in the game. |
| [CreaturesExpanded](mods/CreaturesExpanded/README.md) | C# Plugin (.NET 8) | Planning (no mod yet) | Turns a level into a living environment: the creatures the level's events hold are placed from the start, attacks arrive from afar instead of appearing, and creatures deal with each other. Works with any creature mod. |
| [BaroRemote](mods/BaroRemote/README.md) | C# Plugin (.NET 8) | Developer tool, tested on dedicated servers and in the singleplayer client | An MCP server inside the game: lets an AI agent or a script inspect, control and test the running game, with scenario files and a headless test loop for the mods in this repository. |

## Official Barotrauma Resources

- [Barotrauma Modding Guide](https://regalis11.github.io/BaroModDoc/)
- [Barotrauma C# Plugins Guide](https://regalis11.github.io/BaroModDoc/Plugins/GettingStarted.html)
- [BaseBaroPlugin Template](https://github.com/FakeFishGames/BaseBaroPlugin)
- [Barotrauma Source Code](https://github.com/FakeFishGames/Barotrauma)
