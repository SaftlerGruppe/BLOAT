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

## Official Barotrauma Resources

- [Barotrauma Modding Guide](https://regalis11.github.io/BaroModDoc/)
- [Barotrauma C# Plugins Guide](https://regalis11.github.io/BaroModDoc/Plugins/GettingStarted.html)
- [BaseBaroPlugin Template](https://github.com/FakeFishGames/BaseBaroPlugin)
- [Barotrauma Source Code](https://github.com/FakeFishGames/Barotrauma)
