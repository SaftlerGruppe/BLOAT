#!/usr/bin/env python3
"""
CI build & verification script for BLOAT Barotrauma mods.

Discovers buildable mods under mods/, builds C# plugin mods in Release mode for all
6 platform targets (Windows/Linux/Mac x Client/Server) via PluginToolbox, validates
XML well-formedness and package completeness, and optionally archives each verified
package into a ZIP file.
"""

from __future__ import annotations

import argparse
import json
import os
import shutil
import subprocess
import sys
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path

PLATFORMS = ("Windows", "Linux", "Mac")
SIDES = ("Client", "Server")
REQUIRED_BIN_EXTS = (".dll", ".deps.json", ".pdb")


def repo_root() -> Path:
    return Path(__file__).resolve().parents[2]


def classify_mod(mod_dir: Path) -> str:
    if (mod_dir / "PluginToolbox").is_dir():
        return "csharp_plugin"
    if (mod_dir / "filelist.xml").is_file():
        return "xml_only"
    return "planning_only"


def read_filelist_meta(mod_dir: Path, kind: str) -> tuple[str, str, bool]:
    filelist = (
        mod_dir / "ContentPackageBuilder" / "filelist.xml"
        if kind == "csharp_plugin"
        else mod_dir / "filelist.xml"
    )
    tree = ET.parse(filelist)
    root = tree.getroot()
    mod_name = root.attrib.get("name", mod_dir.name)
    mod_version = root.attrib.get("modversion", "0.0.0")
    uses_content = any(
        "Content/" in (el.attrib.get("file") or "")
        for el in root.iter()
    )
    return mod_name, mod_version, uses_content


def discover_mods(root: Path) -> list[dict]:
    mods_dir = root / "mods"
    result = []
    for entry in sorted(mods_dir.iterdir()):
        if not entry.is_dir():
            continue
        kind = classify_mod(entry)
        if kind == "planning_only":
            continue
        mod_name, mod_version, uses_content = read_filelist_meta(entry, kind)
        result.append(
            {
                "folder": entry.name,
                "mod_name": mod_name,
                "kind": kind,
                "version": mod_version,
                "uses_content": uses_content,
            }
        )
    return result


def changed_mods_since(root: Path, base_ref: str, all_mods: list[dict]) -> list[dict]:
    proc = subprocess.run(
        ["git", "diff", "--name-only", f"{base_ref}...HEAD"],
        cwd=root,
        capture_output=True,
        text=True,
    )
    if proc.returncode != 0:
        # Fallback if shallow clone or unknown base ref: build all mods
        print(
            f"[WARN] Could not diff against {base_ref}; falling back to all buildable mods.",
            file=sys.stderr,
        )
        return all_mods

    changed_files = [line.strip() for line in proc.stdout.splitlines() if line.strip()]
    if not changed_files:
        return []

    # If CI config or build script changed, rebuild all mods
    for path in changed_files:
        if path.startswith(".github/workflows/") or path.startswith("tools/ci/"):
            return all_mods

    touched_folders = set()
    for path in changed_files:
        parts = Path(path).parts
        if len(parts) >= 2 and parts[0] == "mods":
            touched_folders.add(parts[1])

    return [m for m in all_mods if m["folder"] in touched_folders]


def validate_xml_tree(directory: Path) -> list[str]:
    errors = []
    for xml_file in sorted(directory.rglob("*.xml")):
        try:
            ET.parse(xml_file)
        except ET.ParseError as exc:
            errors.append(f"Invalid XML in {xml_file.relative_to(directory)}: {exc}")
    return errors


def verify_csharp_publish(publish_dir: Path, uses_content: bool) -> tuple[list[str], list[str]]:
    errors: list[str] = []
    warnings: list[str] = []

    if not publish_dir.is_dir():
        return [f"Missing publish directory: {publish_dir}"], warnings

    for required_file in ("filelist.xml", "PluginInfo.xml"):
        if not (publish_dir / required_file).is_file():
            errors.append(f"Missing {required_file} in {publish_dir}")

    if not (publish_dir / "preview.jpg").is_file():
        warnings.append("preview.jpg is missing (required before Steam Workshop upload)")

    if uses_content and not (publish_dir / "Content").is_dir():
        errors.append(f"Missing Content/ directory in {publish_dir}")

    for platform in PLATFORMS:
        for side in SIDES:
            target_dir = publish_dir / platform / side
            if not target_dir.is_dir():
                errors.append(f"Missing target directory: {platform}/{side}")
                continue
            files = [p.name for p in target_dir.iterdir() if p.is_file()]
            for ext in REQUIRED_BIN_EXTS:
                if not any(name.endswith(ext) for name in files):
                    errors.append(f"Missing *{ext} in {platform}/{side}")

    errors.extend(validate_xml_tree(publish_dir))
    return errors, warnings


def zip_directory(src_dir: Path, zip_path: Path) -> None:
    zip_path.parent.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED) as zf:
        for file_path in sorted(src_dir.rglob("*")):
            if file_path.is_file():
                zf.write(file_path, arcname=file_path.relative_to(src_dir))


def build_mod(root: Path, mod: dict, zip_dir: Path | None) -> bool:
    folder = mod["folder"]
    mod_dir = root / "mods" / folder
    kind = mod["kind"]
    version = mod["version"]

    print(f"=== Building {folder} ({kind}, v{version}) ===", flush=True)

    if kind == "csharp_plugin":
        user_props = mod_dir / "UserBuildData.props"
        example_props = mod_dir / "UserBuildData.props.example"
        if not user_props.is_file():
            if not example_props.is_file():
                print(f"[FAIL] {folder}: missing UserBuildData.props.example", file=sys.stderr)
                return False
            shutil.copy2(example_props, user_props)
            print(f"[INFO] {folder}: copied UserBuildData.props.example -> UserBuildData.props")

        cmd = [
            "dotnet",
            "run",
            "--project",
            "PluginToolbox",
            "-c",
            "Release",
            "--property:BuildProjectReferences=false",
            "--",
            "--build",
        ]
        proc = subprocess.run(cmd, cwd=mod_dir)
        if proc.returncode != 0:
            print(f"[FAIL] {folder}: PluginToolbox build exited with {proc.returncode}", file=sys.stderr)
            return False

        publish_dir = mod_dir / "Publish" / folder
        errors, warnings = verify_csharp_publish(publish_dir, mod["uses_content"])
        for w in warnings:
            print(f"[WARN] {folder}: {w}")
        if errors:
            for e in errors:
                print(f"[FAIL] {folder}: {e}", file=sys.stderr)
            return False

        print(f"[OK]   {folder}: verified all 6 Release targets in {publish_dir.relative_to(root)}")
        if zip_dir is not None:
            zip_path = zip_dir / f"{folder}-v{version}.zip"
            zip_directory(publish_dir, zip_path)
            print(f"[ZIP]  {folder}: wrote {zip_path}")
        return True

    # xml_only
    errors = validate_xml_tree(mod_dir)
    if errors:
        for e in errors:
            print(f"[FAIL] {folder}: {e}", file=sys.stderr)
        return False
    print(f"[OK]   {folder}: XML validation passed")
    if zip_dir is not None:
        zip_path = zip_dir / f"{folder}-v{version}.zip"
        zip_directory(mod_dir, zip_path)
        print(f"[ZIP]  {folder}: wrote {zip_path}")
    return True


def main() -> int:
    parser = argparse.ArgumentParser(description="BLOAT CI mod discovery & build runner")
    sub = parser.add_subparsers(dest="command", required=True)

    p_discover = sub.add_parser("discover", help="Output JSON list of buildable mods")
    p_discover.add_argument("--only-changed", metavar="BASE_REF", help="Only include mods changed since BASE_REF")
    p_discover.add_argument("--mod", help="Filter to a single mod folder name (or 'all')")
    p_discover.add_argument("--github-output", action="store_true", help="Write matrix JSON to GITHUB_OUTPUT")

    p_build = sub.add_parser("build", help="Build and verify one or more mods")
    p_build.add_argument("--mod", action="append", dest="mods", help="Mod folder name (repeatable; default: all)")
    p_build.add_argument("--zip-dir", type=Path, help="Optional directory to write verified release ZIPs")

    args = parser.parse_args()
    root = repo_root()
    all_mods = discover_mods(root)

    if args.command == "discover":
        selected = all_mods
        if args.mod and args.mod.lower() != "all":
            selected = [m for m in all_mods if m["folder"] == args.mod]
            if not selected:
                print(f"[FAIL] Unknown buildable mod: {args.mod}", file=sys.stderr)
                return 1
        elif args.only_changed:
            selected = changed_mods_since(root, args.only_changed, all_mods)

        folders = [m["folder"] for m in selected]
        matrix_json = json.dumps({"mod": folders})
        print(matrix_json)

        if args.github_output:
            gh_out = os.environ.get("GITHUB_OUTPUT")
            if gh_out:
                with open(gh_out, "a", encoding="utf-8") as f:
                    f.write(f"matrix={matrix_json}\n")
                    f.write(f"has_mods={'true' if folders else 'false'}\n")
        return 0

    if args.command == "build":
        if args.mods:
            wanted = set(args.mods)
            selected = [m for m in all_mods if m["folder"] in wanted]
            missing = wanted - {m["folder"] for m in selected}
            if missing:
                print(f"[FAIL] Unknown buildable mod(s): {', '.join(sorted(missing))}", file=sys.stderr)
                return 1
        else:
            selected = all_mods

        ok = True
        for mod in selected:
            if not build_mod(root, mod, args.zip_dir):
                ok = False
        return 0 if ok else 1

    return 1


if __name__ == "__main__":
    raise SystemExit(main())
