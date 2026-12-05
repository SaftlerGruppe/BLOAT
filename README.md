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
| *(coming soon)* | — | — | New mods will be listed here as they are added. |

## Official Barotrauma Resources

- [Barotrauma Modding Guide](https://regalis11.github.io/BaroModDoc/)
- [Barotrauma C# Plugins Guide](https://regalis11.github.io/BaroModDoc/Plugins/GettingStarted.html)
- [BaseBaroPlugin Template](https://github.com/FakeFishGames/BaseBaroPlugin)
- [Barotrauma Source Code](https://github.com/FakeFishGames/Barotrauma)
