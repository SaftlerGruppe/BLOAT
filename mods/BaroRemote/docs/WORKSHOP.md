# Steam Workshop description

Paste the block below into the Workshop item's description (Steam uses BBCode).
Publish from `Publish/BaroRemote` (Release build, all platforms).

```text
[h1]BaroRemote[/h1]
A developer tool for Barotrauma mod authors: an in-game MCP server that lets AI agents and scripts inspect, control and test a running game without clicking through menus.

[h2]What it does[/h2]
[list]
[*][b]Local MCP & JSON-RPC server[/b]: hosts [code]http://127.0.0.1:15702/mcp[/code] (and [code]/rpc[/code], [code]/health[/code]) while the mod is enabled, exposing 25 tools.
[*][b]World & round control[/b]: start and end rounds, lock submarine drift, pick bot jobs, inspect/edit/spawn/remove entities, issue crew orders and run console commands.
[*][b]Faster-than-real-time testing[/b]: scale simulation speed from 1x to 16x with [code]game_time_scale[/code] or scenario files so automated tests finish in seconds.
[*][b]Mod management & hot reload[/b]: list mods, toggle packages, reload XML content mods without restarting, and temporarily override other mods' settings during tests.
[*][b]Scenario runner & observation[/b]: run JSON test scenarios with log error/warning capture, event polling, and read-only round event/monster inspection ([code]events_list[/code]), or automate the full build-deploy-test loop with [code]tools/barotest.sh[/code].
[/list]

[h2]Settings[/h2]
Configured in [code]ModData/BaroRemote/BaroRemoteSettings.xml[/code]: localhost port (default [code]15702[/code]), optional Bearer token, allowing state-changing calls while real players are connected (off by default), and optional local-only auto-approval for client development.

[h2]Safety & Compatibility[/h2]
[list]
[*]This is a [b]C# plugin[/b] (Barotrauma's official plugin system, no LuaCs) intended for [b]development machines[/b], not public servers.
[*]Opens a [b]local-only[/b] HTTP server bound strictly to [code]127.0.0.1[/code] (localhost). Rejects browser cross-origin requests and refuses mutating calls while real players are connected unless explicitly enabled.
[*]No telemetry, no external network calls, no process launching and no arbitrary file access.
[*]Tested on Linux and Windows dedicated servers, and in the game client in singleplayer (a round started by the agent, played by bots and watched from the free camera).
[/list]

[h2]Source[/h2]
Open source (MIT): https://github.com/SaftlerGruppe/BLOAT/tree/main/mods/BaroRemote
No telemetry, no external network calls of its own.
```
