using Barotrauma;
using Barotrauma.Items.Components;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace SonarExpanded.Hearing;

/// <summary>
/// M4, reworked 2026-12-07 for readability: the hydrophone waterfall (D3). Frequency runs left (40 Hz) to right
/// (4 kHz) in <see cref="Columns"/> columns, the newest row is at the top, 30 seconds of history. Each row mixes what
/// is heard on the listening bearing: the background, our own noise, every contact's swim noise or machinery, each
/// species' chatter lines (<see cref="Signatures"/>, D33), and calls replayed from the game's own sound files
/// (<see cref="Fingerprints"/>).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>The bearing is the sonar's ring, in both ping shapes (PLAN 3.5).</item>
/// <item>Each column is evened out against the background the model already knows exactly (the biome's sea noise and
/// our own sub's noise), so they become an even dark floor at any engine setting, and everything else (contacts,
/// other subs, our ping) stands out for as long as it lasts. This replaces the one-shot Set gain button (D4, removed
/// 2026-12-07) and the first trial's tracked background, which let any sound that stayed on the bearing sink into
/// the floor within seconds (D33).</item>
/// <item>Our own ping sweeps across the waterfall from low to high as a soft-edged flash, then its echo trail fades
/// out over about 5 s, longer in tight caves (D28, <see cref="OwnPings"/>).</item>
/// <item>Low Helm skill makes lines wider and softer, but never hides them.</item>
/// </list>
/// Colours use the sonar's own blip ramp so it reads as part of the same device.
/// </remarks>
internal sealed class Waterfall : IDisposable
{
    /// <summary>Two fine bands per column: coarse enough to read on the panel.</summary>
    public const int Columns = WaterfallLook.Columns;

    public const float HistorySeconds = 30.0f;
    private const float RowInterval = 0.15f;
    public const int Rows = (int)(HistorySeconds / RowInterval);

    /// <summary>Colour scale: from a little below the known background up to this far above it, in dB.</summary>
    private const float FloorOffsetDb = -1.0f;
    private const float ScaleDb = 18.0f;

    /// <summary>Half the listening beam, the same as vanilla's 30° directional ping sector.</summary>
    private static readonly float BeamHalfWidth = MathHelper.ToRadians(15.0f);

    /// <summary>Off-beam sounds still leak in this much (side lobes).</summary>
    private const float SideLobe = 0.003f;

    private static readonly Color[] Ramp =
    {
        Color.TransparentBlack, new Color(0, 50, 160), new Color(0, 133, 166), new Color(2, 159, 30), new Color(255, 255, 255)
    };

    /// <summary>Frequency scale ticks along the bottom.</summary>
    private static readonly (float Hz, string Label)[] Ticks =
    {
        (50, "50"), (100, "100"), (200, "200"), (500, "500"), (1000, "1k"), (2000, "2k")
    };

    /// <summary>Each row: dB above the known background, per column.</summary>
    private readonly float[][] rowsDb = new float[Rows][];
    private int head;
    private int filled;
    private float rowTimer;

    private Texture2D? texture;
    private readonly Color[] pixels = new Color[Rows * Columns];
    private bool dirty = true;


    private readonly Random random = new();
    private readonly float[] power = new float[Bands.Count];
    private readonly float[] background = new float[Bands.Count];
    private readonly float[] backgroundColumns = new float[Columns];
    private readonly float[] columns = new float[Columns];
    private readonly float[] blurred = new float[Columns];
    private readonly ColumnBlur blur = new();

    private readonly float[] pingSteady = new float[Bands.Count];
    private readonly float[] pingNoisy = new float[Bands.Count];

    /// <summary>The listening bearing (world radians).</summary>
    public float? BeamBearing { get; private set; }

    /// <summary>The strongest contact on the listening bearing, for the text box (D5).</summary>
    public Contact? BeamContact { get; private set; }

    public Waterfall()
    {
        for (int i = 0; i < Rows; i++) { rowsDb[i] = new float[Columns]; }
    }

    public void Update(HearingModel hearing, Sonar sonar, float deltaTime)
    {
        double now = Timing.TotalTime;

        // The hydrophones hear all round; the ring only picks the bearing the waterfall shows, whatever the next
        // ping's shape (PLAN 3.5 point 5). The ring direction is in screen orientation (Y down).
        BeamBearing = MathF.Atan2(-sonar.pingDirection.Y, sonar.pingDirection.X);

        BeamContact = FindBeamContact(hearing, now);

        rowTimer += deltaTime;
        if (rowTimer < RowInterval) { return; }
        // After a hitch, add at most a few rows rather than catching up a long gap.
        int rows = Math.Min((int)(rowTimer / RowInterval), 3);
        rowTimer -= rows * RowInterval;
        if (rowTimer > RowInterval) { rowTimer = 0.0f; }
        for (int i = 0; i < rows; i++)
        {
            ComputeRow(hearing, now - (rows - 1 - i) * RowInterval);
        }
    }

    public float BeamGain(float bearing)
    {
        if (BeamBearing is not float beam) { return 1.0f; }
        float off = MathF.Abs(MathHelper.WrapAngle(bearing - beam)) / BeamHalfWidth;
        return Math.Max(MathF.Exp(-1.4f * off * off), SideLobe);
    }

    private Contact? FindBeamContact(HearingModel hearing, double now)
    {
        Contact? best = null;
        float bestSnr = float.NegativeInfinity;
        foreach (Contact contact in hearing.Contacts)
        {
            if (!contact.IsHeard(now) || BeamGain(contact.DisplayBearing) < 0.5f) { continue; }
            if (contact.SmoothSnrDb > bestSnr)
            {
                bestSnr = contact.SmoothSnrDb;
                best = contact;
            }
        }
        return best;
    }

    private void ComputeRow(HearingModel hearing, double now)
    {
        float t = (float)now;
        Contact[] contacts = hearing.Contacts.ToArray();

        // Background: biome sea noise (a little louder in the low end, as in the mockups) plus our own noise,
        // interpolated across the bands from the three coarse levels, and our engine's harmonics. Kept without
        // speckle too, as the floor the row is evened out against. Speckle makes the drawn one look like real noise.
        WaterfallLook.Background(hearing.BiomeFloorDb, hearing.SelfNoise.CoarsePower, background);
        for (int b = 0; b < Bands.Count; b++) { power[b] = background[b] * Speckle(); }
        WaterfallLook.AddOwnEngine(power, hearing.SelfNoise.EngineThrottle);
        WaterfallLook.AddOwnEngine(background, hearing.SelfNoise.EngineThrottle);

        foreach (Contact contact in contacts)
        {
            float gain = BeamGain(contact.Bearing) * Bands.FromDb(-contact.RockDb);
            if (gain < 1e-4f) { continue; }

            if (!float.IsNegativeInfinity(contact.ContinuousDb))
            {
                float level = Bands.FromDb(contact.ContinuousDb) * gain;
                if (contact.IsMachine)
                {
                    // As WaterfallLook.AddMachinery, with the hum speckled like the rest of the drawing.
                    WaterfallLook.AddComb(power, level * 0.6f, 0.0f);
                    AddShape(level * 0.4f, 40.0f, 300.0f);
                }
                else
                {
                    (float low, float high) = WaterfallLook.SwimBand(contact.Mass);
                    AddShape(level * WaterfallLook.StrokePulse(contact, t), low, high);
                    if (contact.Source is Character character) { AddChatter(character, contact, level, now); }
                }
            }

            foreach (ActiveCall call in contact.Calls)
            {
                double elapsed = now - call.Start;
                if (elapsed < 0.0) { continue; }
                float level = Bands.FromDb(call.LevelDb) * gain;
                Fingerprint? fingerprint = Fingerprints.Get(call.Sound);
                if (fingerprint != null)
                {
                    int frame = (int)(elapsed / Fingerprint.FrameDuration);
                    if (frame >= fingerprint.Frames.Length) { continue; }
                    // Drawn bolder than its true level (HearingModel judges it the same way, D34): the square root lifts
                    // the call's quieter pitches, so a call shows as a full bright patch rather than only brightening
                    // its loudest pitches, which are where the chatter lines already are.
                    float[] bands = fingerprint.Frames[frame];
                    for (int b = 0; b < Bands.Count; b++) { power[b] += MathF.Sqrt(bands[b]) * level * WaterfallLook.CallDisplayGain; }
                }
                else if (elapsed < call.Duration)
                {
                    AddShape(level * 0.5f * WaterfallLook.CallDisplayGain, 150.0f, 1500.0f);
                }
            }
        }

        // D28: our own pings, as HearingModel judges them too.
        Array.Clear(pingSteady);
        Array.Clear(pingNoisy);
        if (hearing.OwnPings.AddExcess(now, BeamBearing, pingSteady, pingNoisy))
        {
            for (int b = 0; b < Bands.Count; b++)
            {
                power[b] += background[b] * (pingSteady[b] + pingNoisy[b] * (0.5f + Speckle()));
            }
        }

        // Low skill makes lines wider and softer (sigma in columns); the evening-out below keeps them visible.
        blur.Update(WaterfallLook.BlurSigma(hearing.HelmSkill));
        WaterfallLook.ToColumns(background, columns);
        blur.Apply(columns, backgroundColumns);
        WaterfallLook.ToColumns(power, columns);
        blur.Apply(columns, blurred);

        float[] row = rowsDb[head];
        for (int c = 0; c < Columns; c++)
        {
            row[c] = Bands.ToDb(blurred[c]) - Bands.ToDb(backgroundColumns[c]);
        }
        head = (head + 1) % Rows;
        filled = Math.Min(filled + 1, Rows);
        dirty = true;
    }

    private float Speckle()
    {
        // Mean of eight exponential draws: the power of narrowband noise, averaged as a real display integrates
        // it, so the floor is a fine calm texture rather than loud specks that could be taken for a line.
        double sum = 0.0;
        for (int i = 0; i < 8; i++) { sum -= Math.Log(1.0 - random.NextDouble()); }
        return (float)(sum * 0.125);
    }

    /// <summary>Adds band-limited noise between two frequencies, with soft edges in log frequency.</summary>
    private void AddShape(float level, float low, float high)
    {
        if (level <= 0.0f) { return; }
        float logLow = MathF.Log(low), logHigh = MathF.Log(high);
        for (int b = 0; b < Bands.Count; b++) { power[b] += level * WaterfallLook.ShapeGain(b, logLow, logHigh) * Speckle(); }
    }

    /// <summary>D33: the species' chatter lines, pulsing with its call rhythm (<see cref="Signatures"/>).</summary>
    private void AddChatter(Character character, Contact contact, float level, double now)
    {
        Signature? signature = Signatures.Get(character);
        if (signature == null) { return; }
        float pattern = signature.PatternAt(now, contact.WanderPhase);
        foreach (ChatterLine line in signature.Lines)
        {
            float value = level * WaterfallLook.ChatterGain * line.Level * pattern * (0.8f + 0.4f * (float)random.NextDouble());
            power[2 * line.Column] += value;
            power[2 * line.Column + 1] += value;
        }
    }

    /// <summary>Horizontal position of a frequency, 0 (40 Hz) to 1 (4 kHz); the bands are evenly spaced in log frequency.</summary>
    private static float FrequencyToX(float hz) =>
        MathF.Log(hz / Bands.Edges[0]) / MathF.Log(Bands.Edges[^1] / Bands.Edges[0]);

    /// <summary>
    /// Draws the waterfall into <paramref name="rect"/>, with a frequency scale along the bottom and a tick every
    /// 10 s of history along the left edge.
    /// </summary>
    public void Draw(SpriteBatch spriteBatch, Rectangle rect)
    {
        if (texture == null || texture.IsDisposed)
        {
            texture = new Texture2D(spriteBatch.GraphicsDevice, Columns, Rows);
            dirty = true;
        }
        if (dirty)
        {
            for (int y = 0; y < Rows; y++)
            {
                int pixelRow = y * Columns;
                if (y >= filled)
                {
                    Array.Fill(pixels, Color.TransparentBlack, pixelRow, Columns);
                    continue;
                }
                float[] row = rowsDb[(head - 1 - y + Rows) % Rows];
                for (int c = 0; c < Columns; c++)
                {
                    float value = Math.Clamp((row[c] - FloorOffsetDb) / (ScaleDb - FloorOffsetDb), 0.0f, 1.0f);
                    pixels[pixelRow + c] = ToolBox.GradientLerp(value, Ramp);
                }
            }
            texture.SetData(pixels);
            dirty = false;
        }

        int labelHeight = (int)GUIStyle.SmallFont.LineHeight;
        var image = new Rectangle(rect.X, rect.Y, rect.Width, Math.Max(rect.Height - labelHeight, 1));
        spriteBatch.Draw(texture, image, Color.White);

        Color tickColor = GUIStyle.TextColorNormal * 0.6f;
        foreach ((float hz, string label) in Ticks)
        {
            float x = image.X + FrequencyToX(hz) * image.Width;
            GUI.DrawLine(spriteBatch, new Vector2(x, image.Bottom - 4), new Vector2(x, image.Bottom + 2), tickColor);
            Vector2 size = GUIStyle.SmallFont.MeasureString(label);
            GUI.DrawString(spriteBatch, new Vector2(x - size.X / 2, image.Bottom + 1), label, tickColor, font: GUIStyle.SmallFont);
        }
        for (int seconds = 10; seconds < HistorySeconds; seconds += 10)
        {
            float y = image.Y + seconds / HistorySeconds * image.Height;
            GUI.DrawLine(spriteBatch, new Vector2(image.X, y), new Vector2(image.X + 5, y), tickColor);
        }
    }

    public void Dispose()
    {
        texture?.Dispose();
        texture = null;
    }
}
