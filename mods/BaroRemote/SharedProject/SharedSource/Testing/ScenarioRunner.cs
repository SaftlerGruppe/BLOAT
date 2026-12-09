using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Barotrauma;
using BaroRemote.Core;
using BaroRemote.Tools;

namespace BaroRemote.Testing;

/// <summary>
/// Runs a scenario file: set up a round, perform steps, check assertions, report.
/// The format is documented in docs/SCENARIOS.md.
/// </summary>
public static class ScenarioRunner
{
    private static readonly string[] RedNoticesThatAreNotErrors =
    [
        "Enabled cheat commands.",
        "Steam achievements have been disabled during this play session.",
    ];

    /// <summary>Upper bound of the real time one scenario may take.</summary>
    public const double MaxScenarioSeconds = 840;

    public static ToolDef[] Create() =>
    [
        ToolDef.Async(
            "scenario_run",
            "Runs a test scenario and returns a report: passed (true/false), the first failure, every step with its " +
            "outcome, every assertion with expected and actual value, and the errors the game logged during the run " +
            "(a logged error fails the scenario unless the scenario allows it). A scenario is a JSON file with setup " +
            "(mods that must be enabled, round to start, entities to spawn, properties to set), steps (tool calls, " +
            "tick, wait_until) and assert (conditions), and optionally time_scale (1 to 16) to run it faster than " +
            "real time. Pass the content of a scenario .json file as \"scenario\". " +
            "It starts its own round and ends it afterwards. Format: docs/SCENARIOS.md in the " +
            "BaroRemote mod folder. The call returns when the scenario is over, which may take minutes: an MCP client " +
            "that gives up after about a minute (Claude Code does) must use scenario_start and scenario_status instead, " +
            "or run the file with tools/barotest.sh. Over /rpc use a client timeout of 15 minutes.",
            """
            {"type":"object","properties":{
              "scenario":{"type":"object","description":"The scenario: an object with name, setup, steps and assert."}
            },"required":["scenario"],"additionalProperties":false}
            """,
            Run, mutating: true, maxSeconds: MaxScenarioSeconds + 30),

        ToolDef.Sync(
            "scenario_start",
            "Starts a test scenario in the background and returns at once. Same argument and same rules as scenario_run. " +
            "Poll scenario_status for progress and for the report. Use this pair instead of scenario_run whenever a " +
            "scenario may take longer than your client waits for one tool call. Only one scenario runs at a time; " +
            "do not call other mutating tools while it runs.",
            """
            {"type":"object","properties":{
              "scenario":{"type":"object","description":"The scenario: an object with name, setup, steps and assert."}
            },"required":["scenario"],"additionalProperties":false}
            """,
            StartInBackground, mutating: true),

        ToolDef.Async(
            "scenario_status",
            "Reports on the scenario started with scenario_start: state (none, running, finished, failed), the steps done so " +
            "far and, once finished, the same report scenario_run returns. With wait it returns as soon as the scenario " +
            "is over or after that many seconds, whichever comes first, so you do not have to poll in a tight loop.",
            """
            {"type":"object","properties":{
              "wait":{"type":"number","minimum":0,"maximum":50,"default":0,"description":"Real seconds to wait for the scenario to finish before answering."}
            },"additionalProperties":false}
            """,
            Status, maxSeconds: MaxStatusWaitSeconds + 5),
    ];

    /// <summary>Kept under the 60 s after which Claude Code's MCP client gives up on a call.</summary>
    private const double MaxStatusWaitSeconds = 50;

    // --- one scenario at a time, optionally in the background -----------------------------------

    /// <summary>The run whose steps are being executed, for scenario_status. Main thread only.</summary>
    private static RunState? live;
    private static string liveName = "";
    private static long liveStarted;

    /// <summary>The job of the last scenario_start. Nobody waits on it: scenario_status reads its outcome.</summary>
    private static MainThread.Job? background;
    private static string backgroundName = "";

    private static JsonObject StartInBackground(JsonObject args)
    {
        JsonObject scenario = Load(args);
        if (live != null) { throw new ToolException($"The scenario \"{liveName}\" is still running. Wait for it with scenario_status."); }
        if (background is { Completion.Task.IsCompleted: false }) { throw new ToolException($"The scenario \"{backgroundName}\" is about to start. Wait for it with scenario_status."); }

        ToolDef run = ToolRegistry.Find("scenario_run") ?? throw new ToolException("scenario_run is not registered.");
        backgroundName = Args.Str(scenario, "name") ?? "scenario";
        background = new MainThread.Job(run, new JsonObject { ["scenario"] = scenario.DeepClone() });
        MainThread.Enqueue(background);

        return new JsonObject
        {
            ["started"] = true,
            ["name"] = backgroundName,
            ["note"] = "Call scenario_status (with wait up to 50) until state is finished or failed.",
        };
    }

    private static IEnumerator<ToolResult?> Status(JsonObject args)
    {
        double wait = Math.Clamp(Args.Num(args, "wait") ?? 0, 0, MaxStatusWaitSeconds);
        long started = Stopwatch.GetTimestamp();
        while (background is { Completion.Task.IsCompleted: false } && Stopwatch.GetElapsedTime(started).TotalSeconds < wait)
        {
            yield return null;
        }

        if (background is not { } job)
        {
            yield return new ToolResult(new JsonObject { ["state"] = "none", ["note"] = "No scenario was started with scenario_start since BaroRemote loaded." });
            yield break;
        }

        var status = new JsonObject { ["name"] = backgroundName };
        if (!job.Completion.Task.IsCompleted)
        {
            status["state"] = "running";
            if (live != null)
            {
                status["seconds"] = JsonUtil.R(Stopwatch.GetElapsedTime(liveStarted).TotalSeconds, 1);
                status["steps_done"] = live.Steps.DeepClone();
            }
        }
        else
        {
            ToolResult result = job.Completion.Task.Result;
            if (result.IsError)
            {
                // The scenario could not run at all (another one was running, a malformed file, the plugin unloading).
                status["state"] = "failed";
                status["error"] = ErrorOf(result);
            }
            else
            {
                status["state"] = "finished";
                status["passed"] = Args.Bool(result.Data, "passed") ?? false;
                status["report"] = result.Data.DeepClone();
            }
        }
        yield return new ToolResult(status);
    }

    private static IEnumerator<ToolResult?> Run(JsonObject args)
    {
        JsonObject scenario = Load(args);
        if (live != null)
        {
            throw new ToolException($"The scenario \"{liveName}\" is still running. Two scenarios would fight over the same round.");
        }

        var state = new RunState();
        live = state;
        liveName = Args.Str(scenario, "name") ?? "scenario";
        liveStarted = Stopwatch.GetTimestamp();
        int settingsMark = ModSettingsTools.Mark();
        int timeScaleBefore = TimeScale.Current;
        try
        {
            IEnumerator<ToolResult?> steps = RunScenario(scenario, liveName, state, settingsMark);
            while (steps.MoveNext()) { yield return steps.Current; }
        }
        finally
        {
            // Also reached when the caller gave up and the job was dropped, or when a step threw:
            // the settings of the mod under test must not stay changed for the next scenario.
            live = null;
            TimeScale.Set(timeScaleBefore);
            foreach (string problem in ModSettingsTools.Restore(settingsMark)) { Log.Warning(problem); }
        }
    }

    /// <summary>
    /// The scenario is passed in the call. The plugin does not read files a caller names:
    /// the agent or the test script reads the scenario file and sends its content.
    /// </summary>
    private static JsonObject Load(JsonObject args) =>
        Args.Obj(args, "scenario") ?? throw new ToolException("Pass the scenario as the object \"scenario\" (the content of a scenario .json file).");

    /// <summary>Runs another tool inside the scenario and keeps its failure as a value.</summary>
    private sealed class SubCall(string tool, JsonObject args)
    {
        private IEnumerator<ToolResult?>? steps;
        public ToolResult? Result { get; private set; }

        /// <summary>Advances by one update. Returns true once <see cref="Result"/> is set.</summary>
        public bool Step()
        {
            try
            {
                if (steps == null)
                {
                    ToolDef def = ToolRegistry.Find(tool) ?? throw new ToolException($"Unknown tool \"{tool}\".");
                    if (def.Name.StartsWith("scenario_", StringComparison.Ordinal)) { throw new ToolException("A scenario cannot run or start another scenario."); }
                    def.RejectUnknownArgs(args);
                    steps = def.Run(args);
                }
                if (!steps.MoveNext())
                {
                    Result = ToolResult.Error($"{tool} ended without a result.");
                    return true;
                }
                if (steps.Current is not { } result) { return false; }
                Result = result;
            }
            catch (ToolException e)
            {
                Result = ToolResult.Error(e.Message);
            }
            catch (Exception e)
            {
                Log.Error($"Scenario step {tool} threw an exception.", e);
                Result = ToolResult.Error($"{tool} threw {e.GetType().Name}: {e.Message}");
            }
            steps?.Dispose();
            return true;
        }
    }

    private sealed class RunState
    {
        public readonly JsonArray Steps = [];
        public readonly Dictionary<string, int> Refs = new(StringComparer.OrdinalIgnoreCase);
        public string? Failure;

        public void Record(string phase, string what, bool ok, string? detail = null, JsonObject? data = null)
        {
            var entry = new JsonObject { ["phase"] = phase, ["step"] = what, ["ok"] = ok };
            if (detail != null) { entry["detail"] = detail; }
            if (data != null && !ok) { entry["result"] = data.DeepClone(); }
            Steps.Add(entry);
            if (!ok) { Failure ??= $"{phase}: {what}: {detail}"; }
        }
    }

    private static string ErrorOf(ToolResult result)
        => Args.Str(result.Data, "error") ?? result.Data.ToJsonString(JsonUtil.Compact);

    /// <summary>Error lines since <paramref name="cursor"/> that the scenario does not ignore, shortened for the report.</summary>
    private static JsonArray CollectLog(long cursor, long endCursor, string[] ignored, bool redNotices)
    {
        var lines = new JsonArray();
        foreach (LogEntry entry in LogCapture.Read(cursor, redNotices ? LogLevel.Warning : LogLevel.Error, null, 400, out _, out _))
        {
            if (entry.Cursor >= endCursor) { break; }
            if (redNotices != entry.IsRedNotice) { continue; }
            if (ignored.Any(text => entry.Text.Contains(text, StringComparison.OrdinalIgnoreCase))) { continue; }
            if (lines.Count < 25) { lines.Add(entry.Text.Length > 1500 ? entry.Text[..1500] + " ..." : entry.Text); }
        }
        return lines;
    }

    /// <summary>Fills in references, turning an unknown <c>${name}</c> into a recorded failure instead of an exception.</summary>
    private static JsonObject? Resolve(JsonObject source, ConditionContext context, RunState state, string phase, string what)
    {
        try
        {
            return Conditions.ResolveRefs(source, context);
        }
        catch (ToolException e)
        {
            state.Record(phase, what, false, e.Message);
            return null;
        }
    }

    private static IEnumerator<ToolResult?> RunScenario(JsonObject scenario, string name, RunState state, int settingsMark)
    {
        long reportLogCursor = LogCapture.NextCursor;
        long reportEventCursor = GameEvents.NextCursor;
        long logCursor = reportLogCursor;
        long eventCursor = reportEventCursor;
        long started = Stopwatch.GetTimestamp();

        bool allowErrors = Args.Bool(scenario, "allow_log_errors") ?? false;
        string[] ignored = (Args.Arr(scenario, "ignore_log_errors") ?? []).Select(n => n?.ToString() ?? "").Where(s => s.Length > 0)
            .Concat(RedNoticesThatAreNotErrors).ToArray();
        JsonArray? previousRoundErrors = null;
        double simStart = MainThread.SimTime;
        var assertions = new JsonArray();

        bool TimedOut()
        {
            if (Stopwatch.GetElapsedTime(started).TotalSeconds <= MaxScenarioSeconds) { return false; }
            state.Record("run", "time limit", false, $"The scenario ran longer than {MaxScenarioSeconds:0} s.");
            return true;
        }

        JsonObject setup = Args.Obj(scenario, "setup") ?? [];
        Log.Info($"Scenario \"{name}\" starts.");

        // --- time scale: for the whole scenario, put back by Run when the scenario is over ---
        if (Args.Has(scenario, "time_scale"))
        {
            try
            {
                TimeScale.Set(TimeTools.ParseScale(Args.Num(scenario, "time_scale") ?? 1));
            }
            catch (ToolException e)
            {
                state.Record("setup", "time_scale", false, e.Message);
            }
        }

        // --- setup: mods ---
        foreach (JsonNode? mod in Args.Arr(setup, "mods") ?? [])
        {
            string modName = mod?.ToString() ?? "";
            bool enabled = ContentPackageManager.EnabledPackages.Regular.Any(pkg => pkg.Name.Equals(modName, StringComparison.OrdinalIgnoreCase));
            state.Record("setup", $"mod {modName} enabled", enabled,
                enabled ? null : $"The package \"{modName}\" is not enabled. Start the server with it (barotest.sh --mod {modName}) or call mods_set_enabled.");
            if (!enabled) { continue; }
            // Its plugin settings start at their defaults, not at what the host's settings file holds (put back in teardown).
            List<string> reset = ModSettingsTools.ResetToDefaults(modName);
            if (reset.Count > 0)
            {
                state.Record("setup", $"mod {modName} settings at their defaults ({string.Join(", ", reset)} reset)", true, null);
            }
        }

        // --- setup: round ---
        if (state.Failure == null && GameState.RoundRunning && setup.ContainsKey("round"))
        {
            // A round left over by an earlier scenario (teardown.keep_round) or by hand. What ending it
            // logs belongs to that round: it is reported, under its own name, and does not fail this scenario.
            var end = new SubCall("round_end", []);
            while (!end.Step()) { yield return null; }
            if (end.Result!.IsError) { state.Record("setup", "end previous round", false, ErrorOf(end.Result)); }

            previousRoundErrors = CollectLog(logCursor, long.MaxValue, ignored, redNotices: false);
            logCursor = LogCapture.NextCursor;
            eventCursor = GameEvents.NextCursor;
        }
        var context = new ConditionContext(state.Refs, eventCursor, logCursor);

        if (state.Failure == null && !setup.ContainsKey("round"))
        {
            // Without "round" nothing is started or ended: the scenario works in the round that is
            // running, or in the lobby (mod tools, or steps that start rounds themselves).
            int n = 1;
            foreach (Character member in GameState.RoundRunning
                         ? Character.CharacterList.Where(c => c.TeamID == CharacterTeamType.Team1 && c.IsHuman && !c.Removed)
                         : [])
            {
                state.Refs[$"crew{n++}"] = member.ID;
            }
        }
        else if (state.Failure == null)
        {
            var start = new SubCall("round_start", Args.Obj(setup, "round")?.DeepClone() as JsonObject ?? []);
            while (!start.Step()) { yield return null; }
            state.Record("setup", "round_start", !start.Result!.IsError, start.Result.IsError ? ErrorOf(start.Result) : null);
            if (!start.Result.IsError)
            {
                // The crew is addressable as $crew1, $crew2, ... in the order round_start reports it.
                int n = 1;
                foreach (JsonNode? member in start.Result.Data["crew"] as JsonArray ?? [])
                {
                    if (member is JsonObject crewMember && Args.Has(crewMember, "id")) { state.Refs[$"crew{n++}"] = Args.Int(crewMember, "id", 0); }
                }
            }
        }

        // --- setup: spawns ---
        foreach (JsonNode? node in state.Failure == null ? Args.Arr(setup, "spawns") ?? [] : [])
        {
            if (node is not JsonObject spawn) { state.Record("setup", "spawn", false, "Each spawn must be an object."); break; }
            var spawnArgs = (JsonObject)spawn.DeepClone();
            string? refName = Args.Str(spawnArgs, "ref");
            spawnArgs.Remove("ref");

            string label = $"spawn {Args.Str(spawn, "prefab")}" + (refName != null ? $" as ${refName}" : "");
            if (Resolve(spawnArgs, context, state, "setup", label) is not { } resolvedSpawn) { break; }
            var call = new SubCall("world_spawn", resolvedSpawn);
            while (!call.Step()) { yield return null; }
            state.Record("setup", label, !call.Result!.IsError, call.Result.IsError ? ErrorOf(call.Result) : null);
            if (call.Result.IsError) { break; }
            if (refName != null) { state.Refs[refName] = Args.Int(call.Result.Data, "id", 0); }
        }

        // --- setup: names for entities that already exist ---
        foreach (KeyValuePair<string, JsonNode?> pair in state.Failure == null ? Args.Obj(setup, "refs") ?? [] : [])
        {
            string? problem = null;
            try
            {
                List<Entity> found = Conditions.Resolve(pair.Value, context);
                if (found.Count == 0) { problem = "No entity matches " + pair.Value?.ToJsonString(JsonUtil.Compact); }
                else { state.Refs[pair.Key] = found[0].ID; }
            }
            catch (ToolException e)
            {
                problem = e.Message;
            }
            state.Record("setup", $"ref ${pair.Key}", problem == null, problem);
            if (problem != null) { break; }
        }

        // --- setup: property overrides ---
        foreach (JsonNode? node in state.Failure == null ? Args.Arr(setup, "set") ?? [] : [])
        {
            if (node is not JsonObject set) { state.Record("setup", "set", false, "Each set entry must be an object."); break; }
            if (Resolve(set, context, state, "setup", $"set {Args.Str(set, "property")}") is not { } resolvedSet) { break; }
            var call = new SubCall("world_set", resolvedSet);
            while (!call.Step()) { yield return null; }
            state.Record("setup", $"set {Args.Str(set, "property")}", !call.Result!.IsError, call.Result.IsError ? ErrorOf(call.Result) : null);
            if (call.Result.IsError) { break; }
        }

        // --- setup: plugin settings of other mods (put back in teardown) ---
        foreach (JsonNode? node in state.Failure == null ? Args.Arr(setup, "settings") ?? [] : [])
        {
            if (node is not JsonObject setting) { state.Record("setup", "setting", false, "Each settings entry must be an object."); break; }
            var call = new SubCall("mods_settings_set", (JsonObject)setting.DeepClone());
            while (!call.Step()) { yield return null; }
            state.Record("setup", $"setting {Args.Str(setting, "package")}/{Args.Str(setting, "setting")}", !call.Result!.IsError, call.Result.IsError ? ErrorOf(call.Result) : null);
            if (call.Result.IsError) { break; }
        }

        // --- steps ---
        long stepsStarted = Stopwatch.GetTimestamp();
        double stepsSimStart = MainThread.SimTime;
        int index = 0;
        foreach (JsonNode? node in state.Failure == null ? Args.Arr(scenario, "steps") ?? [] : [])
        {
            index++;
            if (TimedOut()) { break; }
            if (node is not JsonObject step) { state.Record("steps", $"#{index}", false, "Each step must be an object."); break; }

            if (Args.Str(step, "call") is { } tool)
            {
                if (Resolve(Args.Obj(step, "args") ?? [], context, state, "steps", $"#{index} call {tool}") is not { } callArgs) { break; }
                var call = new SubCall(tool, callArgs);
                while (!call.Step()) { yield return null; }

                bool expectError = Args.Bool(step, "expect_error") ?? false;
                bool ok = call.Result!.IsError == expectError;
                string? detail = ok ? null : expectError ? "The call was expected to fail but succeeded." : ErrorOf(call.Result);
                state.Record("steps", $"#{index} call {tool}", ok, detail, call.Result.Data);
                if (!ok) { break; }

                // A reloaded plugin reads its settings from the host's settings file again: the mods under test go
                // back to their defaults and to the scenario's own settings, as in setup.
                if (tool == "mods_reload" && !call.Result.IsError)
                {
                    foreach (JsonNode? mod in Args.Arr(setup, "mods") ?? [])
                    {
                        string modName = mod?.ToString() ?? "";
                        List<string> reset = ModSettingsTools.ResetToDefaults(modName);
                        if (reset.Count > 0)
                        {
                            state.Record("steps", $"#{index} mod {modName} settings at their defaults again ({string.Join(", ", reset)} reset)", true, null);
                        }
                    }
                    bool settingsOk = true;
                    foreach (JsonNode? settingNode in Args.Arr(setup, "settings") ?? [])
                    {
                        if (settingNode is not JsonObject setting) { continue; }
                        var again = new SubCall("mods_settings_set", (JsonObject)setting.DeepClone());
                        while (!again.Step()) { yield return null; }
                        if (!again.Result!.IsError) { continue; }
                        state.Record("steps", $"#{index} setting {Args.Str(setting, "package")}/{Args.Str(setting, "setting")} after the reload", false, ErrorOf(again.Result));
                        settingsOk = false;
                        break;
                    }
                    if (!settingsOk) { break; }
                }

                // "ref" names the entity a call returned: the spawned one, or the first one of a list.
                if (Args.Str(step, "ref") is { } refName)
                {
                    JsonObject? named = Args.Has(call.Result.Data, "id")
                        ? call.Result.Data
                        : (call.Result.Data["entities"] as JsonArray)?.FirstOrDefault() as JsonObject;
                    if (named != null && Args.Has(named, "id"))
                    {
                        state.Refs[refName] = Args.Int(named, "id", 0);
                    }
                    else
                    {
                        state.Record("steps", $"#{index} ref ${refName}", false, $"{tool} returned no entity to name.");
                        break;
                    }
                }
            }
            else if (step.ContainsKey("tick"))
            {
                double seconds = Math.Clamp(Args.Num(step, "tick") ?? 1, 0, 600);
                string? problem = null;
                IEnumerator<bool> wait = TimeTools.Wait(seconds, () => false);
                while (true)
                {
                    try
                    {
                        if (!wait.MoveNext()) { break; }
                    }
                    catch (ToolException e)
                    {
                        problem = e.Message;
                        break;
                    }
                    yield return null;
                }
                state.Record("steps", $"#{index} tick {seconds:0.##} s", problem == null, problem);
                if (problem != null) { break; }
            }
            else if (step["wait_until"] is JsonObject condition)
            {
                double timeout = Math.Clamp(Args.Num(step, "timeout") ?? 30, 0, 600);
                ConditionResult? last = null;
                string? problem = null;
                double waitStart = MainThread.SimTime;
                IEnumerator<bool> wait = TimeTools.Wait(timeout, () => (last = Conditions.Evaluate(condition, context)).Passed);
                while (true)
                {
                    try
                    {
                        if (!wait.MoveNext()) { break; }
                    }
                    catch (ToolException e)
                    {
                        problem = e.Message;
                        break;
                    }
                    yield return null;
                }

                bool met = problem == null && last is { Passed: true };
                problem ??= met ? null : $"not met within {timeout:0.##} s: expected {last?.Expected}, was {last?.Actual}";
                state.Record("steps", $"#{index} wait_until {last?.Description}", met,
                    met ? $"after {MainThread.SimTime - waitStart:0.0} s" : problem);
                if (!met) { break; }
            }
            else
            {
                state.Record("steps", $"#{index}", false, "A step needs \"call\", \"tick\" or \"wait_until\".");
                break;
            }
        }

        double stepsSeconds = Stopwatch.GetElapsedTime(stepsStarted).TotalSeconds;
        double stepsSimSeconds = MainThread.SimTime - stepsSimStart;

        // --- assertions: all of them are checked, so one report shows everything that is wrong ---
        bool reachedAssertions = state.Failure == null;
        if (reachedAssertions)
        {
            int number = 0;
            foreach (JsonNode? node in Args.Arr(scenario, "assert") ?? [])
            {
                number++;
                ConditionResult result;
                try
                {
                    result = Conditions.Evaluate(node, context);
                }
                catch (ToolException e)
                {
                    result = new ConditionResult(false, $"assertion #{number}", "a valid condition", e.Message);
                }

                JsonObject json = result.ToJson();
                json["index"] = number;
                assertions.Add(json);
                if (!result.Passed) { state.Failure ??= $"assert #{number}: {result.Description}: expected {result.Expected}, was {result.Actual}"; }
            }
        }

        // --- what the game logged during the run ---
        // An error is a line the game flagged as one. Lines that are only printed in red are listed
        // as warnings: they do not fail the scenario unless it asks for that.
        long runEndCursor = LogCapture.NextCursor;
        JsonArray logErrors = CollectLog(logCursor, runEndCursor, ignored, redNotices: false);
        JsonArray logWarnings = CollectLog(logCursor, runEndCursor, ignored, redNotices: true);
        if (logErrors.Count > 0 && !allowErrors)
        {
            state.Failure ??= $"log: {logErrors.Count} error(s) were logged during the run, first: {FirstLine(logErrors[0]!.ToString())}";
        }
        if (logWarnings.Count > 0 && (Args.Bool(scenario, "fail_on_log_warnings") ?? false))
        {
            state.Failure ??= $"log: {logWarnings.Count} red line(s) were logged during the run, first: {FirstLine(logWarnings[0]!.ToString())}";
        }

        // --- teardown ---
        JsonObject teardown = Args.Obj(scenario, "teardown") ?? [];
        bool keepRound = Args.Bool(teardown, "keep_round") ?? false;
        bool roundEnded = false;
        if (!keepRound && GameState.RoundRunning)
        {
            var end = new SubCall("round_end", []);
            while (!end.Step()) { yield return null; }
            if (end.Result!.IsError) { state.Record("teardown", "round_end", false, ErrorOf(end.Result)); }
            roundEnded = true;
        }

        foreach (string problem in ModSettingsTools.Restore(settingsMark))
        {
            state.Record("teardown", "restore settings", false, problem);
        }

        // Ending a round runs mod code too (cleanup hooks, Dispose of round objects). Its errors
        // belong to this scenario, not to whichever one starts the next round.
        JsonArray teardownErrors = roundEnded ? CollectLog(runEndCursor, long.MaxValue, ignored, redNotices: false) : [];
        if (teardownErrors.Count > 0 && !allowErrors && !(Args.Bool(teardown, "allow_log_errors") ?? false))
        {
            state.Failure ??= $"log: {teardownErrors.Count} error(s) were logged while the round ended, first: {FirstLine(teardownErrors[0]!.ToString())}";
        }

        bool passed = state.Failure == null;
        Log.Info($"Scenario \"{name}\" {(passed ? "PASSED" : "FAILED: " + state.Failure)}");

        var report = new JsonObject
        {
            ["name"] = name,
            ["passed"] = passed,
            ["seconds"] = JsonUtil.R(Stopwatch.GetElapsedTime(started).TotalSeconds, 1),
            ["sim_seconds"] = JsonUtil.R(MainThread.SimTime - simStart, 1),
            ["time_scale"] = TimeScale.Current,
            ["steps"] = state.Steps,
            ["assertions"] = assertions,
            ["assertions_checked"] = reachedAssertions,
            ["log_errors"] = logErrors,
            ["log_warnings"] = logWarnings,
            ["teardown_log_errors"] = teardownErrors,
            ["logs_cursor"] = reportLogCursor,
            ["events_cursor"] = reportEventCursor,
        };
        // The speed the steps really ran at. Loading a round is real time and would hide it in "seconds".
        if (stepsSeconds >= 1) { report["sim_speed"] = JsonUtil.R(stepsSimSeconds / stepsSeconds, 1); }
        if (previousRoundErrors is { Count: > 0 })
        {
            report["previous_round_log_errors"] = previousRoundErrors;
            report["previous_round_note"] = "Logged while setup ended a round that was still running. They belong to that round, not to this scenario, and are not counted.";
        }
        if (keepRound && GameState.RoundRunning)
        {
            report["teardown_note"] = "The round was kept running (teardown.keep_round): errors it logs when it ends are not part of this report.";
        }
        if (!passed) { report["failure"] = state.Failure; }
        if (!reachedAssertions) { report["note"] = "Setup or a step failed, so the assertions were not checked."; }
        yield return new ToolResult(report);
    }

    private static string FirstLine(string text)
    {
        int newline = text.IndexOf('\n');
        string line = newline > 0 ? text[..newline] : text;
        return line.Length > 300 ? line[..300] + " ..." : line;
    }
}
