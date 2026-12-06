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
