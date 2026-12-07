using Barotrauma;
using Barotrauma.Items.Components;
using Microsoft.Xna.Framework;

namespace SonarExpanded.Hearing;

/// <summary>
/// D28, reworked 2026-12-07 with the user: what our own pings do to the hydrophones. Each ping is a bright flash
/// that sweeps from the low to the high end, fading in softly, followed by an echo trail that dulls and fades out
/// in an S-curve. Shared by the waterfall (drawn) and <see cref="HearingModel"/> (it masks contacts, so a contact
/// hidden on the waterfall by our ping does not get a dot either).
/// </summary>
/// <remarks>
/// Levels are relative to the known background (how many times the background's power is added), so a ping looks
/// the same at any engine setting. A directional ping only affects its own sector. Echoes last longer in tight
/// caves. Continuous Active mode pings every 2 s, so its trails overlap and the bearing stays blind until a few
/// seconds after it stops.
/// </remarks>
internal sealed class OwnPings
{
    /// <summary>The flash reaches 4 kHz this long after it starts at 40 Hz.</summary>
    public const float SweepSeconds = 1.5f;

    /// <summary>Each pitch fades in over this long, so the flash's leading edge is soft.</summary>
    private const float FadeInSeconds = 1.5f;

    /// <summary>
    /// The flash stays at full strength this long, so the sonar is fully blinded for a while and continuous Active
    /// mode (a ping every 2 s) almost runs together (user, 2026-12-07; was 0.3 s).
    /// </summary>
    private const float HoldSeconds = 1.4f;

    /// <summary>The flash's peak, in dB above the background (the colour scale tops out at 18 dB).</summary>
    private const float PeakDb = 23.0f;

    /// <summary>The fade-in starts this far below the peak, just under the background.</summary>
    private const float FadeInDb = PeakDb + 3.0f;

    /// <summary>The echo trail starts this far above the background and fades to nothing.</summary>
    private const float TrailDb = 14.0f;

    /// <summary>Echo trail length in open water, plus up to this much more in tight caves.</summary>
    private const float OpenWaterEchoSeconds = 5.0f, TightEchoExtraSeconds = 3.0f;

    /// <summary>Discrete swept echoes inside the trail: when (share of the trail) and how far above the background.</summary>
    private static readonly (float Share, float Db)[] Echoes = { (0.15f, 11.0f), (0.4f, 7.0f), (0.7f, 4.0f) };

    /// <summary>A directional ping only scrambles its own sector, a little wider than the 30° cone.</summary>
    private static readonly float SectorHalfWidth = MathHelper.ToRadians(15.0f) * 1.5f;

    /// <summary>Outside a directional ping's sector, only this much leaks in.</summary>
    private const float OutsideSector = 0.02f;

    private readonly record struct Ping(double Start, float Bearing, bool Directional, float EchoSeconds);

    private readonly List<Ping> pings = new();
    private Sonar.ActivePing? lastPing;
    private float lastPingState;

    private static readonly float[] SweepDelay = CreatePerBand(f => SweepSeconds * MathF.Log(f / Bands.Edges[0]) / MathF.Log(Bands.Edges[^1] / Bands.Edges[0]));
    /// <summary>Nearly flat, a little brighter at the high end, so the whole width turns white (the low end was 5 dB weaker before).</summary>
    private static readonly float[] FlashShape = CreatePerBand(f => 0.75f + 0.35f * f / (f + 800.0f));

    private static float[] CreatePerBand(Func<float, float> value)
    {
        var result = new float[Bands.Count];
        for (int b = 0; b < Bands.Count; b++) { result[b] = value(Bands.Centres[b]); }
        return result;
    }

    public bool IsActive => pings.Count > 0;

    public void Clear()
    {
        pings.Clear();
        lastPing = null;
    }

    /// <summary>Notices a new ping of this sonar (manual, auto or the captain's PING) and drops finished ones.</summary>
    public void Update(Sonar sonar, Vector2 origin, double now)
    {
        pings.RemoveAll(p => now - p.Start > SweepSeconds + FadeInSeconds + HoldSeconds + p.EchoSeconds + 0.2);

        int index = sonar.currentPingIndex;
        Sonar.ActivePing? ping = index >= 0 && index < sonar.activePings.Length ? sonar.activePings[index] : null;
        if (ping == null)
        {
            lastPing = null;
            return;
        }
        bool isNew = ping != lastPing || ping.State < lastPingState - 0.05f;
        lastPing = ping;
        lastPingState = ping.State;
        if (!isNew || ping.State > 0.3f) { return; }

        float echo = OpenWaterEchoSeconds + TightEchoExtraSeconds * Acoustics.Tightness(origin);
        pings.Add(new Ping(now - ping.State * 2.0f, MathF.Atan2(-ping.Direction.Y, ping.Direction.X), ping.IsDirectional, echo));
    }

    /// <summary>
    /// Adds what our pings put on <paramref name="bearing"/> at <paramref name="now"/> (null: listening all round),
    /// as multiples of the background power per fine band: the flash and discrete echoes to
    /// <paramref name="steady"/>, the echo trail to <paramref name="noisy"/> (the waterfall speckles it; its mean is
    /// <see cref="NoisyMean"/> times this). False if nothing was added.
    /// </summary>
    public bool AddExcess(double now, float? bearing, float[] steady, float[] noisy)
    {
        bool any = false;
        foreach (Ping ping in pings)
        {
            float since = (float)(now - ping.Start);
            if (since < 0.0f) { continue; }
            float gain = 1.0f;
            if (ping.Directional && bearing is float b0 && MathF.Abs(MathHelper.WrapAngle(b0 - ping.Bearing)) > SectorHalfWidth)
            {
                gain = OutsideSector;
            }
            any = true;

            for (int b = 0; b < Bands.Count; b++)
            {
                float local = since - SweepDelay[b];
                if (local < 0.0f) { continue; }
                float after = local - FadeInSeconds - HoldSeconds;
                float progress = Math.Clamp(after / ping.EchoSeconds, 0.0f, 1.0f);
                // Echoes lose their highs as they fade.
                float cutoff = 3000.0f - 2200.0f * progress;
                float f = Bands.Centres[b] / cutoff;
                float dull = 1.0f / (1.0f + f * f);

                float flash = Bands.FromDb(PeakDb) * FlashShape[b] * FlashEnvelope(local);
                foreach ((float share, float db) in Echoes)
                {
                    flash += (Bands.FromDb(db) - 1.0f) * FlashShape[b] * dull * FlashEnvelope(local - FadeInSeconds * 0.3f - share * ping.EchoSeconds);
                }
                steady[b] += flash * gain;

                if (after >= 0.0f && progress < 1.0f)
                {
                    // An S-curve: the trail stays bright for a while, then fades out and eases off at the end.
                    float x = 1.0f - progress;
                    float s = x * x * (3.0f - 2.0f * x);
                    noisy[b] += (Bands.FromDb(TrailDb * s) - 1.0f) * dull * gain;
                }
            }
        }
        return any;
    }

    /// <summary>The waterfall draws the trail with speckle of this mean (0.5 + mean-1 speckle).</summary>
    public const float NoisyMean = 1.5f;

    /// <summary>One pitch's flash: fades in from just under the background (in dB, so it looks even), holds, then ends.</summary>
    private static float FlashEnvelope(float local)
    {
        if (local < 0.0f || local >= FadeInSeconds + HoldSeconds) { return 0.0f; }
        float rise = Math.Min(local / FadeInSeconds, 1.0f);
        return Bands.FromDb(-FadeInDb * (1.0f - rise));
    }
}
