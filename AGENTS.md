# AI Agent Instructions — BLOAT (Barotrauma Mods Parent Repository)

This repository (`SaftlerGruppe/BLOAT`) is a **public monorepo** containing multiple **Barotrauma** mods. Each mod lives in its own dedicated subdirectory under `mods/<ModName>/`.

Every AI assistant opened in this repository **MUST** strictly follow all rules below.

---

## 1. Allowed Technologies (Strict)

- **ONLY** use official Barotrauma modding methods:
  1. **Native XML** (`filelist.xml`, items, characters, events, talents, overrides, localization, etc.)
  2. **Official Barotrauma C# Plugin DLL method** (.NET 8, `IBarotraumaPlugin`, based on [`FakeFishGames/BaseBaroPlugin`](https://github.com/FakeFishGames/BaseBaroPlugin))
- **NO LuaCs**: Do **NOT** use `LuaForBarotrauma`, `CsForBarotrauma`, Lua scripts, or legacy LuaCs C# scripting under any circumstances.
- Prefer pure XML whenever a feature can be cleanly achieved without C# code; use C# DLL plugins only when XML is insufficient.

---

## 2. Security, Privacy & Code Safety (Zero Tolerance)

- **No Telemetry or Tracking**: Never add analytics, crash-reporting endpoints, update checkers that phone home, Discord webhooks, or any outbound network telemetry.
- **No Malicious or Dangerous Code Execution**: Never introduce obfuscated code, dynamic remote code loading, `Process.Start` / shell execution, arbitrary filesystem access outside sanctioned game/mod data, registry tampering, or unsafe/unnecessary reflection.
- **Immediate User Alert Rule**:
  > If you encounter **anything** suspicious during reading, reviewing, or editing — including telemetry, unexpected network requests (`HttpClient`, `WebClient`, sockets), obfuscation, dangerous system calls, or unverified precompiled binaries — **STOP immediately and inform the user clearly** with the exact file path and line numbers before proceeding.
- **Public Repo Hygiene**: Never commit secrets, personal filesystem paths (e.g. `UserBuildData.props`), or stray debug artifacts.

---

## 3. Always Verify Barotrauma Specs Online

- **Assume your training data is outdated.** Barotrauma's XML schema, C# Plugin API (`IBarotraumaPlugin`, `PluginServiceProvider`, hooks, item components, networking), and build templates evolve across updates.
- **Before writing or modifying mod code/XML**, verify current APIs, XML attributes, and conventions online using the official sources:
  - **Official Modding Documentation**: https://regalis11.github.io/BaroModDoc/
  - **Official C# Plugin Getting Started**: https://regalis11.github.io/BaroModDoc/Plugins/GettingStarted.html
  - **Official Steam Workshop Publishing Guide**: https://regalis11.github.io/BaroModDoc/Intro/Publishing.html
  - **Official Barotrauma Source Code**: https://github.com/FakeFishGames/Barotrauma
  - **Official Base Plugin Template**: https://github.com/FakeFishGames/BaseBaroPlugin
  - **Official Example Plugins**: https://github.com/FakeFishGames/ExamplesBaroPlugin

---

## 4. Repository & Mod Structure

Each mod must be self-contained in its own folder inside `mods/`:

```text
BLOAT/
├── AGENTS.md                  # AI rules (this file)
├── README.md                  # Public repository overview & mod index
├── LICENSE                    # MIT License
├── .gitignore                 # Ignores local paths (UserBuildData.props) & build outputs
└── mods/
    └── <ModName>/
        ├── README.md          # Mod description, features, compatibility, build/install notes
        ├── filelist.xml       # (XML-only mods) or inside ContentPackageBuilder/ (C# plugins)
        └── ...                # Well-organized Content/ (XML, Textures, Sounds, Texts) & C# projects
```

### Structure & Quality Standards

- **Language**: Write repository documentation, mod READMEs, code comments, and default in-game localization (`English.xml`) in **English** for Steam Workshop and public GitHub audiences.
- **Human-Readable & Clean**: Write well-formatted, clearly indented XML and C# with meaningful names and concise comments explaining *why* non-obvious logic exists.
- **Error-Free**:
  - Validate XML well-formedness (single root element, unique attributes, valid closing tags, UTF-8 encoding).
  - Always use `%ModDir%` for internal file paths (never hardcoded absolute paths).
  - Use the standardized identifier prefix **`bloat_<mod>_<name>`** (lowercase, snake_case, e.g. `bloat_medical_medkit`) for all custom XML identifiers to avoid collisions with Vanilla or other Workshop mods.
  - When overriding vanilla content, preserve required tags/attributes unless intentionally changing them.
- **C# Plugin Best Practices**:
  - Follow the official `BaseBaroPlugin` layout (`SharedProject`, `ClientProject`, `ServerProject`, `ContentPackageBuilder`, `BuildData.props`, `UserBuildData.props.example`).
  - Use `#if CLIENT` / `#if SERVER` cleanly in shared code.
  - Properly implement `Init()`, `OnContentLoaded()`, and clean up all hooks/resources in `Dispose()` to support clean plugin unloading.
  - Never commit `UserBuildData.props` (only `UserBuildData.props.example`).

---

## 5. Steam Workshop Readiness

- All mods are intended for eventual publication on the **Steam Workshop**.
- Keep `modversion` and `gameversion` in `filelist.xml` accurate.
- For C# plugin mods, Steam Workshop distribution **MUST** contain a **Release** build covering **all 6 targets** (`Windows`, `Linux`, and `Mac` — both `Client` and `Server`). Never publish a Debug build or a single-platform local build.
- **Mandatory Release & LocalMods Deployment Checklist (C# Plugins)**:
  - Local builds (`dotnet build ClientProject/LinuxClient.csproj`, etc.) only deploy the current OS folder into `Barotrauma/LocalMods/<ModName>/`, while Barotrauma's in-game Workshop uploader publishes directly from `LocalMods/<ModName>/`. Uploading a single-platform `LocalMods` folder omits the other OS binaries and causes `Failed to locate managed application` (`-2147450734`) for players on Windows/macOS.
  - Before any Workshop publish or update, build all 6 Release targets with `PluginToolbox`:
    ```bash
    dotnet run --project PluginToolbox -c Release --property:BuildProjectReferences=false -- --build
    ```
  - Verify `Publish/<ModName>/` contains `Windows/`, `Linux/`, and `Mac/` (each with `Client/` and `Server/` containing `.dll`, `.deps.json`, `.pdb`), plus `Content/`, `PluginInfo.xml`, `filelist.xml`, and `preview.jpg`.
  - Deploy `Publish/<ModName>/` into `Barotrauma/LocalMods/<ModName>/` (removing old `Windows/`, `Linux/`, `Mac/`, and `Content/` folders first so no stale Debug files remain).
  - When updating an **already-published** Workshop mod, **preserve `steamworkshopid="..."` in `LocalMods/<ModName>/filelist.xml`** (do not blindly overwrite that `filelist.xml` with the unlinked repo copy).
- Because players cannot auto-download C# plugins from servers and often audit source code on GitHub before subscribing, keep each mod's source code transparent, clean, and well-documented.

---

## 6. Testing with BaroRemote

[`mods/BaroRemote`](mods/BaroRemote/README.md) is this repository's test harness: a C# plugin that runs an MCP server inside the game (`http://127.0.0.1:15702/mcp`, localhost only), so an agent can inspect, control and test a running Barotrauma instance. **Use it to verify every mod change yourself** instead of handing the user a manual in-game test list.

- **Write a scenario for every behaviour change** in `mods/<ModName>/tests/` (format: [`mods/BaroRemote/docs/SCENARIOS.md`](mods/BaroRemote/docs/SCENARIOS.md)). Make sure it fails without your change: vanilla AI (e.g. *Cleanup Items*) can make a weak scenario pass.
- **Run scenarios with `tools/barotest.sh`** from `mods/BaroRemote/`. It builds and deploys the mod, starts a headless dedicated server, runs the scenarios, stops the server and returns the result as its exit code:
  ```bash
  tools/barotest.sh --time-scale 16 --mod <ModName> ../<ModName>/tests/*.json
  ```
- **Always run at the maximum speed: `--time-scale 16`** (1 to 16; a scenario can also set `"time_scale"`, and an agent can use the `game_time_scale` tool). Times in scenarios stay simulated seconds. Fall back to a lower scale only to diagnose a failure (a scenario close to its timeout, mod timers built on `DateTime`/`Stopwatch` instead of `Timing.TotalTime`, work on other threads, or the server's wall-clock countdowns), and state in the PR which scale the runs used.
- **A flaky scenario is a bug, not bad luck.** Barotrauma is chaotic, so mods must be robust enough to succeed every time: find out whether the mod or the scenario is fragile and fix that, instead of rerunning until it passes. Don't mark a scenario as known-failing to get a PR through.
- **One game folder runs one test at a time.** `barotest.sh` holds a lock per game folder (under `~/.cache/barotest/`) and other runs wait for it. Run long suites in the background. Use the MCP tools only against a server you started yourself (`--keep-running`, then `barotest.sh stop`), never against one another agent or the user is using.
- **Code mods need a fresh process** (`barotest.sh` handles that); XML-only changes can be hot-reloaded with `barotest.sh deploy <ModName>` and the `mods_reload` tool outside a round.
- **After every load or reload, check `logs_tail` with `min_level=error`**: a broken mod shows up there.
- **Known limits:** a headless server has no players, so bots run in simple physics and monsters stay inactive far from players; behaviour that depends on a client nearby can't be fully tested headless. MCP tool calls time out after about 60 s on the client side, so put long waits in scenarios run through `barotest.sh`. BaroRemote itself is young: if a scenario can't be made to work, it may be a BaroRemote bug; report it to the user.
- BaroRemote is a **development tool**: never add it as a dependency of another mod.
