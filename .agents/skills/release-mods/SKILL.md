---
name: release-mods
description: >-
  Builds all BLOAT Barotrauma mods for all platforms (Windows, Linux, macOS — Client
  and Server Release builds), verifies 6-target packages, generates Steam Workshop
  changelogs for mods that changed since the last release, and creates or updates
  per-mod Steam Workshop descriptions (docs/WORKSHOP.md) when needed. Use this skill
  when the user asks to build all mods, prepare a release, generate changelogs, or
  update/create Steam Workshop descriptions.
---

# Release Mods (Multi-Platform Build, Changelogs & Workshop Descriptions)

This skill orchestrates a full release pass across all buildable mods under `mods/`:

1. Discovers all mods (`csharp_plugin`, `xml_only`, or `planning_only`) and checks what changed since the last recorded release.
2. Builds every buildable mod in **Release** mode for **all 6 targets** (`Windows`, `Linux`, `Mac` × `Client`, `Server`) via `PluginToolbox`, and verifies the output in `Publish/<ModName>/`.
3. Generates a **Steam Workshop changelog** for each mod that has changes since the last recorded state (omitting unchanged mods).
4. Creates `mods/<ModName>/docs/WORKSHOP.md` if it does not exist yet, or updates it if features/settings/compatibility changed — and outputs the BBCode description **only** for mods whose description was created or modified.
5. Optionally deploys verified `Publish/<ModName>/` packages into Barotrauma's `LocalMods/` while preserving `steamworkshopid`.

---

## Procedure

### Step 1: Inspect Mods and Change Status

Run the helper script in `status` mode to discover all mods, their current `modversion`/`gameversion`, whether `docs/WORKSHOP.md` and `preview.jpg` exist, and what changed since the last recorded release:

```bash
python3 .agents/skills/release-mods/scripts/release_mods.py status
```

Review the JSON output carefully:
- **`planning_only`** mods (no `PluginToolbox/` and no `filelist.xml`) are skipped automatically.
- Note any mod with `has_changes: true` or `has_workshop_doc: false`.
- If a mod has `has_changes: true` and `version_bumped: false` (and `is_initial: false`), note in your final report that `modversion` in `filelist.xml` was not bumped since the last recorded release.

### Step 2: Build All Mods for All Platforms

Run the multi-platform Release build and package verification:

```bash
python3 .agents/skills/release-mods/scripts/release_mods.py build
```

(To build a single mod, pass `--mod <ModName>`.)

What this does automatically:
- For each C# plugin mod, ensures `UserBuildData.props` exists (copies `UserBuildData.props.example` if missing; never commit `UserBuildData.props`).
- Runs `dotnet run --project PluginToolbox -c Release --property:BuildProjectReferences=false -- --build`.
- Verifies `Publish/<ModName>/` contains `Windows/`, `Linux/`, and `Mac/` (each with `Client/` and `Server/` containing `.dll`, `.deps.json`, `.pdb`), plus `PluginInfo.xml`, `filelist.xml`, and `Content/` (if referenced in `filelist.xml`).
- For XML-only mods, validates well-formedness of all `.xml` files.
- Warns if `preview.jpg` is missing (required for Steam Workshop upload).

If any mod fails to build, stop and report the exact compiler/verification error before recording state.

### Step 3: Generate Changelogs (Only for Changed Mods)

For every buildable mod where `has_changes: true`:
1. Inspect the commit subjects and diff summary returned by `status` (and run `git log -p` or `git diff` on `mods/<ModName>/` if more detail is needed to write accurate player-facing notes).
2. Draft a concise, player-facing **Steam Workshop Change Notes** section in English (grouped into **Added**, **Changed**, **Fixed** as applicable — omit empty groups). Avoid internal file/class names unless relevant to server admins or modders.
3. For mods with `has_changes: false`, do **not** generate a changelog; simply list them as unchanged in the summary table.

### Step 4: Create or Update Workshop Descriptions (`docs/WORKSHOP.md`)

Consult [workshop-template.md](./references/workshop-template.md) for the exact Steam BBCode format used across BLOAT.

For each buildable mod:
- **Case A — `mods/<ModName>/docs/WORKSHOP.md` does NOT exist yet (`has_workshop_doc: false`)**:
  1. Read `mods/<ModName>/README.md`, `filelist.xml`, and any relevant docs/settings files.
  2. Create `mods/<ModName>/docs/WORKSHOP.md` following [workshop-template.md](./references/workshop-template.md).
  3. Mark this mod's description as **created** so it will be printed in the final output.
- **Case B — `mods/<ModName>/docs/WORKSHOP.md` exists AND `has_changes: true`**:
  1. Read `mods/<ModName>/docs/WORKSHOP.md` and compare it against the mod's changes and `README.md`.
  2. If user-facing features, settings, compatibility notes, or status changed, update `mods/<ModName>/docs/WORKSHOP.md` and mark it as **updated**.
  3. If the changes are purely internal refactors or minor bugfixes that do not affect the description, leave `mods/<ModName>/docs/WORKSHOP.md` untouched and mark it as **unchanged**.
- **Case C — `mods/<ModName>/docs/WORKSHOP.md` exists AND `has_changes: false`**:
  - Skip. Mark as **unchanged**.

### Step 5: Optional Deployment to `LocalMods`

Only if the user asked to deploy to Barotrauma's `LocalMods` (or wants to upload to Steam Workshop right away):

```bash
python3 .agents/skills/release-mods/scripts/release_mods.py deploy
```

Note: Because Barotrauma's `LocalMods` folder is usually outside the workspace (e.g., `~/.local/share/Steam/...`), this step may require running outside the sandbox. The script cleans old `Windows/`, `Linux/`, `Mac/`, and `Content/` folders and **preserves `steamworkshopid="..."`** in any existing `LocalMods/<ModName>/filelist.xml`.

### Step 6: Record Release State

Once builds succeed and any `docs/WORKSHOP.md` updates are written, record the new baseline so subsequent runs only report new changes:

```bash
python3 .agents/skills/release-mods/scripts/release_mods.py record
```

This updates `.agents/skills/release-mods/release-state.json` with each buildable mod's latest non-`WORKSHOP.md` commit and `modversion`.

### Step 7: Final Output Format

Present a clean summary to the user containing:
1. **Build Summary Table**: Mod, Type, Version, Build Status (all 6 targets), `preview.jpg` status, Changes (`Changed` / `Initial` / `Unchanged`), Workshop Description (`Created` / `Updated` / `Unchanged`).
2. **Changelogs**: Only for mods with changes (ready to copy-paste into Steam Workshop Change Notes).
3. **Workshop Descriptions (BBCode)**: Only for mods whose `docs/WORKSHOP.md` was **created** or **updated** in this run (with the full fenced BBCode block ready to copy-paste into Steam Workshop, plus a 1-line note on what changed if updated).
4. **Warnings / Reminders**: Any missing `preview.jpg`, unbumped `modversion`, or uncommitted files.
