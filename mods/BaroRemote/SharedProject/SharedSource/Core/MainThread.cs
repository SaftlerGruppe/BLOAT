using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json.Nodes;
using Barotrauma;
using BaroRemote.Tools;

namespace BaroRemote.Core;

/// <summary>
/// Hands tool calls from the HTTP threads over to the game's main thread.
/// </summary>
/// <remarks>
/// The HTTP threads never touch game objects. They enqueue a <see cref="Job"/> and wait for its
/// <see cref="TaskCompletionSource{TResult}"/>. <see cref="Pump"/> runs in the game's pre-update hook,
/// starts queued jobs under a time budget and advances running ones by one step per update.
/// </remarks>
public static class MainThread
{
    public sealed class Job(ToolDef tool, JsonObject args)
    {
        public readonly ToolDef Tool = tool;
        public readonly JsonObject Args = args;
        public readonly TaskCompletionSource<ToolResult> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IEnumerator<ToolResult?>? Steps;

        /// <summary>Set by the main thread when the job is picked up.</summary>
        public volatile bool Started;

        /// <summary>Set by the HTTP thread when it stops waiting, so the main thread drops the job.</summary>
        public volatile bool Abandoned;
    }

    /// <summary>Time per update spent on starting queued jobs before the rest waits for the next update.</summary>
    private const double StartBudgetMs = 4.0;

    private static readonly ConcurrentQueue<Job> Incoming = new();
    private static readonly List<Job> Running = [];

    private static long lastPumpTimestamp;
    private static int snapshotCountdown;
    private static volatile string stateSnapshot = "";

    /// <summary>Seconds of simulated game time since the plugin loaded. Stands still while the game is paused.</summary>
    public static double SimTime { get; private set; }

    /// <summary>
    /// Simulated seconds that passed per real second, measured over the last second or so.
    /// About 1 at the game's own pace, about the time scale when one is set, 0 while paused.
    /// </summary>
    public static double SimSpeed { get; private set; } = 1;

    private static long speedWindowStart;
    private static double speedWindowSimTime;

    /// <summary>Number of game updates seen since the plugin loaded.</summary>
    public static long UpdateCount { get; private set; }

    /// <summary>True on the first update and afterwards: content has finished loading and the game loop runs.</summary>
    public static bool HasTicked => Interlocked.Read(ref lastPumpTimestamp) != 0;

    public static double SecondsSinceLastUpdate
    {
        get
        {
            long last = Interlocked.Read(ref lastPumpTimestamp);
            return last == 0 ? double.PositiveInfinity : Stopwatch.GetElapsedTime(last).TotalSeconds;
        }
    }

    private static volatile string? busyWith;

    /// <summary>
    /// What the main thread is doing when a tool is about to block it for many seconds, or null. Cleared at
    /// the end of an update that has picked up every queued call. Readable from any thread.
    /// </summary>
    /// <remarks>
    /// A singleplayer round loads inside one game update, so the loop stands still for 5 to 30 s. Calls that
    /// arrive meanwhile wait for it instead of being refused as "game not ready": a scenario that had just
    /// started its round looked like a broken game to whoever polled scenario_status.
    /// </remarks>
    public static string? BusyWith => busyWith;

    /// <summary>Announces work that blocks the main thread until the next update. Main thread only.</summary>
    public static void BlockingUntilNextUpdate(string what) => busyWith = what;

    /// <summary>The latest <c>game_state</c> as JSON text, refreshed by the main thread. Readable from any thread.</summary>
    public static string StateSnapshot => stateSnapshot;

    /// <summary>
    /// Guards game access in debug builds: everything that touches game objects must run inside <see cref="Pump"/>.
    /// </summary>
    [Conditional("DEBUG")]
    public static void Assert()
    {
        if (Thread.CurrentThread != GameMain.MainThread)
        {
            throw new InvalidOperationException("BaroRemote: game state was accessed from outside the main thread.");
        }
    }

    public static void Enqueue(Job job) => Incoming.Enqueue(job);

    /// <summary>Called once per game update, on the main thread.</summary>
    public static void Pump(float deltaTime)
    {
        UpdateCount++;
        if (!GameState.IsPaused) { SimTime += deltaTime; }

        if (speedWindowStart == 0)
        {
            speedWindowStart = Stopwatch.GetTimestamp();
            speedWindowSimTime = SimTime;
        }
        else if (Stopwatch.GetElapsedTime(speedWindowStart).TotalSeconds is >= 1 and var window)
        {
            SimSpeed = (SimTime - speedWindowSimTime) / window;
            speedWindowStart = Stopwatch.GetTimestamp();
            speedWindowSimTime = SimTime;
        }

        if (--snapshotCountdown <= 0)
        {
            snapshotCountdown = 15;
            try
            {
                stateSnapshot = GameState.Capture().ToJsonString(JsonUtil.Compact);
            }
            catch (Exception e)
            {
                stateSnapshot = new JsonObject { ["error"] = "game_state failed: " + e.Message }.ToJsonString(JsonUtil.Compact);
            }
        }

        for (int i = Running.Count - 1; i >= 0; i--)
        {
            if (Step(Running[i])) { Running.RemoveAt(i); }
        }

        long start = Stopwatch.GetTimestamp();
        while (Incoming.TryDequeue(out Job? job))
        {
            if (job.Abandoned) { continue; }
            job.Started = true;
            if (!Step(job)) { Running.Add(job); }
            if (Stopwatch.GetElapsedTime(start).TotalMilliseconds > StartBudgetMs) { break; }
        }

        // Only once every call that queued up meanwhile has been picked up: a waiting HTTP thread
        // must never see "not busy" and "not started" together.
        if (Incoming.IsEmpty) { busyWith = null; }

        Interlocked.Exchange(ref lastPumpTimestamp, Stopwatch.GetTimestamp());
    }

    /// <summary>Advances a job by one step. Returns true once the job is over.</summary>
    private static bool Step(Job job)
    {
        if (job.Abandoned)
        {
            job.Steps?.Dispose();
            return true;
        }

        try
        {
            job.Steps ??= ToolRegistry.Begin(job.Tool, job.Args);
            if (!job.Steps.MoveNext())
            {
                job.Completion.TrySetResult(ToolResult.Error($"Tool {job.Tool.Name} ended without a result."));
                return true;
            }
            if (job.Steps.Current is not { } result) { return false; }
            job.Completion.TrySetResult(result);
        }
        catch (ToolException e)
        {
            job.Completion.TrySetResult(ToolResult.Error(e.Message));
        }
        catch (Exception e)
        {
            Log.Error($"Tool {job.Tool.Name} threw an exception.", e);
            job.Completion.TrySetResult(ToolResult.Error($"{job.Tool.Name} threw {e.GetType().Name}: {e.Message}"));
        }

        job.Steps?.Dispose();
        return true;
    }

    /// <summary>Fails everything that is queued or running. Called when the plugin unloads.</summary>
    public static void Shutdown()
    {
        while (Incoming.TryDequeue(out Job? job))
        {
            job.Completion.TrySetResult(ToolResult.Error("BaroRemote is unloading."));
        }
        foreach (Job job in Running)
        {
            job.Steps?.Dispose();
            job.Completion.TrySetResult(ToolResult.Error("BaroRemote is unloading."));
        }
        Running.Clear();
        Interlocked.Exchange(ref lastPumpTimestamp, 0);
        speedWindowStart = 0;
        busyWith = null;
    }
}
