---
name: release-mods
description: >-
  Builds all BLOAT Barotrauma mods for all platforms (Windows, Linux, macOS — Client
  and Server Release builds), verifies 6-target packages, updates Steam Workshop
  descriptions (docs/WORKSHOP.md) and changelogs, and uploads updates directly to
  Steam Workshop via local steamcmd (automatically for already-published mods;
  always asking before publishing new/unpublished mods). Use this skill when the
  user asks to build, release, update, or publish mods.
---

# Release Mods (Build, Descriptions, Changelogs & Local `steamcmd` Workshop Publishing)

This skill orchestrates a complete local release pass across all buildable mods under `mods/`:

1. Discovers all mods (`csharp_plugin`, `xml_only`, or `planning_only`), their Steam Workshop publish status (`workshop.json`), and what changed since the last recorded release.
2. Builds every buildable mod in **Release** mode for **all 6 targets** (`Windows`, `Linux`, `Mac` × `Client`, `Server`) via `PluginToolbox`, and verifies `Publish/<ModName>/`.
3. Generates player-facing **Steam Workshop changelogs** for mods that changed since the last recorded release.
4. Creates `mods/<ModName>/docs/WORKSHOP.md` if missing, or updates it when user-facing features, settings, or compatibility changed.
5. **Uploads directly to Steam Workshop via local `steamcmd`**:
   - **Already-published mods (`is_published: true`)** with code/content changes or updated `docs/WORKSHOP.md`: **updated automatically** (no confirmation needed).
   - **Unpublished mods (`is_published: false`)**: **ALWAYS ask the user first** before publishing for the first time (never pass `--allow-create` without explicit user approval).
6. Deploys verified packages to Barotrauma's `LocalMods/` (preserving `steamworkshopid`) and records the new release baseline in `release-state.json`.

---

## Procedure

### Step 1: Inspect Mods, Changes & Publish Status

Run `status` to discover all mods, their versions, `is_published`/`workshop_id`, `steamcmd_available`, `steam_user_configured`, and changes since the last release:

```bash
python3 .agents/skills/release-mods/scripts/release_mods.py status
```

Review the JSON output:
- **`planning_only`** mods are skipped automatically.
- Note any mod with `has_changes: true`, `has_workshop_doc: false`, or `is_published: false`.
- If a mod has `has_changes: true` and `version_bumped: false` (and `is_initial: false`), note in your final report that `modversion` in `filelist.xml` was not bumped.

### Step 2: Build All Mods for All 6 Platforms

Run the multi-platform Release build and package verification (may need `BypassSandbox: true` for NuGet/Barotrauma references):

```bash
python3 .agents/skills/release-mods/scripts/release_mods.py build
```

(Pass `--mod <ModName>` to build a single mod.)

What this does automatically:
- Ensures `UserBuildData.props` exists for each C# plugin (copies `UserBuildData.props.example` if missing; never commit `UserBuildData.props`).
- Runs `dotnet run --project PluginToolbox -c Release --property:BuildProjectReferences=false -- --build`.
- Verifies all 6 targets (`Windows`/`Linux`/`Mac` × `Client`/`Server` with `.dll`, `.deps.json`, `.pdb`), `PluginInfo.xml`, `filelist.xml`, `Content/` (if referenced), and warns if `preview.jpg` is missing.

If any mod fails to build, stop and report the compiler/verification error before uploading or recording state.

### Step 3: Generate Changelogs (Only for Changed Mods)

For every buildable mod where `has_changes: true`:
1. Inspect the commit subjects and diff summary from `status` (and run `git log -p` / `git diff` on `mods/<ModName>/` if needed).
2. Draft concise, player-facing **Steam Workshop Change Notes** in English (grouped into **Added**, **Changed**, **Fixed** as applicable — omit empty groups). Avoid internal file/class names unless relevant to server admins or modders.
3. Save each changed mod's changenote to a temporary file (e.g. `/tmp/changenote_<ModName>.txt`) so it can be passed cleanly to `publish --changenote-file`.

### Step 4: Create or Update Workshop Descriptions (`docs/WORKSHOP.md`)

Consult [workshop-template.md](./references/workshop-template.md) for the exact Steam BBCode format.

For each buildable mod:
- **`has_workshop_doc: false`**: Read `README.md` and `filelist.xml`, create `mods/<ModName>/docs/WORKSHOP.md`, and mark as **created**.
- **`has_workshop_doc: true` AND `has_changes: true`**: Compare `docs/WORKSHOP.md` against the changes and `README.md`. Update it only if user-facing features, settings, or compatibility changed (mark as **updated**); otherwise leave untouched (**unchanged**).
- **`has_workshop_doc: true` AND `has_changes: false`**: Leave untouched (**unchanged**).

### Step 5: Publish & Update on Steam Workshop via Local `steamcmd`

#### Prerequisites check
- **Never store Steam passwords or secrets in the repo.** The script only uses your local `steamcmd` cached login session (`steamcmd +login <user> +quit`).
- If `steamcmd` is not installed (`steamcmd_available: false`), inform the user how to install it (`paru -S steamcmd` / `sudo apt install steamcmd`) and skip uploading.
- If `steam_user_configured: false`, ask the user once for their Steam login username and save it to `.agents/skills/release-mods/steam-user.local` (gitignored). If `steamcmd` has no cached local login token yet, instruct the user to run `steamcmd +login <user> +quit` once in their terminal (with Steam Guard).

#### 5a. Automatic updates for already-published mods (`is_published: true`)
For every already-published mod that has `has_changes: true` OR whose `docs/WORKSHOP.md` was created/updated:
- Run `publish` **automatically** (needs `BypassSandbox: true` for network & local Steam session):

```bash
python3 .agents/skills/release-mods/scripts/release_mods.py publish \
  --mod <ModName> \
  --changenote-file /tmp/changenote_<ModName>.txt \
  [--update-description]
```

Pass `--update-description` whenever `docs/WORKSHOP.md` was created or updated in Step 4.

#### 5b. Ask before publishing unpublished mods (`is_published: false`)
For any buildable mod where `is_published: false`:
- **NEVER publish automatically.**
- Ask the user clearly (e.g., via `ask_question`) which of the unpublished mods they want to publish to Steam Workshop right now, and with what visibility (`0` = Public, `1` = Friends-only, `2` = Hidden).
- Note if `preview.jpg` is missing (Steam Workshop requires `preview.jpg`).
- Only for the mods the user explicitly approves, run:

```bash
python3 .agents/skills/release-mods/scripts/release_mods.py publish \
  --mod <ModName> \
  --allow-create \
  --visibility <0|1|2> \
  --changenote-file /tmp/changenote_<ModName>.txt
```

This automatically captures the newly assigned Steam Workshop ID and saves it to `.agents/skills/release-mods/workshop.json`.

### Step 6: Deploy to `LocalMods` & Record Release State

1. Deploy verified packages into Barotrauma's `LocalMods/` (preserves `steamworkshopid` and picks up any newly published IDs from `workshop.json`; needs `BypassSandbox: true`):

```bash
python3 .agents/skills/release-mods/scripts/release_mods.py deploy
```

2. Record the new release baseline in `.agents/skills/release-mods/release-state.json`:

```bash
python3 .agents/skills/release-mods/scripts/release_mods.py record
```

### Step 7: Final Summary

Present a clean summary containing:
1. **Release Summary Table**: Mod, Version, Build (6 targets), Changes, Workshop Description (`Created` / `Updated` / `Unchanged`), Steam Workshop (`Updated` / `Published` / `Skipped (unpublished)` / `Unchanged` + clickable Workshop URL when published).
2. **Changelogs**: For every mod that was updated or published.
3. **Warnings / Reminders**: Any missing `preview.jpg`, unbumped `modversion`, uncommitted changes (including updated `workshop.json` / `release-state.json` / `docs/WORKSHOP.md`).
