#!/usr/bin/env bash
# BaroRemote test loop: build and deploy mods, start a headless Barotrauma dedicated server
# with BaroRemote and the mods under test, run scenario files and report the result.
#
# The exit code is the test result: 0 = every scenario passed, 1 = a scenario failed,
# 2 = the run itself failed (build error, server did not start, bad arguments).
#
# This is repository tooling for developers and agents. It is not part of the mod.
set -u -o pipefail

usage() {
    cat <<'USAGE'
Usage:
  barotest.sh [options] [scenario.json ...]   build, start a server, run scenarios, stop
  barotest.sh stop                            stop a server left running by --keep-running
  barotest.sh deploy NAME [NAME ...]          build/copy mods of this repository to LocalMods again,
                                              for a running server (then call mods_reload)

Options:
  --mod NAME        Mod from this repository (mods/NAME) to build, deploy and enable. Repeatable.
                    C# mods are built with dotnet (Linux server target), XML-only mods are copied.
  --enable NAME     Enable a package that is already in LocalMods, without building it. Repeatable.
  --no-build        Do not build or deploy anything, use what is in LocalMods.
  --keep-running    Leave the server running afterwards (for the MCP hot-reload loop).
  --game-dir DIR    Barotrauma install folder. Default: $BAROTRAUMA_DIR, else the parent of
                    ModDeployDir in mods/BaroRemote/UserBuildData.props.
  --port N          BaroRemote port to talk to. Default: $BAROREMOTE_PORT or 15702.
                    (The port the plugin listens on is set in BaroRemoteSettings.xml.)
  --token TOKEN     Bearer token, if one is set in BaroRemoteSettings.xml. Default: $BAROREMOTE_TOKEN.
  --start-timeout S Seconds to wait for the server to become ready. Default: 120.
  --log FILE        Where to write the server's console output. Default: tools/.run/server.log
  -h, --help        Show this help.

Without scenarios the script only checks that the server starts and all mods load without errors.
USAGE
}

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
MOD_DIR="$(dirname "$SCRIPT_DIR")"
REPO_MODS_DIR="$(dirname "$MOD_DIR")"
RUN_DIR="$SCRIPT_DIR/.run"

# Ports of the test server. Not the game's defaults (27015/27016), so a test run does not
# collide with a server the developer is hosting.
GAME_PORT=27115
QUERY_PORT=27116

MODS=()
ENABLE=()
SCENARIOS=()
BUILD=1
KEEP_RUNNING=0
GAME_DIR="${BAROTRAUMA_DIR:-}"
PORT="${BAROREMOTE_PORT:-15702}"
TOKEN="${BAROREMOTE_TOKEN:-}"
START_TIMEOUT=120
LOG_FILE=""
COMMAND="run"

while [ $# -gt 0 ]; do
    case "$1" in
        stop) COMMAND="stop"; shift ;;
        deploy) COMMAND="deploy"; shift ;;
        --mod) MODS+=("$2"); shift 2 ;;
        --enable) ENABLE+=("$2"); shift 2 ;;
        --no-build) BUILD=0; shift ;;
        --keep-running) KEEP_RUNNING=1; shift ;;
        --game-dir) GAME_DIR="$2"; shift 2 ;;
        --port) PORT="$2"; shift 2 ;;
        --token) TOKEN="$2"; shift 2 ;;
        --start-timeout) START_TIMEOUT="$2"; shift 2 ;;
        --log) LOG_FILE="$2"; shift 2 ;;
        -h|--help) usage; exit 0 ;;
        -*) echo "Unknown option: $1" >&2; usage >&2; exit 2 ;;
        *) SCENARIOS+=("$1"); shift ;;
    esac
done

say() { echo "[barotest] $*"; }
die() { echo "[barotest] ERROR: $*" >&2; exit 2; }

for tool in curl python3; do
    command -v "$tool" >/dev/null || die "$tool is required."
done

if [ -z "$GAME_DIR" ] && [ -f "$MOD_DIR/UserBuildData.props" ]; then
    deploy_dir="$(sed -n 's:.*<ModDeployDir>\(.*\)</ModDeployDir>.*:\1:p' "$MOD_DIR/UserBuildData.props" | head -n 1)"
    case "$deploy_dir" in
        /*) GAME_DIR="$(dirname "$deploy_dir")" ;;
    esac
fi
[ -n "$GAME_DIR" ] || die "Barotrauma folder unknown. Pass --game-dir or set BAROTRAUMA_DIR."
[ -x "$GAME_DIR/DedicatedServer" ] || die "No DedicatedServer executable in $GAME_DIR."

mkdir -p "$RUN_DIR"
LOG_FILE="${LOG_FILE:-$RUN_DIR/server.log}"
PID_FILE="$RUN_DIR/server.pid"
BASE_URL="http://127.0.0.1:$PORT"
CURL_AUTH=()
[ -n "$TOKEN" ] && CURL_AUTH=(-H "Authorization: Bearer $TOKEN")

# --- The developer's own config files -------------------------------------------------------
# The dedicated server always works in the game folder: it reads the enabled mods from
# config_player.xml and rewrites serversettings.xml when it quits. Both files belong to the
# developer, so they are backed up before the run and put back afterwards.

backup_file() {    # backup_file NAME
    local file="$GAME_DIR/$1" backup="$RUN_DIR/$1.backup"
    [ -f "$file" ] || return 0
    [ -f "$backup" ] && return 0    # a backup from an interrupted run is the real original
    cp -p "$file" "$backup"
}

restore_file() {   # restore_file NAME
    local file="$GAME_DIR/$1" backup="$RUN_DIR/$1.backup" ours="$RUN_DIR/$1.ours.sha"
    [ -f "$backup" ] || return 0
    if [ "$1" = "config_player.xml" ] && [ -f "$ours" ] && [ -f "$file" ] \
        && [ "$(sha256sum < "$file")" != "$(cat "$ours")" ]; then
        # Somebody else (the game client) saved the config meanwhile. Do not overwrite that.
        say "WARNING: $1 was changed by another program during the run. Left as it is;"
        say "         the original is kept in $backup.keep"
        mv "$backup" "$backup.keep"
        rm -f "$ours"
        return 0
    fi
    cp -p "$backup" "$file" && rm -f "$backup" "$ours"
}

# A mod under test is deployed over whatever LocalMods holds under its name, which may be the
# Release build of a published mod (with its steamworkshopid). That folder is set aside and put
# back when the server stops. BaroRemote itself stays deployed.

backup_mod() {     # backup_mod NAME
    local deployed="$GAME_DIR/LocalMods/$1" backup="$RUN_DIR/localmods/$1"
    [ -d "$deployed" ] || return 0
    [ -d "$backup" ] && return 0    # a backup from an interrupted run is the real original
    mkdir -p "$RUN_DIR/localmods" && cp -a "$deployed" "$backup"
}

restore_mods() {
    local backup name
    for backup in "$RUN_DIR"/localmods/*/; do
        [ -d "$backup" ] || continue
        name="$(basename "$backup")"
        rm -rf "$GAME_DIR/LocalMods/$name" && mv "$backup" "$GAME_DIR/LocalMods/$name" \
            && say "Put back the previous LocalMods/$name."
    done
}

restore_configs() {
    restore_file config_player.xml
    restore_file serversettings.xml
    restore_mods
}

server_pid() { [ -f "$PID_FILE" ] && cat "$PID_FILE"; }

server_alive() {
    local pid; pid="$(server_pid)" || return 1
    [ -n "$pid" ] && kill -0 "$pid" 2>/dev/null
}

stop_server() {
    local pid; pid="$(server_pid)" || true
    if [ -n "${pid:-}" ] && kill -0 "$pid" 2>/dev/null; then
        kill -TERM "$pid" 2>/dev/null
        for _ in $(seq 1 50); do
            kill -0 "$pid" 2>/dev/null || break
            sleep 0.2
        done
        if kill -0 "$pid" 2>/dev/null; then
            say "Server did not stop in 10 s, killing it."
            kill -KILL "$pid" 2>/dev/null
        fi
    fi
    rm -f "$PID_FILE"
}

deploy_mod() {     # deploy_mod NAME
    local name="$1" dir="$REPO_MODS_DIR/$1"
    case "$name" in ""|.*|*/*) die "Not a mod name: '$name'" ;; esac
    [ -d "$dir" ] || die "No such mod in this repository: $dir"
    [ "$name" = "BaroRemote" ] || backup_mod "$name"
    if [ -f "$dir/ServerProject/LinuxServer.csproj" ]; then
        [ -f "$dir/UserBuildData.props" ] || die "$dir/UserBuildData.props is missing (copy UserBuildData.props.example and point ModDeployDir at $GAME_DIR/LocalMods)."
        say "Building $name (Linux server, Debug) ..."
        if ! dotnet build "$dir/ServerProject/LinuxServer.csproj" -c Debug -nologo -v quiet > "$RUN_DIR/build-$name.log" 2>&1; then
            grep -E "error|Build FAILED" "$RUN_DIR/build-$name.log" | sort -u | head -n 40
            die "Build of $name failed. Full output: $RUN_DIR/build-$name.log"
        fi
    elif [ -f "$dir/filelist.xml" ]; then
        say "Copying XML mod $name to LocalMods ..."
        # Replace the folder, so that files deleted in the repository are gone in the game too.
        rm -rf "$GAME_DIR/LocalMods/$name"
        mkdir -p "$GAME_DIR/LocalMods/$name"
        cp -R "$dir/." "$GAME_DIR/LocalMods/$name/"
    else
        die "$dir is neither a C# plugin (ServerProject/LinuxServer.csproj) nor an XML mod (filelist.xml)."
    fi
}

if [ "$COMMAND" = "deploy" ]; then
    # Positional arguments are mod names here. The previous LocalMods folders are set aside
    # (once) and come back with "barotest.sh stop".
    [ "${#SCENARIOS[@]}" -gt 0 ] || die "deploy needs at least one mod name."
    for mod in "${SCENARIOS[@]}"; do
        deploy_mod "$mod"
    done
    say "Deployed. Call mods_reload for each changed content mod (code mods need a server restart)."
    exit 0
fi

if [ "$COMMAND" = "stop" ]; then
    stop_server
    restore_configs
    say "Server stopped, config files and replaced mods restored."
    exit 0
fi

RUN_COMPLETED=0

cleanup() {
    # A server is only left running after a run that got through; a failed start is cleaned up.
    if [ "$KEEP_RUNNING" -eq 1 ] && [ "$RUN_COMPLETED" -eq 1 ] && server_alive; then
        # config_player.xml is only read at startup, so it can go back now.
        # serversettings.xml is rewritten when the server quits: "barotest.sh stop" restores it.
        restore_file config_player.xml
        return
    fi
    stop_server
    restore_configs
}
trap cleanup EXIT
trap 'exit 2' INT TERM

if server_alive; then
    die "A test server is still running (pid $(server_pid)). Stop it with: $0 stop"
fi
restore_configs    # leftovers of an interrupted run

# --- 1. Build and deploy --------------------------------------------------------------------

if [ "$BUILD" -eq 1 ]; then
    command -v dotnet >/dev/null || die "dotnet is required to build (or pass --no-build)."
    deploy_mod BaroRemote
    for mod in "${MODS[@]}"; do
        [ "$mod" = "BaroRemote" ] || deploy_mod "$mod"
    done
fi

PACKAGES=(BaroRemote)
for mod in "${MODS[@]}" "${ENABLE[@]}"; do
    [ "$mod" = "BaroRemote" ] || PACKAGES+=("$mod")
done
for package in "${PACKAGES[@]}"; do
    [ -f "$GAME_DIR/LocalMods/$package/filelist.xml" ] || die "LocalMods/$package/filelist.xml not found in $GAME_DIR."
done

# --- 2. Launch ------------------------------------------------------------------------------

backup_file config_player.xml
backup_file serversettings.xml

# BaroRemote goes last in the list: the game loads the list bottom-up, so it is initialized
# first and its log capture sees everything the mods under test report while loading.
python3 - "$GAME_DIR/config_player.xml" "${PACKAGES[@]}" <<'PY' || die "Could not write the mod list to config_player.xml."
import sys
import xml.etree.ElementTree as ET

path, packages = sys.argv[1], sys.argv[2:]
try:
    tree = ET.parse(path)
    root = tree.getroot()
except (FileNotFoundError, ET.ParseError):
    root = ET.Element("config")
    tree = ET.ElementTree(root)

content = root.find("contentpackages")
if content is None:
    content = ET.SubElement(root, "contentpackages")
    ET.SubElement(content, "corepackage", path="Content/ContentPackages/Vanilla.xml")
regular = content.find("regularpackages")
if regular is None:
    regular = ET.SubElement(content, "regularpackages")
for child in list(regular):
    regular.remove(child)
for name in packages[1:] + packages[:1]:
    ET.SubElement(regular, "package", path=f"LocalMods/{name}/filelist.xml")
tree.write(path, encoding="utf-8", xml_declaration=True)
PY
sha256sum < "$GAME_DIR/config_player.xml" > "$RUN_DIR/config_player.xml.ours.sha"

say "Starting the dedicated server with: ${PACKAGES[*]}"
start_time=$(date +%s.%N)
(
    cd "$GAME_DIR" || exit 1
    exec ./DedicatedServer -name "BaroRemote test" -public false -port "$GAME_PORT" -queryport "$QUERY_PORT" \
        -nopassword -maxplayers 4 < /dev/null > "$LOG_FILE" 2>&1
) &
echo $! > "$PID_FILE"

# --- 3. Wait until ready --------------------------------------------------------------------

dump_log() {
    say "---- last lines of $LOG_FILE ----"
    tail -n 60 "$LOG_FILE" 2>/dev/null
    say "---------------------------------"
}

ready=0
deadline=$(( $(date +%s) + START_TIMEOUT ))
while [ "$(date +%s)" -lt "$deadline" ]; do
    if ! server_alive; then
        dump_log
        die "The server exited while starting."
    fi
    if curl -fsS -m 2 "$BASE_URL/health" 2>/dev/null | grep -q '"ready":true'; then
        ready=1
        break
    fi
    sleep 0.25
done
if [ "$ready" -ne 1 ]; then
    dump_log
    die "The server was not ready after $START_TIMEOUT s ($BASE_URL/health)."
fi
say "Server ready after $(python3 -c "import sys,time; print(f'{time.time()-float(sys.argv[1]):.1f}')" "$start_time") s (pid $(server_pid), log: $LOG_FILE)"
restore_file config_player.xml

# --- 4. Run ---------------------------------------------------------------------------------

rpc() {            # rpc TOOL ARGUMENTS_JSON [MAX_SECONDS]  -> prints the JSON-RPC response
    curl -sS -m "${3:-60}" "${CURL_AUTH[@]}" -H "Content-Type: application/json" \
        -d "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"$1\",\"arguments\":$2}}" \
        "$BASE_URL/rpc"
}

failed=0

# Mods that failed to load are a failure even without a scenario.
rpc mods_list '{"enabled_only":true}' > "$RUN_DIR/startup-mods.json"
rpc logs_tail '{"since_cursor":0,"min_level":"error","limit":300}' > "$RUN_DIR/startup-errors.json"
if ! python3 "$SCRIPT_DIR/report.py" startup "$RUN_DIR/startup-mods.json" "$RUN_DIR/startup-errors.json" "${PACKAGES[@]}"; then
    failed=1
fi

for scenario in "${SCENARIOS[@]}"; do
    [ -f "$scenario" ] || die "Scenario file not found: $scenario"
    scenario_path="$(cd "$(dirname "$scenario")" && pwd)/$(basename "$scenario")"
    say "Running $scenario ..."
    if ! server_alive; then
        dump_log
        die "The server is gone (crashed?) before $scenario."
    fi
    result_file="$RUN_DIR/$(basename "$scenario" .json).result.json"
    # The scenario is sent in the request: the plugin reads no files.
    request_file="$RUN_DIR/$(basename "$scenario" .json).request.json"
    if ! python3 - "$scenario_path" > "$request_file" <<'PY'
import json, sys
try:
    with open(sys.argv[1], encoding="utf-8") as f:
        scenario = json.load(f)
except (OSError, ValueError) as e:
    sys.exit(f"[barotest] {sys.argv[1]} is not valid JSON: {e}")
json.dump({"jsonrpc": "2.0", "id": 1, "method": "tools/call",
           "params": {"name": "scenario_run", "arguments": {"scenario": scenario}}}, sys.stdout)
PY
    then
        failed=1
        continue
    fi
    curl -sS -m 900 "${CURL_AUTH[@]}" -H "Content-Type: application/json" --data-binary "@$request_file" "$BASE_URL/rpc" > "$result_file"
    if ! python3 "$SCRIPT_DIR/report.py" scenario < "$result_file"; then
        failed=1
    fi
done

if ! server_alive; then
    dump_log
    say "The server crashed during the run."
    failed=1
fi

# --- 5. Shut down (in the EXIT trap) --------------------------------------------------------

RUN_COMPLETED=1
if [ "$KEEP_RUNNING" -eq 1 ]; then
    say "Server left running. MCP: $BASE_URL/mcp   Stop it with: $0 stop"
fi
if [ "$failed" -eq 0 ]; then
    say "RESULT: PASS"
else
    say "RESULT: FAIL (server log: $LOG_FILE, results: $RUN_DIR/*.result.json)"
fi
exit "$failed"
