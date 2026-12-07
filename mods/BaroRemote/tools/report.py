#!/usr/bin/env python3
"""Prints compact reports for barotest.sh and turns them into an exit code.

  report.py startup MODS_JSON ERRORS_JSON PACKAGE...   check that the packages loaded
  report.py scenario < RESULT_JSON                     print a scenario_run report

Both read JSON-RPC responses of BaroRemote's /rpc endpoint. Exit code 0 = fine, 1 = failed.
"""
import json
import re
import sys


def mentions_package(text, name):
    """True if a log line names the package: as the "[Name]" tag the game puts in front, or in a path."""
    return re.search(r"(?<![\w.])" + re.escape(name) + r"(?![\w.])", text, re.IGNORECASE) is not None


def tool_result(text, what):
    """Returns the structured content of a tools/call response, or exits with a failure."""
    try:
        response = json.loads(text)
    except json.JSONDecodeError:
        print(f"  FAIL  {what}: no valid response from the server (crashed or timed out?)")
        print("        " + text.strip()[:300])
        sys.exit(1)
    if "error" in response:
        print(f"  FAIL  {what}: {response['error'].get('message')}")
        sys.exit(1)
    result = response.get("result", {})
    data = result.get("structuredContent", {})
    if result.get("isError"):
        print(f"  FAIL  {what}: {data.get('error', data)}")
        sys.exit(1)
    return data


def first_line(text, width=220):
    line = text.strip().splitlines()[0] if text.strip() else ""
    return line if len(line) <= width else line[:width] + " ..."


def startup(mods_file, errors_file, packages):
    with open(mods_file, encoding="utf-8") as f:
        mods = tool_result(f.read(), "mods_list")
    with open(errors_file, encoding="utf-8") as f:
        errors = tool_result(f.read(), "logs_tail").get("entries", [])

    by_name = {p["name"].lower(): p for p in mods.get("packages", [])}
    failed = False
    for name in packages:
        package = by_name.get(name.lower())
        problems = []
        if package is None or not package.get("enabled"):
            problems.append("not enabled (the game refused to load it)")
        else:
            if package.get("has_code") and not package.get("plugin_loaded"):
                problems.append("its plugin is not loaded")
            problems += package.get("errors", [])
        # The game tags errors with the package name, e.g. "[CrewExpanded] Failed to load plugin ...".
        mentions = [e["text"] for e in errors if mentions_package(e["text"], name)]
        if problems or mentions:
            failed = True
            print(f"  FAIL  mod {name}")
            for problem in problems:
                print(f"        - {problem}")
            for text in mentions[:10]:
                print("        | " + text.strip().replace("\n", "\n        | ")[:1500])
        else:
            version = package.get("version", "?")
            code = "code, plugin loaded" if package.get("has_code") else "content only"
            print(f"  ok    mod {name} {version} ({code})")

    others = [e for e in errors if not any(mentions_package(e["text"], n) for n in packages)]
    if others:
        print(f"  note  {len(others)} other error line(s) at startup, not counted (first: {first_line(others[0]['text'], 120)})")
    return 1 if failed else 0


def scenario():
    report = tool_result(sys.stdin.read(), "scenario_run")
    passed = report.get("passed", False)
    pace = f", time scale {report.get('time_scale')}x" if report.get("time_scale", 1) != 1 else ""
    if pace and "sim_speed" in report:
        pace += f", steps ran at {report.get('sim_speed')}x"
    print(f"  {'PASS' if passed else 'FAIL'}  {report.get('name')}  "
          f"({report.get('seconds')} s, {report.get('sim_seconds')} s simulated{pace})")

    for step in report.get("steps", []):
        if not step.get("ok"):
            print(f"        x {step.get('phase')}: {step.get('step')}: {step.get('detail')}")
    for assertion in report.get("assertions", []):
        mark = "ok" if assertion.get("passed") else "x "
        line = f"        {mark} assert #{assertion.get('index')}: {assertion.get('description')}"
        if not assertion.get("passed"):
            line += f"\n             expected {assertion.get('expected')}, was {assertion.get('actual')}"
        if not passed or not assertion.get("passed"):
            print(line)
    if not report.get("assertions_checked", True):
        print("        (assertions not checked: setup or a step failed)")
    for key, label in (("log_errors", "log error"), ("teardown_log_errors", "log error while the round ended")):
        for text in report.get(key, [])[:8]:
            print(f"        ! {label}: " + text.strip().replace("\n", "\n          ")[:1200])
    warnings = report.get("log_warnings", [])
    if warnings:
        print(f"        note: {len(warnings)} red console line(s), not counted (first: {first_line(warnings[0], 120)})")
    previous = report.get("previous_round_log_errors", [])
    if previous:
        print(f"        note: {len(previous)} error(s) logged while setup ended the previous round, not counted "
              f"(first: {first_line(previous[0], 120)})")
    return 0 if passed else 1


if __name__ == "__main__":
    if len(sys.argv) >= 4 and sys.argv[1] == "startup":
        sys.exit(startup(sys.argv[2], sys.argv[3], sys.argv[4:]))
    if len(sys.argv) == 2 and sys.argv[1] == "scenario":
        sys.exit(scenario())
    print(__doc__)
    sys.exit(2)
