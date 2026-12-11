using Barotrauma;
using Microsoft.Xna.Framework;

namespace SonarExpanded.Hearing;

/// <summary>
/// How things are drawn on the waterfall, shared by the drawing (<see cref="Waterfall"/>) and by detection
/// (<see cref="HearingModel"/>), so a contact gets its sonar dot when it would be visible on the waterfall (D34).
/// </summary>
internal static class WaterfallLook
{
    /// <summary>Two fine bands per column: coarse enough to read on the panel.</summary>
    public const int Columns = Bands.Count / 2;

    /// <summary>
    /// Chatter line strength against the contact's swim level (+11 dB): narrow lines stand out of a broad band, as
    /// tonal lines do on a real waterfall.
    /// </summary>
    public const float ChatterGain = 12.0f;

    /// <summary>Calls are drawn this much stronger than their true level (+5 dB), on top of their lifted quieter pitches.</summary>
    public const float CallDisplayGain = 3.0f;

    // ---- What the waterfall shows: the colour scale, the thresholds judged against it, and the listening beam. ----
    // One place for all of it (issue 52): the drawing (Waterfall) and the judging (HearingModel) both read these, so
    // a contact is marked or labelled exactly when the drawn rows show it. Change a number here and both follow.

    /// <summary>Colour scale: from a little below the known background up to this far above it, in dB.</summary>
    public const float FloorOffsetDb = -1.0f;

    public const float ScaleDb = 18.0f;

    /// <summary>
    /// The colour ramp, one quarter of the scale per step: transparent black at the bottom of the scale, then dark
    /// blue, teal, green and white. The known background itself (0 dB) draws at about a fifth of the first colour.
    /// </summary>
    public static readonly Color[] Ramp =
    {
        Color.TransparentBlack, new Color(0, 50, 160), new Color(0, 133, 166), new Color(2, 159, 30), new Color(255, 255, 255)
    };

    /// <summary>Where a row's dB above the known background falls on the colour ramp, 0 to 1.</summary>
    public static float ColourShare(float dB) => Math.Clamp((dB - FloorOffsetDb) / (ScaleDb - FloorOffsetDb), 0.0f, 1.0f);

    /// <summary>
    /// D34 (user, 2026-12-07): a steady swim band or chatter line is visible on the waterfall from this far above the
    /// background (dB, best column). Whether that is clearly visible against the colour ramp is for the owner to judge
    /// by eye (issue 52): this is the one number to change.
    /// </summary>
    public const float VisibleLineDb = 1.5f;

    /// <summary>A call is a short patch, so it needs more contrast to be noticed than a steady line (dB, best column).</summary>
    public const float VisibleCallDb = 3.0f;

    /// <summary>Half the listening beam, the same as vanilla's 30 degree directional ping sector.</summary>
    public static readonly float BeamHalfWidth = MathHelper.ToRadians(15.0f);

    /// <summary>Off-beam sounds still leak in this much (side lobes).</summary>
    public const float SideLobe = 0.003f;

    /// <summary>The beam gain at which a contact still counts as under the beam (about 10.6 degrees off).</summary>
    public const float UnderBeamGain = 0.5f;

    /// <summary>
    /// The world bearing the waterfall listens on, from the sonar's ring direction (screen orientation, Y down).
    /// </summary>
    public static float BeamBearing(Vector2 pingDirection) => MathF.Atan2(-pingDirection.Y, pingDirection.X);

    /// <summary>The listening beam's gain for a sound from <paramref name="bearing"/> when it points to <paramref name="beam"/> (world radians).</summary>
    public static float BeamGain(float bearing, float beam)
    {
        float off = MathF.Abs(MathHelper.WrapAngle(bearing - beam)) / BeamHalfWidth;
        return Math.Max(MathF.Exp(-1.4f * off * off), SideLobe);
    }

    // Engine noise is a comb on the 59 Hz line of the game's Engine.ogg.
    private const float EngineFundamental = 59.0f;

    /// <summary>Line blur in columns: low Helm skill makes lines wider and softer.</summary>
    public static float BlurSigma(float helmSkill) => 0.35f + (1.0f - helmSkill) * 1.4f;

    /// <summary>
    /// The known background per fine band, without speckle: biome sea noise (a little louder in the low end) plus our
    /// own noise, interpolated across the bands from its three coarse levels. Our engine's harmonics come on top
    /// (<see cref="AddOwnEngine"/>).
    /// </summary>
    public static void Background(float biomeDb, float[] selfCoarse, float[] target)
    {
        float biome = Bands.FromDb(biomeDb);
        for (int b = 0; b < Bands.Count; b++)
        {
            float f = Bands.Centres[b];
            float sea = biome * (0.7f + 0.9f / (1.0f + (f / 400.0f) * (f / 400.0f)));
            target[b] = sea + InterpolateCoarse(selfCoarse, f);
        }
    }

    /// <summary>Our own engine's harmonic lines, from its throttle (0..1).</summary>
    public static void AddOwnEngine(float[] target, float throttle) => AddComb(target, throttle * 60.0f, 1.0f);

    private static float InterpolateCoarse(float[] coarse, float frequency)
    {
        // Coarse band centres at roughly 100 Hz, 500 Hz and 2 kHz, interpolated in log frequency.
        float x = MathF.Log2(frequency / 100.0f) / MathF.Log2(5.0f);
        if (x <= 0.0f) { return coarse[0]; }
        if (x <= 1.0f) { return MathHelper.Lerp(coarse[0], coarse[1], x); }
        x = MathF.Log2(frequency / 500.0f) / 2.0f;
        return x >= 1.0f ? coarse[2] : MathHelper.Lerp(coarse[1], coarse[2], x);
    }

    /// <summary>Engine harmonics into <paramref name="target"/>: lines at multiples of the 59 Hz fundamental.</summary>
    public static void AddComb(float[] target, float level, float firstHarmonic)
    {
        if (level <= 0.0f) { return; }
        for (int k = 1; k <= 8; k++)
        {
            int b = Bands.IndexOf(EngineFundamental * k);
            if (b < 0) { break; }
            float line = level * (k <= 2 && firstHarmonic > 0.0f ? 0.5f : 1.0f) / MathF.Sqrt(k);
            target[b] += line;
            if (b + 1 < Bands.Count) { target[b + 1] += line * 0.3f; }
            if (b > 0) { target[b - 1] += line * 0.3f; }
        }
    }

    /// <summary>Gain of band <paramref name="band"/> in band-limited noise between two frequencies (soft edges in log frequency).</summary>
    public static float ShapeGain(int band, float logLow, float logHigh)
    {
        float lf = MathF.Log(Bands.Centres[band]);
        float outside = lf < logLow ? (logLow - lf) : lf > logHigh ? (lf - logHigh) : 0.0f;
        return MathF.Exp(-outside * outside * 8.0f);
    }

    /// <summary>Adds band-limited noise without speckle (for detection; the drawing adds its own speckle).</summary>
    public static void AddShape(float[] target, float level, float low, float high)
    {
        if (level <= 0.0f) { return; }
        float logLow = MathF.Log(low), logHigh = MathF.Log(high);
        for (int b = 0; b < Bands.Count; b++) { target[b] += level * ShapeGain(b, logLow, logHigh); }
    }

    /// <summary>
    /// Swim noise band of a creature: its position follows body size (bigger animals stroke lower), 70-900 Hz for a
    /// crawler-sized body, scaled by (19 / mass)^(1/3).
    /// </summary>
    public static (float Low, float High) SwimBand(float mass)
    {
        float size = MathF.Pow(19.0f / Math.Max(mass, 0.5f), 1.0f / 3.0f);
        return (Math.Max(30.0f, 70.0f * size), Math.Min(4000.0f, Math.Max(120.0f, 900.0f * size)));
    }

    /// <summary>Other subs' machinery: an engine comb plus a low hum.</summary>
    public static void AddMachinery(float[] target, float level)
    {
        AddComb(target, level * 0.6f, 0.0f);
        AddShape(target, level * 0.4f, 40.0f, 300.0f);
    }

    /// <summary>
    /// How loud the swim noise is at this moment of a tail stroke (0.15..1): a short bright stripe per stroke with
    /// quiet gaps between, so the stroke rhythm reads clearly (user, 2026-12-07). The stroke rate follows the creature's
    /// own swim animation: the game advances its tail wave by speed / WaveLength each physics step (60 per second),
    /// so long-bodied, slow-waving species stroke slower than small quick ones at the same speed. Species without a
    /// tail wave swim with a steady noise. Capped below what the 0.15 s rows can still show.
    /// </summary>
    public static float StrokePulse(Contact contact, float t)
    {
        if (IsSteadySwimmer(contact)) { return SteadyPulse; }
        float stroke = MathF.Max(MathF.Sin(MathHelper.TwoPi * StrokeRate(contact) * t + contact.WanderPhase), 0.0f);
        return 0.15f + 0.85f * stroke * stroke * stroke;
    }

    /// <summary>
    /// <see cref="StrokePulse"/> averaged over a stroke: what the eye sees of the swim band over a few seconds.
    /// The mean of max(sin, 0)³ is 2 / (3π).
    /// </summary>
    public static float MeanStrokePulse(Contact contact) =>
        IsSteadySwimmer(contact) ? SteadyPulse : 0.15f + 0.85f * 2.0f / (3.0f * MathF.PI);

    private const float SteadyPulse = 0.8f;

    private static bool IsSteadySwimmer(Contact contact) =>
        contact.Source is Character { AnimController: FishAnimController fish } &&
        fish.CurrentSwimParams is FishSwimParams swim &&
        (MathF.Abs(swim.WaveLength * fish.RagdollParams.JointScale) <= 0.0f || swim.WaveAmplitude == 0.0f);

    private static float StrokeRate(Contact contact)
    {
        if (contact.Source is Character { AnimController: FishAnimController fish } &&
            fish.CurrentSwimParams is FishSwimParams swim)
        {
            float waveLength = MathF.Abs(swim.WaveLength * fish.RagdollParams.JointScale);
            return Math.Clamp(60.0f * contact.Speed / waveLength / MathHelper.TwoPi, 0.15f, 2.5f);
        }
        return Math.Clamp(0.25f * contact.Speed + 0.3f, 0.3f, 2.5f);
    }

    /// <summary>Sums pairs of fine bands into waterfall columns.</summary>
    public static void ToColumns(float[] bands, float[] columns)
    {
        for (int c = 0; c < Columns; c++) { columns[c] = bands[2 * c] + bands[2 * c + 1]; }
    }
}

/// <summary>A Gaussian blur across the waterfall's columns, rebuilt when its width changes.</summary>
internal sealed class ColumnBlur
{
    private float[] kernel = Array.Empty<float>();
    private float sigma = -1.0f;

    public float Sigma => sigma;

    /// <summary>Rebuilds the kernel if <paramref name="newSigma"/> differs noticeably; true if it changed.</summary>
    public bool Update(float newSigma)
    {
        if (MathF.Abs(newSigma - sigma) <= 0.05f) { return false; }
        sigma = newSigma;
        int radius = (int)MathF.Ceiling(sigma * 2.5f);
        kernel = new float[radius * 2 + 1];
        float sum = 0.0f;
        for (int i = -radius; i <= radius; i++)
        {
            kernel[i + radius] = MathF.Exp(-0.5f * (i / sigma) * (i / sigma));
            sum += kernel[i + radius];
        }
        for (int i = 0; i < kernel.Length; i++) { kernel[i] /= sum; }
        return true;
    }

    public void Apply(float[] source, float[] target)
    {
        int r = kernel.Length / 2;
        int columns = WaterfallLook.Columns;
        for (int c = 0; c < columns; c++)
        {
            float value = 0.0f;
            for (int k = -r; k <= r; k++)
            {
                int index = Math.Clamp(c + k, 0, columns - 1);
                value += source[index] * kernel[k + r];
            }
            target[c] = value;
        }
    }
}
