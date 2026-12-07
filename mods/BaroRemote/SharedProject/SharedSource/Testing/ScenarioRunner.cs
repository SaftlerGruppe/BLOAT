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
            "tick, wait_until) and assert (conditions). Pass the content of a scenario .json file as \"scenario\". " +
            "It starts its own round and ends it afterwards. Format: docs/SCENARIOS.md in the " +
            "BaroRemote mod folder. A scenario may run for several minutes: use a client timeout of 15 minutes.",
            """
            {"type":"object","properties":{
              "scenario":{"type":"object","description":"The scenario: an object with name, setup, steps and assert."}
            },"required":["scenario"],"additionalProperties":false}
            """,
            Run, mutating: true, maxSeconds: MaxScenarioSeconds + 30),
    ];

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
                    if (def.Name == "scenario_run") { throw new ToolException("A scenario cannot run another scenario."); }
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

    private static IEnumerator<ToolResult?> Run(JsonObject args)
    {
        JsonObject scenario = Load(args);
        string name = Args.Str(scenario, "name") ?? "scenario";

        var state = new RunState();
        long logCursor = LogCapture.NextCursor;
        long eventCursor = GameEvents.NextCursor;
        var context = new ConditionContext(state.Refs, eventCursor, logCursor);
        long started = Stopwatch.GetTimestamp();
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

        // --- setup: mods ---
        foreach (JsonNode? mod in Args.Arr(setup, "mods") ?? [])
        {
            string modName = mod?.ToString() ?? "";
            bool enabled = ContentPackageManager.EnabledPackages.Regular.Any(pkg => pkg.Name.Equals(modName, StringComparison.OrdinalIgnoreCase));
            state.Record("setup", $"mod {modName} enabled", enabled,
                enabled ? null : $"The package \"{modName}\" is not enabled. Start the server with it (barotest.sh --mod {modName}) or call mods_set_enabled.");
        }

        // --- setup: round ---
        if (state.Failure == null && GameState.RoundRunning)
        {
            var end = new SubCall("round_end", []);
            while (!end.Step()) { yield return null; }
            if (end.Result!.IsError) { state.Record("setup", "end previous round", false, ErrorOf(end.Result)); }
        }
        if (state.Failure == null)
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

            var call = new SubCall("world_spawn", Conditions.ResolveRefs(spawnArgs, context));
            while (!call.Step()) { yield return null; }
            string label = $"spawn {Args.Str(spawn, "prefab")}" + (refName != null ? $" as ${refName}" : "");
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
            var call = new SubCall("world_set", Conditions.ResolveRefs((JsonObject)set.DeepClone(), context));
            while (!call.Step()) { yield return null; }
            state.Record("setup", $"set {Args.Str(set, "property")}", !call.Result!.IsError, call.Result.IsError ? ErrorOf(call.Result) : null);
            if (call.Result.IsError) { break; }
        }

        // --- steps ---
        int index = 0;
        foreach (JsonNode? node in state.Failure == null ? Args.Arr(scenario, "steps") ?? [] : [])
        {
            index++;
            if (TimedOut()) { break; }
            if (node is not JsonObject step) { state.Record("steps", $"#{index}", false, "Each step must be an object."); break; }

            if (Args.Str(step, "call") is { } tool)
            {
                JsonObject callArgs = Conditions.ResolveRefs(Args.Obj(step, "args")?.DeepClone() as JsonObject ?? [], context);
                var call = new SubCall(tool, callArgs);
                while (!call.Step()) { yield return null; }

                bool expectError = Args.Bool(step, "expect_error") ?? false;
                bool ok = call.Result!.IsError == expectError;
                string? detail = ok ? null : expectError ? "The call was expected to fail but succeeded." : ErrorOf(call.Result);
                state.Record("steps", $"#{index} call {tool}", ok, detail, call.Result.Data);
                if (!ok) { break; }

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

        // --- errors the game logged during the run ---
        // The game prints the notices that follow "enablecheats" in red; they are no failure.
        var logErrors = new JsonArray();
        bool allowErrors = Args.Bool(scenario, "allow_log_errors") ?? false;
        string[] ignored = (Args.Arr(scenario, "ignore_log_errors") ?? []).Select(n => n?.ToString() ?? "").Where(s => s.Length > 0)
            .Concat(RedNoticesThatAreNotErrors).ToArray();
        foreach (LogEntry entry in LogCapture.Read(logCursor, LogLevel.Error, null, 200, out _, out _))
        {
            if (ignored.Any(text => entry.Text.Contains(text, StringComparison.OrdinalIgnoreCase))) { continue; }
            if (logErrors.Count < 25) { logErrors.Add(entry.Text.Length > 1500 ? entry.Text[..1500] + " ..." : entry.Text); }
        }
        if (logErrors.Count > 0 && !allowErrors)
        {
            state.Failure ??= $"log: {logErrors.Count} error(s) were logged during the run, first: {FirstLine(logErrors[0]!.ToString())}";
        }

        // --- teardown ---
        bool keepRound = Args.Bool(Args.Obj(scenario, "teardown") ?? [], "keep_round") ?? false;
        if (!keepRound && GameState.RoundRunning)
        {
            var end = new SubCall("round_end", []);
            while (!end.Step()) { yield return null; }
            if (end.Result!.IsError) { state.Record("teardown", "round_end", false, ErrorOf(end.Result)); }
        }

        bool passed = state.Failure == null;
        Log.Info($"Scenario \"{name}\" {(passed ? "PASSED" : "FAILED: " + state.Failure)}");

        var report = new JsonObject
        {
            ["name"] = name,
            ["passed"] = passed,
            ["seconds"] = JsonUtil.R(Stopwatch.GetElapsedTime(started).TotalSeconds, 1),
            ["sim_seconds"] = JsonUtil.R(MainThread.SimTime - simStart, 1),
            ["steps"] = state.Steps,
            ["assertions"] = assertions,
            ["assertions_checked"] = reachedAssertions,
            ["log_errors"] = logErrors,
            ["logs_cursor"] = logCursor,
            ["events_cursor"] = eventCursor,
        };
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
