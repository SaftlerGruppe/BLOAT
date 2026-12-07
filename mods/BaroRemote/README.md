# BaroRemote

**BaroRemote** is a developer tool for [Barotrauma](https://barotraumagame.com/) mod authors: an
[MCP](https://modelcontextprotocol.io/) server that runs inside the game. An AI agent (or a
script) connects to it and inspects, controls and tests the running game, so a mod can be
changed, built, started and tested without a human clicking through menus.

> Built exclusively with Barotrauma's official C# Plugin API (`IBarotraumaPlugin`). **No LuaCs
> required.** Nothing but the mod is installed: the plugin itself is the server.

**Status:** version 0.1.0. Tested on a Linux dedicated server (game 1.15.34.1). The client build
compiles but has not been run. Not on the Steam Workshop.

**This mod is for development machines.** It gives whoever can reach its port on your computer
control over the running game. It listens on localhost only; see [Safety](#safety).

## What it does

- Hosts `http://127.0.0.1:15702/mcp` while the mod is enabled. 18 tools:

  | Area | Tools |
  | --- | --- |
  | State and world | `game_state`, `world_list`, `world_get`, `world_set`, `world_spawn`, `world_remove`, `character_order`, `console_exec` |
  | Rounds and time | `round_start`, `round_end`, `game_tick`, `wait_until` |
  | Observation | `events_poll`, `logs_tail` |
  | Mods | `mods_list`, `mods_set_enabled`, `mods_reload` |
  | Tests | `scenario_run` |

- Every tool describes itself in `tools/list`; the server's `instructions` explain the workflow
  to the agent.
- `tools/barotest.sh` is the whole test loop for the shell: build, deploy, start a headless
  server, run scenario files, report, stop. Its exit code is the result.

The design and what was verified in the game's source are in [docs/DESIGN.md](docs/DESIGN.md).
The scenario file format is in [docs/SCENARIOS.md](docs/SCENARIOS.md).

## Setup

1. Copy `UserBuildData.props.example` to `UserBuildData.props` and point `ModDeployDir` at the
   `LocalMods` folder of your Barotrauma installation. (The file is ignored by Git.)
2. Build and deploy:

   ```bash
   dotnet build ServerProject/LinuxServer.csproj
   ```

   `barotest.sh` does this by itself. For the game client, build
   `ClientProject/LinuxClient.csproj` (or the Windows/Mac project) and enable *BaroRemote* in the
   game's mod menu.
3. Run the examples:

   ```bash
   tools/barotest.sh tests/vanilla_item_condition.json tests/vanilla_monster_dies.json tests/vanilla_bot_repairs.json
   ```

When the mod loads, it prints its addresses and the command to connect an agent to the game
console.

## Connecting an agent

Claude Code:

```bash
claude mcp add --transport http barotrauma http://127.0.0.1:15702/mcp
```

Clients that only speak stdio can go through a bridge such as `npx mcp-remote http://127.0.0.1:15702/mcp`.

Scripts can post the same JSON-RPC to `/rpc`:

```bash
curl -s -H 'Content-Type: application/json' -d '{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"game_state","arguments":{}}}' http://127.0.0.1:15702/rpc
```

`GET /health` says whether the game is ready to take calls.

The server speaks MCP revision 2026-07-28 (stateless, `server/discover`) and the handshake
revisions 2025-11-25, 2025-06-18 and 2025-03-26, over Streamable HTTP with plain JSON replies (no
event streams).

## The two test loops

### Content mods (XML): hot reload

Start a server once and leave it running:

```bash
tools/barotest.sh --keep-running --mod MyXmlMod
```

Then, as often as needed:

1. Edit the XML in the repository (`mods/MyXmlMod`).
2. Copy it to the game: `tools/barotest.sh deploy MyXmlMod`
3. Call `mods_reload` (outside a round) and read the errors it returns.
4. Run a scenario or start a round.

Deploy and reload together take under a second. Stop the server with `tools/barotest.sh stop`.
Do not edit the copy in `LocalMods`: `stop` replaces it with what was there before the run.

If the changed XML does not load, the game disables the package and `mods_reload` returns the
errors. Fix the file and call `mods_reload` again: the package is enabled again when it loads.

### Code mods (C#): restart

A rebuilt DLL only takes effect in a new process (see the design note), so the loop restarts the
server every time:

```bash
tools/barotest.sh --mod CrewExpanded ../CrewExpanded/tests/loaditems_refills_oxygen_tank.json
```

This builds BaroRemote and the mod (Linux server, Debug), deploys both, starts the server with
exactly these mods, checks that they loaded, runs the scenarios and stops the server. Measured:
about 7 s until the server is ready, 16 s for a whole run with one short scenario.

A dedicated server loads code mods without the approval prompt, so no click is needed.

### What the script changes, and puts back

- `config_player.xml` (the enabled mods) and `serversettings.xml` in the game folder are backed
  up before the run and restored after it.
- A mod given with `--mod` is deployed over `LocalMods/<Name>`. If that folder existed (for
  example the release build of a published mod), it is set aside and put back when the server
  stops.
- Logs, build output and reports are in `tools/.run/` (ignored by Git).

Exit codes: `0` all scenarios passed, `1` a scenario or a mod failed, `2` the run itself failed
(build error, server did not start). A mod that fails to load (broken XML, an exception in
`Init`) is reported with the game's error text and makes the run fail; it does not hang. A server
that is not ready in time (`--start-timeout`, default 120 s) is stopped and its log is printed.

`tools/barotest.sh --help` lists all options. The script needs `bash`, `curl`, `python3` and
`dotnet`. There is no PowerShell version yet.

## Settings

The settings file is `ModData/BaroRemote/BaroRemoteSettings.xml` in the game's save folder
(Linux: `~/.local/share/Daedalic Entertainment GmbH/Barotrauma/`). It is read when the mod loads.

```xml
<?xml version="1.0" encoding="utf-8"?>
<Settings>
  <Setting identifier="bloat_baroremote_port" value="15702" />
  <Setting identifier="bloat_baroremote_token" value="" />
  <Setting identifier="bloat_baroremote_allow_mutations_with_players" value="false" />
  <Setting identifier="bloat_baroremote_auto_approve_code_packages" value="" />
</Settings>
```

| Setting | Default | |
| --- | --- | --- |
| `bloat_baroremote_port` | 15702 | Port on 127.0.0.1. |
| `bloat_baroremote_token` | empty | If set, every request except `/health` needs `Authorization: Bearer <token>`. |
| `bloat_baroremote_allow_mutations_with_players` | off | Allows tools that change the game while real players are connected. Also in the game's mod settings. |
| `bloat_baroremote_auto_approve_code_packages` | empty | **Development only, client only.** See below. |

### Code-mod approval

The game asks a human to approve every new or changed code mod on a client. BaroRemote does not
get around that: on a client, `mods_set_enabled` and `mods_reload` refuse such a package and tell
the agent that a human has to approve it in the game's mod menu.

For a development machine there is `bloat_baroremote_auto_approve_code_packages`: a
comma-separated list of package names that BaroRemote may enable without that approval. It only
applies to packages in `LocalMods`, it is empty by default, only the settings file can change
it, and the mod announces it in the console on every start while it is set. On a dedicated
server it has no effect, because the server never asks.

## Safety

- The server binds to `127.0.0.1` only. It cannot be reached from the network.
- Requests from web pages are refused (any `Origin` other than localhost gets 403).
- An optional token protects against other local users and programs.
- Tools that change the game are refused while real players are connected, unless the host
  turned that on.
- Every changing call is written to the game console, prefixed `[BaroRemote]`.
- No telemetry, no outbound connections, no process start, no Workshop downloads. The plugin
  reads and writes no files a caller names: scenarios are sent in the call.

## Things to know

- **Reloading or disabling BaroRemote itself:** the reply is sent first, the change is applied
  on the next frame, and the connection drops. After a reload, poll `/health` until it answers
  (well under a second in tests). Disabling needs `allow_disable_self` and ends the session.
- **`console_exec`** runs a console command through the game's own command handler and returns
  what the console printed. Cheat commands need `enablecheats` first.
- **`world_set` in multiplayer** reaches clients only for properties the game itself syncs
  (item condition, and item properties that are editable in the submarine editor). For others
  the reply says the change is server-side only.
- **Empty server:** a round on a server without players would end after two minutes. BaroRemote
  keeps rounds it started alive.
- **Client:** the simulation stops while the console is open, in the pause menu, or when the
  window is not focused (`pauseonfocuslost`). The time tools report that instead of hanging.
- Mod changes made through the tools last until the game exits. They are not written to the
  game's config.
- There is no screenshot tool.

## Layout

```text
BaroRemote/
├── SharedProject/SharedSource/
│   ├── Plugin.cs          # Init/Dispose, pre-update hook
│   ├── Core/              # settings, main-thread job queue, game state
│   ├── Http/              # HttpListener, MCP/JSON-RPC handling, instructions for the agent
│   ├── Tools/             # the tools
│   └── Testing/           # log capture, events, conditions, scenario runner
├── ClientProject/, ServerProject/   # per-target parts
├── ContentPackageBuilder/           # filelist.xml, PluginInfo.xml
├── tests/                 # example scenarios
├── tools/                 # barotest.sh, report.py
└── docs/                  # DESIGN.md, SCENARIOS.md
```

## Build for release

```bash
dotnet run --project PluginToolbox -c Release --property:BuildProjectReferences=false -- --build
```

builds all six targets into `Publish/BaroRemote/`. There is no `preview.jpg` yet, which a
Workshop upload would need.
