# BaroRemote design note

What was checked before and while building BaroRemote, and the decisions that follow from it.
Everything below was read in the game's source (v1.15.34.1) or measured on a Linux dedicated
server of that version. Where something was only read and not run, it says so.

## Verify first: findings

### 1. Code-mod approval

- The game tracks plugin DLLs by MD5 in `Data/approvedassemblies.xml`. Every rebuild changes the
  hash, so a rebuilt mod counts as "modified" and needs approval again.
- **Client:** if any enabled package has unapproved code, the game loads *no* regular packages
  until a human has answered the prompt. That includes BaroRemote, so on a client nothing can be
  automated before that click. (Read in source, not run.)
- **Dedicated server:** approval is skipped ("always enable mods on dedicated server since there
  is no UI"). Verified: a freshly built, never approved BaroRemote and CrewExpanded load.
- The runtime paths (`SetRegular`, `ReloadContentPackage`) do no approval check at all.

Decisions:

- The primary target is the dedicated server, where the code-mod loop needs no click.
- BaroRemote never calls the game's approve function for arbitrary packages. On a client,
  `mods_set_enabled` and `mods_reload` check approval themselves and refuse a new or modified code
  package with a message that a human must approve it in the game's mod menu.
- The one exception is the dev setting `bloat_baroremote_auto_approve_code_packages`: a list of
  package names, off by default, set by the human in the settings file, valid for packages in
  `LocalMods` only, and announced in the console on every start.

### 2. Reloading a plugin in the running game

- Plugins load into a collectible `AssemblyLoadContext`. On unload the game calls `Dispose()`,
  removes the plugin's hooks and Harmony patches and unloads the context.
- `ReloadContentPackage` re-reads `filelist.xml` and enables the package again.
- **Measured:** XML changes are picked up (item `health` 80 → 65 after `mods_reload`, 0.3 s).
- **Measured:** a rebuilt DLL is *not* picked up. After `mods_reload` the plugin's `Init()` ran
  again, but with the code the process had loaded first, three rebuilds in a row. The game loads
  the DLL by path, and the runtime appears to reuse the image it already has for that path.
- BaroRemote reloading itself works: the listener stops, the port is released, the new instance
  binds it again; `/health` answered within 0.5 s.
  The game checks whether an unloaded plugin is still held in memory and warns if so; no such
  warning appeared within 20 s of the reload.

Decision: two loops. Content mods are hot-reloaded with `mods_reload`. Code mods always get a new
process, started by `tools/barotest.sh`.

### 3. Launching without a human

- `./DedicatedServer -name ... -public false -port 27115 -queryport 27116 -nopassword -maxplayers 4`
  with stdin from `/dev/null`. No window, no menu, no click.
- The server sets its working directory to the game folder, reads the enabled mods from the
  player's `config_player.xml` and rewrites `serversettings.xml` when it quits. The script backs
  both up and restores them.
- **Measured:** 6.2 to 7.0 s from process start to `/health` ready. A sandbox round on the Dugong
  starts in about 5 s. A whole cycle (incremental build, start, round, one scenario, stop) took
  16 s.

### 4. Does the simulation tick?

- **Server:** the pre-update hook runs at 60 Hz all the time, in the lobby too. Simulated time
  is real time.
- A round on a server without clients ends itself after 120 s, because "the whole crew is down"
  is true for an empty crew. While a round started by BaroRemote has no clients, BaroRemote keeps
  the server's end-of-round timer from running out. Verified: round still alive after 141 s.
- **Client (read in source, not run):** the hook also runs while the game is paused, but the
  simulation stops when the console is open (an error opens it), in the pause menu, and when the
  window loses focus with `pauseonfocuslost` on. `game_tick` and `wait_until` detect that time
  stands still and fail after 5 s with the reason instead of hanging.

### 5. Multiplayer sync of `world_set`

- The game only sends property changes for item and item-component properties marked
  `[Editable]` (`Item.ChangePropertyEventData`). `Item.Condition` syncs by itself.
- BaroRemote sends that event where it exists. For anything else `world_set` says in its reply
  that the change is server-side only.
- The plugin's own network channel is not used: it would need BaroRemote on every client.

## Architecture

```text
agent ── HTTP ──> HttpListener (127.0.0.1) ──> McpHandler ──> job queue ──> game main thread
                  listener threads                             drained in the pre-update hook
```

- **One `HttpListener`**, bound to `127.0.0.1` and `localhost` only, default port 15702.
  `POST /mcp` (MCP, Streamable HTTP), `POST /rpc` (the same JSON-RPC methods for scripts),
  `GET /health` (readiness, no token needed).
- **MCP by hand** with `System.Text.Json`. Plain JSON replies, no SSE, no state between
  requests. Tool failures are results with `isError: true`; JSON-RPC errors are for protocol
  problems only.
- **Protocol revisions:** the endpoint serves both eras, as the specification allows.
  - *2026-07-28* (current): every request carries its version in `params._meta` and in the
    `MCP-Protocol-Version` header. Methods: `server/discover` (versions, capabilities,
    instructions), `tools/list`, `tools/call`. The `Mcp-Method` and `Mcp-Name` headers are checked
    against the body (400 with error -32020 on a mismatch); an unknown version gets 400 with
    error -32022 and the list of supported versions. Results carry `resultType: "complete"`.
    No sessions: a `Mcp-Session-Id` header is ignored.
  - *2025-11-25, 2025-06-18, 2025-03-26* (handshake): `initialize`, `notifications/initialized`
    (202), `ping`, `tools/list`, `tools/call`. A `Mcp-Session-Id` header is echoed.
  - A request is treated as 2026-07-28 when it carries the version in `_meta` or names
    2026-07-28 in the header; everything else follows the handshake rules.
  - `/rpc` accepts both forms and does not require the MCP headers. `/health` shows the last
    client and its revision. Claude Code 2.1.335 connects with 2026-07-28.
- **Threading:** listener threads never touch game objects. A call becomes a job in a
  `ConcurrentQueue`; the pre-update hook runs jobs on the main thread with a budget of 4 ms per
  frame for starting new ones. A job not started within 5 s fails with "game not ready: <state>".
  Tools that take time (`round_start`, `game_tick`, `wait_until`, `scenario_run`) are iterators
  that advance one step per game update. Debug builds assert that tool code runs on the main
  thread.
- **Lifecycle:** the listener starts in `Init()` and stops in `Dispose()`, which also removes
  the hook and the Harmony patch and fails pending jobs.
- **Access to game internals:** the mod builds against the game's publicized reference
  assemblies and declares `IgnoresAccessChecksTo`, the method the official plugin documentation
  describes. One Harmony patch (postfix on `Character.Kill`) provides death events, for which
  the game has no hook.
- **`console_exec`** calls `DebugConsole.ExecuteCommand` and returns the lines the console
  printed during the call. It is the general fallback, and it is a mutating tool. Cheat commands
  need `enablecheats` first, as in the game.

## Safety

- Listens on loopback only. Requests with an `Origin` that is not localhost get 403 (this stops
  web pages in a browser from calling the server).
- Optional bearer token (`bloat_baroremote_token`); without it in the request: 401.
- Mutating tools are refused while real players are connected, unless the host turned on
  `bloat_baroremote_allow_mutations_with_players`.
- Every mutating call is written to the game console with the plugin's prefix.
- No outbound connections, no process start, no Workshop download. The plugin reads and writes
  no files a caller names: scenarios are sent in the call.

## Not built, not verified

- **Screenshot tool:** not built.
- **Client target:** compiles for all platforms, never run. Everything client-specific in this
  note is from reading the source.
- **Real players:** the guard for mutating tools was not tested with a connected client.
- Windows and macOS builds compile but were not run.
