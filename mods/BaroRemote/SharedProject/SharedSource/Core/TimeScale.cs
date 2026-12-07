using Barotrauma;
using BaroRemote.Tools;

namespace BaroRemote.Core;

/// <summary>
/// Runs the simulation faster than real time, so tests take less wall time.
/// </summary>
/// <remarks>
/// The game loop (GameMain.Run on the server, GameMain.Update on the client) adds the real time of a
/// frame to <see cref="Timing.Accumulator"/> and then runs one fixed update of <see cref="Timing.Step"/>
/// seconds for every step the accumulator holds. This class adds time to the accumulator, so the same
/// loop runs more of the same fixed updates per frame. The step length stays 1/60 s: physics, AI and
/// timers see ordinary updates, only more of them per real second.
///
/// The pre-update hook runs inside that loop, once per fixed update, also for the updates added here.
/// Adding time on every call would therefore never let the loop end. So only an update the game paid
/// for with real time adds <c>scale - 1</c> extra ones, and the hook then lets those pass untouched.
///
/// The game drops accumulated time above <see cref="Timing.AccumulatorMax"/> only before the loop, where
/// it has just been drained, so the extra updates are not dropped. If the machine cannot run
/// <c>scale</c> updates in the time of one, frames get longer until that check drops real time: the
/// simulation then runs as fast as the machine allows, below the requested scale.
/// </remarks>
public static class TimeScale
{
    public const int Max = 16;

    private static int scale = 1;

    /// <summary>Updates added to the accumulator that have not run yet.</summary>
    private static int addedUpdatesLeft;

    /// <summary>Simulated seconds that are asked to pass per real second. 1 is the game's own pace.</summary>
    public static int Current => scale;

    public static void Set(int value)
    {
        int clamped = Math.Clamp(value, 1, Max);
        if (clamped != scale) { Log.Info($"Time scale {scale}x -> {clamped}x."); }

        // addedUpdatesLeft stays: those updates are in the accumulator already and will still run.
        scale = clamped;
    }

    /// <summary>Called at the start of every game update, on the main thread.</summary>
    public static void BeforeUpdate()
    {
        if (addedUpdatesLeft > 0)
        {
            addedUpdatesLeft--;
            return;
        }
        if (scale <= 1) { return; }

        // A scale set while the instance was empty must not fast-forward the game for players who join later.
        if (ToolRegistry.MutationBlockReason() != null)
        {
            Log.Warning("Players are connected: the time scale is back to 1x.");
            scale = 1;
            return;
        }

        Timing.Accumulator += (scale - 1) * Timing.Step;
        addedUpdatesLeft = scale - 1;
    }
}
