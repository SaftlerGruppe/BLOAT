#!/usr/bin/env python3
"""Build, verify, diff-check, publish via local steamcmd, deploy, and record release state for BLOAT Barotrauma mods."""

from __future__ import annotations

import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
from dataclasses import asdict, dataclass, field
from pathlib import Path
from typing import Any

PLATFORMS = ("Windows", "Linux", "Mac")
SIDES = ("Client", "Server")
STATE_REL_PATH = Path(".agents/skills/release-mods/release-state.json")
WORKSHOP_REL_PATH = Path(".agents/skills/release-mods/workshop.json")
STEAM_USER_REL_PATH = Path(".agents/skills/release-mods/steam-user.local")
DEFAULT_APP_ID = 602960


@dataclass
class ModInfo:
    folder: str
    mod_name: str
    kind: str  # "csharp_plugin" | "xml_only" | "planning_only"
    modversion: str | None = None
    gameversion: str | None = None
    uses_content_dir: bool = False
    has_workshop_doc: bool = False
    has_preview_jpg: bool = False
    has_user_build_props: bool = False
    workshop_id: str | None = None
    is_published: bool = False
    is_initial: bool = False
    has_changes: bool = False
    version_bumped: bool = False
    last_recorded_version: str | None = None
    last_recorded_commit: str | None = None
    latest_commit: str | None = None
    commits_since_last: list[dict[str, str]] = field(default_factory=list)
    diff_stat: str = ""
    dirty_files: list[str] = field(default_factory=list)
    dirty_workshop_only: bool = False


def get_repo_root() -> Path:
    res = subprocess.run(
        ["git", "rev-parse", "--show-toplevel"],
        capture_output=True,
        text=True,
        check=True,
    )
    return Path(res.stdout.strip())


def run_git(repo_root: Path, args: list[str], check: bool = True) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        ["git", *args],
        cwd=repo_root,
        capture_output=True,
        text=True,
        check=check,
    )


def load_state(repo_root: Path) -> dict[str, dict[str, Any]]:
    state_path = repo_root / STATE_REL_PATH
    if not state_path.exists():
        return {}
    return json.loads(state_path.read_text(encoding="utf-8"))


def save_state(repo_root: Path, state: dict[str, dict[str, Any]]) -> None:
    state_path = repo_root / STATE_REL_PATH
    state_path.parent.mkdir(parents=True, exist_ok=True)
    state_path.write_text(json.dumps(state, indent=2, sort_keys=True) + "\n", encoding="utf-8")


def load_workshop_config(repo_root: Path) -> dict[str, Any]:
    path = repo_root / WORKSHOP_REL_PATH
    if not path.exists():
        return {"app_id": DEFAULT_APP_ID, "mods": {}}
    return json.loads(path.read_text(encoding="utf-8"))


def save_workshop_config(repo_root: Path, cfg: dict[str, Any]) -> None:
    path = repo_root / WORKSHOP_REL_PATH
    path.parent.mkdir(parents=True, exist_ok=True)
    # Keep mods sorted alphabetically
    cfg["mods"] = dict(sorted(cfg.get("mods", {}).items(), key=lambda kv: kv[0].lower()))
    path.write_text(json.dumps(cfg, indent=2) + "\n", encoding="utf-8")


def resolve_steam_user(repo_root: Path, cli_user: str | None) -> str | None:
    if cli_user and cli_user.strip():
        return cli_user.strip()
    env_user = os.environ.get("STEAM_USER", "").strip()
    if env_user:
        return env_user
    local_file = repo_root / STEAM_USER_REL_PATH
    if local_file.is_file():
        val = local_file.read_text(encoding="utf-8").strip()
        if val:
            return val
    return None


def parse_build_data_mod_name(mod_dir: Path, fallback: str) -> str:
    props = mod_dir / "BuildData.props"
    if not props.exists():
        return fallback
    try:
        tree = ET.parse(props)
        elem = tree.find(".//ModName")
        if elem is not None and elem.text and elem.text.strip():
            return elem.text.strip()
    except ET.ParseError:
        pass
    return fallback


def parse_filelist(filelist_path: Path) -> tuple[str | None, str | None, str | None, bool]:
    tree = ET.parse(filelist_path)
    root = tree.getroot()
    display_name = root.attrib.get("name")
    modversion = root.attrib.get("modversion")
    gameversion = root.attrib.get("gameversion")
    raw = filelist_path.read_text(encoding="utf-8")
    uses_content = "%ModDir%/Content/" in raw or "%ModDir%\\Content\\" in raw
    return display_name, modversion, gameversion, uses_content


def commit_exists(repo_root: Path, sha: str) -> bool:
    res = run_git(repo_root, ["cat-file", "-e", f"{sha}^{{commit}}"], check=False)
    return res.returncode == 0


def get_latest_mod_commit(repo_root: Path, folder: str) -> str | None:
    rel = f"mods/{folder}"
    exclude = f":(exclude)mods/{folder}/docs/WORKSHOP.md"
    res = run_git(
        repo_root,
        ["log", "-n", "1", "--format=%H", "--", rel, exclude],
        check=False,
    )
    sha = res.stdout.strip()
    return sha or None


def read_mod_deploy_dir(mod_dir: Path) -> Path | None:
    props = mod_dir / "UserBuildData.props"
    if not props.is_file():
        return None
    try:
        tree = ET.parse(props)
        elem = tree.find(".//ModDeployDir")
        if elem is None or not elem.text or not elem.text.strip():
            return None
        raw = elem.text.strip()
        raw = raw.replace("$(MSBuildThisFileDirectory)", str(mod_dir) + "/")
        return Path(raw).expanduser().resolve()
    except ET.ParseError:
        return None


def extract_steam_workshop_id(filelist_path: Path) -> str | None:
    if not filelist_path.is_file():
        return None
    try:
        text = filelist_path.read_text(encoding="utf-8")
    except OSError:
        return None
    m = re.search(r'steamworkshopid="([^"]+)"', text)
    return m.group(1).strip() if m and m.group(1).strip() else None


def inject_steam_workshop_id(filelist_path: Path, workshop_id: str) -> None:
    text = filelist_path.read_text(encoding="utf-8")
    if re.search(r'steamworkshopid="[^"]*"', text, flags=re.IGNORECASE):
        text = re.sub(r'steamworkshopid="[^"]*"', f'steamworkshopid="{workshop_id}"', text, count=1, flags=re.IGNORECASE)
    else:
        text = re.sub(r"(<contentpackage\b)", rf'\1 steamworkshopid="{workshop_id}"', text, count=1, flags=re.IGNORECASE)
    filelist_path.write_text(text, encoding="utf-8")


def resolve_workshop_id(mod_dir: Path, folder: str, mod_name: str, workshop_cfg: dict[str, Any]) -> str | None:
    entry = workshop_cfg.get("mods", {}).get(folder) or {}
    wid = (entry.get("workshop_id") or "").strip()
    if wid:
        return wid
    # Fallback: check LocalMods/<mod_name>/filelist.xml if accessible
    deploy_root = read_mod_deploy_dir(mod_dir)
    if deploy_root is not None:
        detected = extract_steam_workshop_id(deploy_root / mod_name / "filelist.xml")
        if detected:
            return detected
    return None


def discover_mods(repo_root: Path, filter_mods: set[str] | None = None) -> list[ModInfo]:
    mods_dir = repo_root / "mods"
    state = load_state(repo_root)
    workshop_cfg = load_workshop_config(repo_root)
    results: list[ModInfo] = []

    if not mods_dir.exists():
        return results

    for entry in sorted(mods_dir.iterdir(), key=lambda p: p.name.lower()):
        if not entry.is_dir() or entry.name.startswith("."):
            continue
        if filter_mods and entry.name not in filter_mods:
            continue

        folder = entry.name
        toolbox = entry / "PluginToolbox"
        cs_filelist = entry / "ContentPackageBuilder" / "filelist.xml"
        xml_filelist = entry / "filelist.xml"

        if toolbox.is_dir() and cs_filelist.is_file():
            kind = "csharp_plugin"
            filelist_path = cs_filelist
        elif xml_filelist.is_file():
            kind = "xml_only"
            filelist_path = xml_filelist
        else:
            kind = "planning_only"
            filelist_path = None

        mod_name = parse_build_data_mod_name(entry, folder)
        modversion = None
        gameversion = None
        uses_content = False
        if filelist_path is not None:
            _, modversion, gameversion, uses_content = parse_filelist(filelist_path)

        workshop_id = resolve_workshop_id(entry, folder, mod_name, workshop_cfg) if kind != "planning_only" else None

        info = ModInfo(
            folder=folder,
            mod_name=mod_name,
            kind=kind,
            modversion=modversion,
            gameversion=gameversion,
            uses_content_dir=uses_content,
            has_workshop_doc=(entry / "docs" / "WORKSHOP.md").is_file(),
            has_preview_jpg=(entry / "preview.jpg").is_file(),
            has_user_build_props=(entry / "UserBuildData.props").is_file(),
            workshop_id=workshop_id,
            is_published=bool(workshop_id),
        )

        if kind != "planning_only":
            populate_git_status(repo_root, info, state.get(folder))

        results.append(info)

    return results


def populate_git_status(repo_root: Path, info: ModInfo, state_entry: dict[str, Any] | None) -> None:
    rel = f"mods/{info.folder}"
    exclude = f":(exclude)mods/{info.folder}/docs/WORKSHOP.md"
    info.latest_commit = get_latest_mod_commit(repo_root, info.folder)

    # Check uncommitted working tree changes for this mod
    st = run_git(repo_root, ["status", "--porcelain", "--", rel], check=False)
    dirty_all = [line[3:].strip() for line in st.stdout.splitlines() if line.strip()]
    workshop_rel = f"mods/{info.folder}/docs/WORKSHOP.md"
    dirty_non_workshop = [f for f in dirty_all if f != workshop_rel]
    info.dirty_files = dirty_non_workshop
    info.dirty_workshop_only = bool(dirty_all) and not dirty_non_workshop

    last_commit = state_entry.get("commit") if state_entry else None
    last_version = state_entry.get("version") if state_entry else None
    info.last_recorded_commit = last_commit
    info.last_recorded_version = last_version

    if last_commit and commit_exists(repo_root, last_commit):
        info.is_initial = False
        info.version_bumped = bool(info.modversion and last_version and info.modversion != last_version)
        log_res = run_git(
            repo_root,
            ["log", "--format=%H\t%s", f"{last_commit}..HEAD", "--", rel, exclude],
            check=False,
        )
        commits = []
        for line in log_res.stdout.splitlines():
            if "\t" in line:
                sha, subj = line.split("\t", 1)
                commits.append({"commit": sha[:8], "subject": subj})
        info.commits_since_last = commits

        diff_res = run_git(
            repo_root,
            ["diff", "--stat", f"{last_commit}..HEAD", "--", rel, exclude],
            check=False,
        )
        info.diff_stat = diff_res.stdout.strip()
        info.has_changes = bool(commits) or bool(dirty_non_workshop)
    else:
        info.is_initial = True
        info.version_bumped = False
        log_res = run_git(
            repo_root,
            ["log", "-n", "30", "--format=%H\t%s", "--", rel, exclude],
            check=False,
        )
        commits = []
        for line in log_res.stdout.splitlines():
            if "\t" in line:
                sha, subj = line.split("\t", 1)
                commits.append({"commit": sha[:8], "subject": subj})
        info.commits_since_last = commits
        info.has_changes = True


def verify_csharp_publish(mod_dir: Path, info: ModInfo) -> tuple[bool, list[str], list[str]]:
    errors: list[str] = []
    warnings: list[str] = []
    pub_dir = mod_dir / "Publish" / info.mod_name

    if not pub_dir.is_dir():
        return False, [f"Publish directory missing: {pub_dir}"], warnings

    for req_file in ("PluginInfo.xml", "filelist.xml"):
        p = pub_dir / req_file
        if not p.is_file():
            errors.append(f"Missing {req_file} in {pub_dir}")
        else:
            try:
                ET.parse(p)
            except ET.ParseError as exc:
                errors.append(f"Malformed XML in {p}: {exc}")

    for platform in PLATFORMS:
        for side in SIDES:
            target_dir = pub_dir / platform / side
            if not target_dir.is_dir():
                errors.append(f"Missing target directory: {platform}/{side}")
                continue
            files = [f.name for f in target_dir.iterdir() if f.is_file()]
            for ext in (".dll", ".deps.json", ".pdb"):
                if not any(name.endswith(ext) for name in files):
                    errors.append(f"Missing {ext} in {platform}/{side}")

    if info.uses_content_dir:
        content_dir = pub_dir / "Content"
        if not content_dir.is_dir() or not any(content_dir.rglob("*")):
            errors.append(f"Expected non-empty Content/ directory in {pub_dir}")

    if not (pub_dir / "preview.jpg").is_file():
        warnings.append("preview.jpg is missing (required before Steam Workshop upload)")

    return len(errors) == 0, errors, warnings


def verify_xml_mod(mod_dir: Path) -> tuple[bool, list[str], list[str]]:
    errors: list[str] = []
    warnings: list[str] = []
    for xml_file in sorted(mod_dir.rglob("*.xml")):
        try:
            ET.parse(xml_file)
        except ET.ParseError as exc:
            errors.append(f"Malformed XML in {xml_file.relative_to(mod_dir)}: {exc}")
    if not (mod_dir / "preview.jpg").is_file():
        warnings.append("preview.jpg is missing (required before Steam Workshop upload)")
    return len(errors) == 0, errors, warnings


def cmd_status(repo_root: Path, filter_mods: set[str] | None) -> int:
    mods = discover_mods(repo_root, filter_mods)
    payload = {
        "repo_root": str(repo_root),
        "state_file": str(STATE_REL_PATH),
        "workshop_file": str(WORKSHOP_REL_PATH),
        "steamcmd_available": bool(shutil.which("steamcmd")),
        "steam_user_configured": bool(resolve_steam_user(repo_root, None)),
        "mods": [asdict(m) for m in mods],
    }
    print(json.dumps(payload, indent=2))
    return 0


def cmd_build(repo_root: Path, filter_mods: set[str] | None) -> int:
    mods = discover_mods(repo_root, filter_mods)
    any_failed = False
    summary: list[dict[str, Any]] = []

    for mod in mods:
        if mod.kind == "planning_only":
            print(f"[SKIP] {mod.folder}: planning only (no buildable mod)")
            continue

        mod_dir = repo_root / "mods" / mod.folder
        if mod.kind == "csharp_plugin":
            user_props = mod_dir / "UserBuildData.props"
            example_props = mod_dir / "UserBuildData.props.example"
            if not user_props.exists():
                if example_props.exists():
                    shutil.copy2(example_props, user_props)
                    print(f"[INFO] {mod.folder}: copied UserBuildData.props.example -> UserBuildData.props (gitignored)")
                else:
                    print(f"[FAIL] {mod.folder}: missing UserBuildData.props and UserBuildData.props.example", file=sys.stderr)
                    any_failed = True
                    summary.append({"mod": mod.folder, "ok": False, "errors": ["Missing UserBuildData.props"]})
                    continue

            print(f"[BUILD] {mod.folder} (v{mod.modversion}) — building all 6 Release targets via PluginToolbox...")
            proc = subprocess.run(
                [
                    "dotnet",
                    "run",
                    "--project",
                    "PluginToolbox",
                    "-c",
                    "Release",
                    "--property:BuildProjectReferences=false",
                    "--",
                    "--build",
                ],
                cwd=mod_dir,
                capture_output=True,
                text=True,
            )
            if proc.returncode != 0 or "One of the projects failed to build" in proc.stdout or "One of the projects failed to build" in proc.stderr:
                print(f"[FAIL] {mod.folder}: PluginToolbox build failed!", file=sys.stderr)
                if proc.stdout.strip():
                    print(proc.stdout.strip(), file=sys.stderr)
                if proc.stderr.strip():
                    print(proc.stderr.strip(), file=sys.stderr)
                any_failed = True
                summary.append({"mod": mod.folder, "ok": False, "errors": ["PluginToolbox build failed"]})
                continue

            ok, errors, warnings = verify_csharp_publish(mod_dir, mod)
            for w in warnings:
                print(f"[WARN] {mod.folder}: {w}")
            if not ok:
                for e in errors:
                    print(f"[FAIL] {mod.folder}: {e}", file=sys.stderr)
                any_failed = True
            else:
                print(f"[OK]   {mod.folder}: verified all 6 Release targets in Publish/{mod.mod_name}/")
            summary.append({"mod": mod.folder, "ok": ok, "errors": errors, "warnings": warnings})

        elif mod.kind == "xml_only":
            ok, errors, warnings = verify_xml_mod(mod_dir)
            for w in warnings:
                print(f"[WARN] {mod.folder}: {w}")
            if not ok:
                for e in errors:
                    print(f"[FAIL] {mod.folder}: {e}", file=sys.stderr)
                any_failed = True
            else:
                print(f"[OK]   {mod.folder}: verified XML-only mod")
            summary.append({"mod": mod.folder, "ok": ok, "errors": errors, "warnings": warnings})

    print("\n--- BUILD SUMMARY ---")
    print(json.dumps(summary, indent=2))
    return 1 if any_failed else 0


def extract_bbcode_description(workshop_md: Path) -> str | None:
    if not workshop_md.is_file():
        return None
    text = workshop_md.read_text(encoding="utf-8")
    match = re.search(r"```text\s*\n(.*?)\n```", text, re.DOTALL)
    return match.group(1).strip() if match else None


def vdf_escape(value: str) -> str:
    # Valve's text KeyValues parser does not support \" inside quoted strings and
    # treats any literal " as closing the value. Replace paired quotes with
    # typographic quotes (which render cleanly on Steam) and any stray " with '.
    value = value.replace("\r\n", "\n")
    value = re.sub(r'"([^"\n]*)"', r"“\1”", value)
    value = value.replace('"', "'")
    return value


def write_workshop_vdf(
    vdf_path: Path,
    app_id: int,
    workshop_id: str,
    content_folder: Path,
    preview_file: Path,
    changenote: str,
    title: str | None = None,
    description: str | None = None,
    visibility: int | None = None,
) -> None:
    lines = [
        '"workshopitem"',
        "{",
        f'    "appid" "{app_id}"',
        f'    "publishedfileid" "{workshop_id}"',
        f'    "contentfolder" "{vdf_escape(str(content_folder))}"',
        f'    "previewfile" "{vdf_escape(str(preview_file))}"',
        f'    "changenote" "{vdf_escape(changenote)}"',
    ]
    if title is not None:
        lines.append(f'    "title" "{vdf_escape(title)}"')
    if description is not None:
        lines.append(f'    "description" "{vdf_escape(description)}"')
    if visibility is not None:
        lines.append(f'    "visibility" "{visibility}"')
    lines.append("}")
    vdf_path.write_text("\n".join(lines) + "\n", encoding="utf-8")


def cmd_publish(repo_root: Path, args: argparse.Namespace) -> int:
    mods = discover_mods(repo_root, {args.mod})
    if not mods or mods[0].kind == "planning_only":
        print(f"[FAIL] Unknown buildable mod: {args.mod}", file=sys.stderr)
        return 1
    mod = mods[0]
    mod_dir = repo_root / "mods" / mod.folder

    workshop_cfg = load_workshop_config(repo_root)
    app_id = int(workshop_cfg.get("app_id", DEFAULT_APP_ID))
    workshop_id = mod.workshop_id or ""

    is_new_publish = not bool(workshop_id)
    if is_new_publish and not args.allow_create:
        print(
            f"[BLOCKED] {mod.folder} is not published on Steam Workshop yet (no workshop_id in {WORKSHOP_REL_PATH}).\n"
            f"          Ask the user first and pass --allow-create if they approve publishing it.",
            file=sys.stderr,
        )
        return 2

    pub_dir = mod_dir / "Publish" / mod.mod_name if mod.kind == "csharp_plugin" else mod_dir
    if not pub_dir.is_dir():
        print(f"[FAIL] {mod.folder}: {pub_dir} does not exist. Run 'build' first.", file=sys.stderr)
        return 1

    preview_file = pub_dir / "preview.jpg"
    if not preview_file.is_file():
        print(f"[FAIL] {mod.folder}: missing preview.jpg in {pub_dir} (required for Steam Workshop)", file=sys.stderr)
        return 1

    changenote = ""
    if args.changenote_file:
        changenote = Path(args.changenote_file).read_text(encoding="utf-8").strip()
    elif args.changenote:
        changenote = args.changenote.strip()
    else:
        changenote = f"Initial release (v{mod.modversion})" if is_new_publish else f"Update to v{mod.modversion}"

    description: str | None = None
    if is_new_publish or args.update_description:
        workshop_md = mod_dir / "docs" / "WORKSHOP.md"
        description = extract_bbcode_description(workshop_md)
        if not description:
            print(f"[FAIL] {mod.folder}: could not extract BBCode description from {workshop_md}", file=sys.stderr)
            return 1

    title: str | None = None
    visibility: int | None = None
    if is_new_publish:
        filelist_src = pub_dir / "filelist.xml"
        display_name, _, _, _ = parse_filelist(filelist_src)
        title = (args.title or display_name or mod.mod_name).strip()
        visibility = args.visibility if args.visibility is not None else 0

    with tempfile.TemporaryDirectory(prefix=f"bloat-workshop-{mod.folder}-") as tmp:
        tmp_path = Path(tmp)
        staged_dir = tmp_path / mod.mod_name
        shutil.copytree(pub_dir, staged_dir)

        if workshop_id:
            inject_steam_workshop_id(staged_dir / "filelist.xml", workshop_id)
            ET.parse(staged_dir / "filelist.xml")

        vdf_path = tmp_path / f"{mod.folder}.vdf"
        write_workshop_vdf(
            vdf_path=vdf_path,
            app_id=app_id,
            workshop_id=workshop_id or "0",
            content_folder=staged_dir,
            preview_file=staged_dir / "preview.jpg",
            changenote=changenote,
            title=title,
            description=description,
            visibility=visibility,
        )

        if args.dry_run:
            mode = "CREATE NEW" if is_new_publish else f"UPDATE ({workshop_id})"
            print(f"=== DRY RUN [{mode}] {mod.folder} (v{mod.modversion}) ===")
            print(vdf_path.read_text(encoding="utf-8"))
            return 0

        steam_user = resolve_steam_user(repo_root, args.steam_user)
        if not steam_user:
            print(
                f"[FAIL] No Steam username configured. Pass --steam-user <user>, set STEAM_USER, "
                f"or save your Steam login name in {STEAM_USER_REL_PATH} (gitignored).",
                file=sys.stderr,
            )
            return 1

        steamcmd = shutil.which("steamcmd")
        if not steamcmd:
            print("[FAIL] 'steamcmd' not found in PATH. Install steamcmd first.", file=sys.stderr)
            return 1

        cmd = [
            steamcmd,
            "+login",
            steam_user,
            "+workshop_build_item",
            str(vdf_path),
            "+quit",
        ]
        action_label = "Publishing NEW Workshop item" if is_new_publish else f"Updating Workshop item {workshop_id}"
        print(f"[STEAMCMD] {mod.folder} (v{mod.modversion}): {action_label}...")
        proc = subprocess.run(cmd, capture_output=True, text=True)
        combined = (proc.stdout or "") + "\n" + (proc.stderr or "")
        print(combined.strip())

        if proc.returncode != 0 or "ERROR!" in combined or "FAILED" in combined:
            print(f"[FAIL] steamcmd upload failed for {mod.folder} (exit={proc.returncode})", file=sys.stderr)
            return 1

        if is_new_publish:
            # Extract newly assigned PublishedFileId from steamcmd output or modified VDF
            new_id = None
            m = re.search(r"PublishedFileId\s*[=:]\s*(\d+)", combined, re.IGNORECASE)
            if not m:
                vdf_after = vdf_path.read_text(encoding="utf-8")
                m = re.search(r'"publishedfileid"\s+"(\d+)"', vdf_after)
            if m and m.group(1) != "0":
                new_id = m.group(1)
            if new_id:
                workshop_cfg.setdefault("mods", {})[mod.folder] = {"workshop_id": new_id}
                save_workshop_config(repo_root, workshop_cfg)
                print(f"[OK] {mod.folder}: published as Steam Workshop ID {new_id} (saved to {WORKSHOP_REL_PATH})")
                print(f"     https://steamcommunity.com/sharedfiles/filedetails/?id={new_id}")
            else:
                print(f"[WARN] {mod.folder}: upload succeeded, but could not parse new PublishedFileId automatically.")
        else:
            print(f"[OK] {mod.folder}: updated Steam Workshop ID {workshop_id}")
            print(f"     https://steamcommunity.com/sharedfiles/filedetails/?id={workshop_id}")

        return 0


def cmd_deploy(repo_root: Path, filter_mods: set[str] | None, force_local: bool) -> int:
    mods = discover_mods(repo_root, filter_mods)
    any_failed = False

    for mod in mods:
        if mod.kind != "csharp_plugin":
            continue
        mod_dir = repo_root / "mods" / mod.folder
        pub_dir = mod_dir / "Publish" / mod.mod_name
        if not pub_dir.is_dir():
            print(f"[FAIL] {mod.folder}: Publish/{mod.mod_name}/ does not exist. Run 'build' first.", file=sys.stderr)
            any_failed = True
            continue

        deploy_root = read_mod_deploy_dir(mod_dir)
        if deploy_root is None:
            print(f"[SKIP] {mod.folder}: no ModDeployDir in UserBuildData.props")
            continue

        internal_local = (mod_dir / "LocalMods").resolve()
        if deploy_root == internal_local and not force_local:
            print(f"[SKIP] {mod.folder}: ModDeployDir points to internal LocalMods/ (configure Steam LocalMods path or pass --force-local)")
            continue

        target_dir = deploy_root / mod.mod_name
        existing_filelist = target_dir / "filelist.xml"
        preserved_id = extract_steam_workshop_id(existing_filelist) or mod.workshop_id

        target_dir.mkdir(parents=True, exist_ok=True)
        for sub in ("Windows", "Linux", "Mac", "Content"):
            old_sub = target_dir / sub
            if old_sub.exists():
                shutil.rmtree(old_sub)

        for item in pub_dir.iterdir():
            dest = target_dir / item.name
            if item.is_dir():
                shutil.copytree(item, dest, dirs_exist_ok=True)
            else:
                shutil.copy2(item, dest)

        if preserved_id:
            inject_steam_workshop_id(target_dir / "filelist.xml", preserved_id)
            print(f"[DEPLOY] {mod.folder} -> {target_dir} (preserved steamworkshopid={preserved_id})")
        else:
            print(f"[DEPLOY] {mod.folder} -> {target_dir}")

    return 1 if any_failed else 0


def cmd_record(repo_root: Path, filter_mods: set[str] | None) -> int:
    mods = discover_mods(repo_root, filter_mods)
    state = load_state(repo_root)

    for mod in mods:
        if mod.kind == "planning_only":
            continue
        if mod.latest_commit:
            state[mod.folder] = {
                "version": mod.modversion,
                "commit": mod.latest_commit,
            }
            print(f"[RECORD] {mod.folder}: version={mod.modversion} commit={mod.latest_commit[:8]}")
        else:
            print(f"[WARN]   {mod.folder}: no git commit found yet; skipping state record")

    save_state(repo_root, state)
    print(f"Saved release state to {STATE_REL_PATH}")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description="BLOAT multi-platform mod release & Steam Workshop helper")
    sub = parser.add_subparsers(dest="command", required=True)

    for name in ("status", "build", "record"):
        p = sub.add_parser(name)
        p.add_argument("--mod", action="append", dest="mods", help="Limit to specific mod folder(s)")

    p_dep = sub.add_parser("deploy")
    p_dep.add_argument("--mod", action="append", dest="mods", help="Limit to specific mod folder(s)")
    p_dep.add_argument("--force-local", action="store_true", help="Allow deploying to mod-internal LocalMods/")

    p_pub = sub.add_parser("publish", help="Upload/update a verified mod on Steam Workshop via local steamcmd")
    p_pub.add_argument("--mod", required=True, help="Mod folder name under mods/")
    p_pub.add_argument("--steam-user", help="Steam login username (or set STEAM_USER / steam-user.local)")
    p_pub.add_argument("--changenote", help="Steam Workshop change notes")
    p_pub.add_argument("--changenote-file", help="Path to a text file containing the change notes")
    p_pub.add_argument("--update-description", action="store_true", help="Also push BBCode description from docs/WORKSHOP.md")
    p_pub.add_argument("--allow-create", action="store_true", help="Allow creating a brand-new Workshop item (publishedfileid=0)")
    p_pub.add_argument("--title", help="Workshop title (only used with --allow-create)")
    p_pub.add_argument("--visibility", type=int, choices=(0, 1, 2), help="0=Public, 1=FriendsOnly, 2=Hidden (only with --allow-create)")
    p_pub.add_argument("--dry-run", action="store_true", help="Generate and print the VDF without calling steamcmd")

    args = parser.parse_args()
    repo_root = get_repo_root()
    filter_mods = set(args.mods) if getattr(args, "mods", None) else None

    if args.command == "status":
        return cmd_status(repo_root, filter_mods)
    if args.command == "build":
        return cmd_build(repo_root, filter_mods)
    if args.command == "deploy":
        return cmd_deploy(repo_root, filter_mods, args.force_local)
    if args.command == "publish":
        return cmd_publish(repo_root, args)
    if args.command == "record":
        return cmd_record(repo_root, filter_mods)
    return 1


if __name__ == "__main__":
    raise SystemExit(main())
