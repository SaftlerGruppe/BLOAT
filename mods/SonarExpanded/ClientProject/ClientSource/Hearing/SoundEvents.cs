using Barotrauma;
using Barotrauma.Sounds;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace SonarExpanded.Hearing;

/// <summary>One creature call: which character made it, which clip, where, and its vanilla audible range.</summary>
/// <remarks><see cref="Synthetic"/>: made up by us for a creature the game has frozen far away.</remarks>
internal readonly record struct CallEvent(Character Source, Sound Sound, Vector2 Position, float Range, float Volume, double Time,
    bool Synthetic = false);

/// <summary>
/// Records every creature call the game tries to play on this client, including those far beyond what the
/// player would hear (the game culls by listener distance inside <c>SoundPlayer.PlaySound</c>, after our prefix).
/// </summary>
/// <remarks>
/// <c>Character.PlaySound</c> picks the clip and calls <c>SoundPlayer.PlaySound</c>; a prefix on the first marks
/// which character is calling, a prefix on the second records the clip. Neither changes what the game plays.
/// Characters frozen far away make no calls; <see cref="HearingModel"/> fills those in.
/// </remarks>
internal static class SoundEvents
{
    /// <summary>Calls are kept this long, enough for the longest clip the waterfall replays.</summary>
    private const double KeepSeconds = 12.0;

    private const int MaxEvents = 512;

    private static readonly List<CallEvent> events = new();

    // The character whose PlaySound is running. Main thread only, like all sound playback calls.
    private static Character? emitter;

    public static IReadOnlyList<CallEvent> Events => events;

    /// <summary>How many calls were ever added; the call at index i has sequence number TotalAdded - Count + i.</summary>
    public static long TotalAdded { get; private set; }

    /// <summary>Sequence number of the first call still kept.</summary>
    public static long FirstSequence => TotalAdded - events.Count;

    /// <summary>Adds a call, for example a synthetic one for a frozen creature.</summary>
    public static void Add(CallEvent call)
    {
        double cutoff = call.Time - KeepSeconds;
        int stale = 0;
        while (stale < events.Count && events[stale].Time < cutoff) { stale++; }
        if (events.Count - stale >= MaxEvents) { stale++; }
        if (stale > 0) { events.RemoveRange(0, Math.Min(stale, events.Count)); }
        events.Add(call);
        TotalAdded++;
    }

    /// <summary>For the debug view: calls recorded in the last <paramref name="seconds"/>, from the game and made up by us.</summary>
    public static (int Game, int Synthetic) CountRecent(double now, double seconds)
    {
        int game = 0, synthetic = 0;
        foreach (CallEvent call in events)
        {
            if (now - call.Time > seconds) { continue; }
            if (call.Synthetic) { synthetic++; } else { game++; }
        }
        return (game, synthetic);
    }

    public static void Clear()
    {
        events.Clear();
        emitter = null;
    }

    [HarmonyPatch(typeof(Character), nameof(Character.PlaySound),
        new[] { typeof(CharacterSound.SoundType), typeof(float), typeof(float) })]
    private static class CharacterPlaySoundPatch
    {
        private static void Prefix(Character __instance) => emitter = __instance;

        private static void Finalizer() => emitter = null;
    }

    [HarmonyPatch(typeof(SoundPlayer), nameof(SoundPlayer.PlaySound),
        new[] { typeof(Sound), typeof(Vector2), typeof(float?), typeof(float?), typeof(float?), typeof(Hull), typeof(bool), typeof(bool) })]
    private static class SoundPlayerPlaySoundPatch
    {
        private static void Prefix(Sound sound, Vector2 position, float? volume, float? range)
        {
            Character? source = emitter;
            if (source == null || sound == null) { return; }
            // Only one clip per PlaySound call; clear so nothing else played meanwhile is attributed to it.
            emitter = null;
            Add(new CallEvent(source, sound, position, range ?? sound.BaseFar, volume ?? sound.BaseGain, Timing.TotalTime));
        }
    }
}
