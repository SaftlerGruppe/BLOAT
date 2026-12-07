using Barotrauma;
using Barotrauma.Sounds;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace SonarExpanded.Pinging;

/// <summary>
/// D35 (user, 2026-12-07): sonar pings rise slightly in pitch as they play, from 0.9 to 1.1 of their normal pitch
/// over 1.5 s, which makes the sweep drawn on the waterfall believable. Works on whatever ping sound is played:
/// vanilla's (<c>SonarPing*.ogg</c>) or Real Sonar's (<c>sonarPing*</c>, its tails <c>sonarTail*</c> at the end
/// pitch). Nothing is replaced or re-encoded: only the playing sound's pitch changes, on this client.
/// </summary>
/// <remarks>
/// Real Sonar plays its pings through the same <c>SoundPlayer.PlaySound</c> overload (and adjusts their volume
/// there); this only touches the pitch, so its volume settings, damage and effects are unchanged. The game changes
/// pitch by playing faster or slower, so a ping also gets very slightly shorter overall.
/// </remarks>
internal static class PingSoundGlide
{
    private const float StartPitch = 0.9f, EndPitch = 1.1f;
    private const float GlideSeconds = 1.5f;

    private readonly record struct Gliding(SoundChannel Channel, double Start, float BasePitch);

    private static readonly List<Gliding> gliding = new();

    public static void Clear() => gliding.Clear();

    private enum Kind { None, Ping, Tail }

    private static Kind KindOf(Sound? sound)
    {
        string? file = sound?.Filename;
        if (string.IsNullOrEmpty(file)) { return Kind.None; }
        string name = Path.GetFileName(file);
        if (name.StartsWith("sonarping", StringComparison.OrdinalIgnoreCase)) { return Kind.Ping; }
        if (name.StartsWith("sonartail", StringComparison.OrdinalIgnoreCase)) { return Kind.Tail; }
        return Kind.None;
    }

    /// <summary>The glide's pitch <paramref name="seconds"/> after the ping started (even steps in musical pitch).</summary>
    private static float PitchAt(double seconds) =>
        StartPitch * MathF.Pow(EndPitch / StartPitch, (float)Math.Clamp(seconds / GlideSeconds, 0.0, 1.0));

    [HarmonyPatch(typeof(SoundPlayer), nameof(SoundPlayer.PlaySound),
        new[] { typeof(Sound), typeof(Vector2), typeof(float?), typeof(float?), typeof(float?), typeof(Hull), typeof(bool), typeof(bool) })]
    private static class PlaySoundPatch
    {
        private static void Prefix(Sound sound, ref float? freqMult, out Kind __state)
        {
            __state = KindOf(sound);
            if (__state == Kind.None) { return; }
            // Start at the glide's first pitch (tails come after the glide, at its last pitch).
            float pitch = (freqMult ?? 1.0f) * (__state == Kind.Ping ? StartPitch : EndPitch);
            freqMult = Math.Clamp(pitch, SoundChannel.MinFrequencyMultiplier, SoundChannel.MaxFrequencyMultiplier);
        }

        private static void Postfix(SoundChannel __result, float? freqMult, Kind __state)
        {
            if (__state != Kind.Ping || __result == null) { return; }
            gliding.Add(new Gliding(__result, Timing.TotalTime, (freqMult ?? StartPitch) / StartPitch));
        }
    }

    /// <summary>Moves the playing pings along their glide, once per frame.</summary>
    [HarmonyPatch(typeof(SoundPlayer), nameof(SoundPlayer.Update))]
    private static class UpdatePatch
    {
        private static void Postfix()
        {
            if (gliding.Count == 0) { return; }
            double now = Timing.TotalTime;
            for (int i = gliding.Count - 1; i >= 0; i--)
            {
                Gliding g = gliding[i];
                double seconds = now - g.Start;
                if (!g.Channel.IsPlaying || seconds > GlideSeconds + 0.5)
                {
                    gliding.RemoveAt(i);
                    continue;
                }
                g.Channel.FrequencyMultiplier = Math.Clamp(g.BasePitch * PitchAt(seconds),
                    SoundChannel.MinFrequencyMultiplier, SoundChannel.MaxFrequencyMultiplier);
            }
        }
    }
}
