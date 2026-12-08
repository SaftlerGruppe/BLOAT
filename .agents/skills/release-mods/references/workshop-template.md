# Steam Workshop Description Template & Style Guide

Every buildable mod in BLOAT keeps its Steam Workshop description in:

```text
mods/<ModName>/docs/WORKSHOP.md
```

Follow the exact tone and Steam BBCode structure used by `mods/CrewExpanded/docs/WORKSHOP.md` and `mods/SonarExpanded/docs/WORKSHOP.md`.

## File Structure

```markdown
# Steam Workshop description

Paste the block below into the Workshop item's description (Steam uses BBCode).
Publish from `Publish/<ModName>` (Release build, all platforms).

```text
[h1]<Human-Readable Mod Name>[/h1]
<1-2 sentence plain-English hook explaining what the mod does for players.>

[h2]<Main Feature Group>[/h2]
[list]
[*][b]<Feature>[/b]: <Concise player-facing explanation.>
[*]<Another bullet.>
[/list]

[h2]Settings[/h2]
<Only include if the mod has configurable settings. Mention whether server settings apply in multiplayer.>

[h2]Compatibility[/h2]
[list]
[*]This is a [b]C# plugin[/b] (Barotrauma's official plugin system, no LuaCs). <State accurately whether everyone on a server must subscribe, OR if it is unsynced/optional like DeathSyncFix.>
[*]<Any vanilla overrides or known mod interactions.>
[*]<Save compatibility when disabling or unsubscribing.>
[/list]

[h2]Source[/h2]
Open source (MIT): https://github.com/SaftlerGruppe/BLOAT/tree/main/mods/<ModName>
No telemetry, no network calls of its own.
```
```

## Style Rules

- **Plain, honest, player-facing English**: Explain what changes in-game without hype or internal C# class names.
- **Steam BBCode only** inside the `text` fence: use `[h1]`, `[h2]`, `[b]`, `[i]`, `[list]`, `[*]`, `[code]`. Do **not** use Markdown syntax (`#`, `**`, `- `) inside the BBCode block.
- **Accurate networking / subscription note**:
  - For synced C# plugins (most mods): `Servers cannot send plugins to players: [b]everyone on a server must subscribe[/b].`
  - For unsynced/optional C# plugins (e.g. `DeathSyncFix`): state clearly what happens when server-only, client-only, or both have it.
  - For developer tools that bind a local port (e.g. `BaroRemote`): accurately state that it opens a local-only MCP server on localhost (no external network calls or telemetry).
- **Keep it concise**: Aim for 25–55 lines of BBCode. Players scan Workshop pages quickly.
