using System.Diagnostics;
using System.Text.Json.Nodes;
using BaroRemote.Core;
using BaroRemote.Testing;

namespace BaroRemote.Tools;

/// <summary>Tools that let simulated time pass.</summary>
public static class TimeTools
{
    public const double MaxTickSeconds = 120;

    /// <summary>Real seconds the simulation may stand still before a wait gives up.</summary>
    private const double StallSeconds = 5;

    public static ToolDef[] Create() =>
    [
        ToolDef.Async(
            "game_tick",
            "Lets the simulation run for a number of simulated seconds and then returns the game state. The game runs " +
            "in real time (60 updates per second), so this takes as long as it says, or that divided by the time scale " +
            "(game_time_scale). Use it after a mutation and before " +
            "an assertion, so AI, physics and status effects have time to act. Fails with the reason if the game is paused. " +
            "Keep one call under about 50 s when your MCP client gives up after a minute (Claude Code does): tick again instead.",
            """{"type":"object","properties":{"seconds":{"type":"number","minimum":0,"maximum":120,"description":"Simulated seconds to wait (at most 120 per call)."}},"required":["seconds"],"additionalProperties":false}""",
            Tick, maxSeconds: MaxTickSeconds + StallSeconds + 5),

        ToolDef.Async(
            "wait_until",
            "Waits until a condition holds, checking it every update, and returns as soon as it does, with the time " +
            "waited. If it does not hold within the timeout the call fails and reports the expected and the actual value. " +
            "Prefer it to game_tick when you know what you are waiting for. Keep the timeout under about 50 s when your " +
            "MCP client gives up after a minute (Claude Code does) and call again if the condition is not met yet; " +
            "for longer waits put the wait into a scenario (scenario_start). " + Conditions.SchemaDescription,
            """
            {"type":"object","properties":{
              "condition":{"type":"object","description":"The condition to wait for."},
              "timeout":{"type":"number","minimum":0,"maximum":120,"default":30,"description":"Simulated seconds to wait at most."}
            },"required":["condition"],"additionalProperties":false}
            """,
            WaitUntil, maxSeconds: MaxTickSeconds + StallSeconds + 5),

        ToolDef.Sync(
            "game_time_scale",
            "Sets how fast the simulation runs: 1 is real time, 8 runs eight game updates in the time of one, so a " +
            "60 s wait takes about 8 s. Every update still simulates 1/60 s, so physics and AI behave as usual; all " +
            "times you pass to tools and scenarios stay simulated seconds. The scale stays until it is set again or " +
            "the plugin unloads, and falls back to 1 when players connect. game_state shows it as time_scale, next to " +
            "sim_speed, the speed actually reached: a busy round on a slow machine stays below the scale. Timers that " +
            "read the wall clock do not speed up (respawn and vote countdowns of the server, Stopwatch or DateTime " +
            "timers in mods). Use it for long waits, and go back to 1 when you want to watch something happen.",
            """{"type":"object","properties":{"scale":{"type":"integer","minimum":1,"maximum":16,"description":"Simulated seconds per real second. 1 = real time."}},"required":["scale"],"additionalProperties":false}""",
            SetTimeScale, mutating: true),
    ];

    private static JsonObject SetTimeScale(JsonObject args)
    {
        TimeScale.Set(ParseScale(Args.Num(args, "scale") ?? throw new ToolException("Missing required argument \"scale\".")));
        return GameState.Capture();
    }

    /// <summary>A time scale as tools and scenarios accept it: a whole number from 1 to <see cref="TimeScale.Max"/>.</summary>
    public static int ParseScale(double value)
    {
        if (value != Math.Floor(value) || value < 1 || value > TimeScale.Max)
        {
            throw new ToolException($"The time scale must be a whole number from 1 to {TimeScale.Max}, not {value:0.###}.");
        }
        return (int)value;
    }

    private static IEnumerator<ToolResult?> Tick(JsonObject args)
    {
        double seconds = Math.Clamp(Args.Num(args, "seconds") ?? 1, 0, MaxTickSeconds);
        IEnumerator<bool> wait = Wait(seconds, () => false);
        while (wait.MoveNext()) { yield return null; }

        JsonObject state = GameState.Capture();
        state["waited"] = JsonUtil.R(seconds);
        yield return new ToolResult(state);
    }

    private static IEnumerator<ToolResult?> WaitUntil(JsonObject args)
    {
        JsonObject condition = Args.Obj(args, "condition") ?? throw new ToolException("Missing required argument \"condition\".");
        double timeout = Math.Clamp(Args.Num(args, "timeout") ?? 30, 0, MaxTickSeconds);
        ConditionContext context = ConditionContext.Now();

        double start = MainThread.SimTime;
        ConditionResult last = Conditions.Evaluate(condition, context);
        IEnumerator<bool> wait = Wait(timeout, () => (last = Conditions.Evaluate(condition, context)).Passed);
        while (wait.MoveNext()) { yield return null; }

        JsonObject result = last.ToJson();
        result["met"] = last.Passed;
        result["waited"] = JsonUtil.R(MainThread.SimTime - start);
        if (!last.Passed) { result["error"] = $"Condition not met within {timeout:0.#} s: {last.Description}: expected {last.Expected}, was {last.Actual}."; }
        yield return new ToolResult(result, IsError: !last.Passed);
    }

    /// <summary>
    /// Waits for <paramref name="seconds"/> of simulated time, or until <paramref name="done"/> returns true.
    /// Each <c>MoveNext</c> is one game update. Throws if the simulation stands still.
    /// </summary>
    /// <remarks>
    /// The wait is counted in simulated time, so a time scale shortens it. The stall check is real
    /// time on purpose: it asks whether the game loop is alive, whatever its pace.
    /// </remarks>
    public static IEnumerator<bool> Wait(double seconds, Func<bool> done)
    {
        double end = MainThread.SimTime + seconds;
        double lastSimTime = MainThread.SimTime;
        long lastProgress = Stopwatch.GetTimestamp();

        while (true)
        {
            if (done()) { yield break; }
            if (MainThread.SimTime >= end) { yield break; }

            if (MainThread.SimTime > lastSimTime)
            {
                lastSimTime = MainThread.SimTime;
                lastProgress = Stopwatch.GetTimestamp();
            }
            else if (Stopwatch.GetElapsedTime(lastProgress).TotalSeconds > StallSeconds)
            {
                throw new ToolException($"game not ready: simulated time is not passing ({GameState.PauseReason ?? "unknown reason"}).");
            }
            yield return true;
        }
    }
}
