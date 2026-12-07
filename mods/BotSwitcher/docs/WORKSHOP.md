# Steam Workshop description

Paste the block below into the Workshop item's description (Steam uses BBCode).
Publish from `Publish/BotSwitcher` (Release build, all platforms).

```text
[h1]BotSwitcher[/h1]
Brings singleplayer-style crew bot switching to multiplayer campaigns and missions. Click any crew bot in the crew list to take control of it, and click your own character to switch back.

[h2]Features[/h2]
[list]
[*][b]Crew list switching[/b]: click any crew bot on your team to control it directly — craft at fabricators, use research stations, manage bot inventory or use job-specific talents. Drag-to-reorder keeps working normally.
[*][b]Idle original character[/b]: while you control a bot, your own character stays completely still with AI disabled so it won't wander off or rearrange your inventory.
[*][b]Multiplayer lock & indicators[/b]: only genuine crew bots on your own team can be controlled (never other players or outpost NPCs). Controlled bots are locked to one player at a time, with clear crew list badges ([code][YOU][/code], [code][BOT][/code], [code][PlayerName][/code]).
[*][b]Campaign-safe auto-restore[/b]: everyone is automatically returned to their original character before campaign saves, level transitions, submarine switches, round end, disconnects or plugin unload.
[/list]

[h2]Settings[/h2]
Configurable in the in-game Mod Settings menu (in multiplayer, the server's settings apply; clients with Manage Round permission can change them): enable/disable switching, allow switching while dead or incapacitated (off by default), auto-return when the controlled bot is incapacitated (on by default), and admins-only mode (off by default).

[h2]Compatibility[/h2]
[list]
[*]This is a [b]C# plugin[/b] (Barotrauma's official plugin system, no LuaCs). Servers cannot send plugins to players: [b]everyone on a server must subscribe[/b].
[*]Does not override any vanilla XML content.
[*]Safe to disable or unsubscribe at any time — players are restored to their original characters on unload and campaign saves stay completely intact.
[/list]

[h2]Source[/h2]
Open source (MIT): https://github.com/SaftlerGruppe/BLOAT/tree/main/mods/BotSwitcher
No telemetry, no network calls of its own.
```
