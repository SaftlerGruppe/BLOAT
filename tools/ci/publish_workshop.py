#!/usr/bin/env python3
"""
Local-only Steam Workshop publisher for BLOAT Barotrauma mods (Hybrid CD — Option B).

Runs on your own machine using your local `steamcmd` session so NO Steam credentials
or session tokens ever leave your computer or touch cloud CI secrets.

Usage examples:
  python3 tools/ci/publish_workshop.py --mod CrewExpanded --steam-user <user> --changenote "Fixed mineral mining"
  python3 tools/ci/publish_workshop.py --mod CrewExpanded --steam-user <user> --changenote "v1.2.1" --update-description
  python3 tools/ci/publish_workshop.py --mod CrewExpanded --dry-run
"""

from __future__ import annotations

import argparse
import json
import re
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
from pathlib import Path

from build_mods import build_mod, discover_mods, repo_root


def load_workshop_config(root: Path) -> tuple[int, dict[str, dict]]:
    cfg_path = root / "tools" / "ci" / "workshop.json"
    data = json.loads(cfg_path.read_text(encoding="utf-8"))
    return int(data["app_id"]), data["mods"]


def extract_bbcode_description(workshop_md: Path) -> str | None:
    if not workshop_md.is_file():
        return None
    text = workshop_md.read_text(encoding="utf-8")
    match = re.search(r"```text\s*\n(.*?)\n```", text, re.DOTALL)
    return match.group(1).strip() if match else None


def inject_workshop_id(filelist_path: Path, workshop_id: str) -> None:
    if not workshop_id:
        return
    content = filelist_path.read_text(encoding="utf-8")
    if re.search(r'steamworkshopid="[^"]*"', content):
        updated = re.sub(r'steamworkshopid="[^"]*"', f'steamworkshopid="{workshop_id}"', content, count=1)
    else:
        updated = re.sub(
            r"(<contentpackage\b[^>]*?)(/?>)",
            rf'\1 steamworkshopid="{workshop_id}"\2',
            content,
            count=1,
        )
    filelist_path.write_text(updated, encoding="utf-8")


def vdf_escape(value: str) -> str:
    return value.replace("\\", "\\\\").replace('"', '\\"').replace("\r\n", "\n")


def write_vdf(
    vdf_path: Path,
    app_id: int,
    workshop_id: str,
    content_folder: Path,
    preview_file: Path,
    changenote: str,
    description: str | None = None,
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
    if description is not None:
        lines.append(f'    "description" "{vdf_escape(description)}"')
    lines.append("}")
    vdf_path.write_text("\n".join(lines) + "\n", encoding="utf-8")


def main() -> int:
    parser = argparse.ArgumentParser(description="Local Steam Workshop publisher via steamcmd")
    parser.add_argument("--mod", required=True, help="Mod folder name under mods/")
    parser.add_argument("--steam-user", help="Your Steam login username (steamcmd uses your cached local token or prompts interactively)")
    parser.add_argument("--changenote", default="", help="Steam Workshop change notes for this update")
    parser.add_argument("--update-description", action="store_true", help="Also update the Workshop BBCode description from docs/WORKSHOP.md")
    parser.add_argument("--skip-build", action="store_true", help="Use existing Publish/<ModName>/ without rebuilding")
    parser.add_argument("--dry-run", action="store_true", help="Build, stage, and print the generated VDF without invoking steamcmd")
    args = parser.parse_args()

    root = repo_root()
    app_id, mods_cfg = load_workshop_config(root)

    all_mods = {m["folder"]: m for m in discover_mods(root)}
    if args.mod not in all_mods:
        print(f"[FAIL] Unknown buildable mod: {args.mod}", file=sys.stderr)
        return 1
    mod = all_mods[args.mod]

    workshop_id = (mods_cfg.get(args.mod) or {}).get("workshop_id", "").strip()
    if not workshop_id:
        print(
            f"[FAIL] {args.mod} has no workshop_id in tools/ci/workshop.json yet.\n"
            f"       Publish once via Barotrauma's Workshop menu to obtain its ID, then add it to tools/ci/workshop.json.",
            file=sys.stderr,
        )
        return 1

    if not args.skip_build:
        if not build_mod(root, mod, zip_dir=None):
            return 1

    publish_dir = (
        root / "mods" / args.mod / "Publish" / args.mod
        if mod["kind"] == "csharp_plugin"
        else root / "mods" / args.mod
    )
    preview_file = publish_dir / "preview.jpg"
    if not preview_file.is_file():
        print(f"[FAIL] Missing {preview_file} (required for Steam Workshop upload)", file=sys.stderr)
        return 1

    description = None
    if args.update_description:
        workshop_md = root / "mods" / args.mod / "docs" / "WORKSHOP.md"
        description = extract_bbcode_description(workshop_md)
        if not description:
            print(f"[FAIL] Could not extract BBCode block from {workshop_md}", file=sys.stderr)
            return 1

    changenote = args.changenote.strip() or f"Update to v{mod['version']}"

    with tempfile.TemporaryDirectory(prefix=f"bloat-workshop-{args.mod}-") as tmp:
        tmp_path = Path(tmp)
        staged_dir = tmp_path / args.mod
        shutil.copytree(publish_dir, staged_dir)
        inject_workshop_id(staged_dir / "filelist.xml", workshop_id)

        # Sanity-check modified filelist.xml is still valid XML
        ET.parse(staged_dir / "filelist.xml")

        vdf_path = tmp_path / f"{args.mod}.vdf"
        write_vdf(
            vdf_path=vdf_path,
            app_id=app_id,
            workshop_id=workshop_id,
            content_folder=staged_dir,
            preview_file=staged_dir / "preview.jpg",
            changenote=changenote,
            description=description,
        )

        if args.dry_run:
            print("=== DRY RUN: Generated VDF ===")
            print(vdf_path.read_text(encoding="utf-8"))
            print(f"Staged filelist.xml has steamworkshopid={workshop_id}")
            return 0

        if not args.steam_user:
            print("[FAIL] --steam-user is required unless --dry-run is set.", file=sys.stderr)
            return 1

        steamcmd = shutil.which("steamcmd")
        if not steamcmd:
            print("[FAIL] 'steamcmd' not found in PATH. Install steamcmd first.", file=sys.stderr)
            return 1

        cmd = [
            steamcmd,
            "+login",
            args.steam_user,
            "+workshop_build_item",
            str(vdf_path),
            "+quit",
        ]
        print(f"[RUN] Uploading {args.mod} (v{mod['version']}, workshop_id={workshop_id}) via local steamcmd...")
        proc = subprocess.run(cmd)
        return proc.returncode


if __name__ == "__main__":
    raise SystemExit(main())
