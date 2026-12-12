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

    // The colour scale, the thresholds and the beam are in WaterfallLook, shared with the judging (issue 52).

    /// <summary>
    /// A test check only (issue 52): a contact's own noise counts as drawn on a row from this far above the known
    /// background (dB). Deliberately below the thresholds of <see cref="WaterfallLook"/>: a row is drawn every 0.15 s
    /// and can miss the one frame of a call that passed, but never makes a contact that drew nothing look drawn (a
    /// contact behind rock draws a few hundredths of a dB).
    /// </summary>
    public const float TraceFloorDb = 1.0f;

    /// <summary>The label may lead its first drawn row by this long, and trail the last by the hold plus this much.</summary>
    private const double TraceGraceSeconds = 0.6;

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

    // Test counters (issue 52), read by the hearing calls command.

    /// <summary>Frames the corner text named a contact, and how many of them had no trace drawn on the beam's rows for it.</summary>
    public int LabelFrames { get; private set; }

    public int LabelWithoutTrace { get; private set; }


    private Contact? labelled;
    private double lastUpdate = double.NegativeInfinity;

    /// <summary>A longer pause between two updates than this (a few row intervals) means the panel was closed in between.</summary>
    private const double MaxUpdateGapSeconds = 0.5;
    private double labelledSince;
    private readonly float[] traceBefore = new float[Bands.Count];
    private readonly float[] traceDelta = new float[Bands.Count];
    private readonly float[] traceColumns = new float[Columns];
    private readonly float[] traceBlurred = new float[Columns];

    public Waterfall()
    {
        for (int i = 0; i < Rows; i++) { rowsDb[i] = new float[Columns]; }
    }

    public void Update(HearingModel hearing, Sonar sonar, float deltaTime)
    {
        double now = Timing.TotalTime;

        // The hydrophones hear all round; the ring only picks the bearing the waterfall shows, whatever the next
        // ping's shape (PLAN 3.5 point 5). The ring direction is in screen orientation (Y down).
        BeamBearing = WaterfallLook.BeamBearing(sonar.pingDirection);

        BeamContact = FindBeamContact(hearing, now);
        // This runs only while the panel is open. After a gap (the panel was closed and opened again) the old label and
        // the old trace times mean nothing: the label gets its grace again, until the first new rows are drawn.
        if (now - lastUpdate > MaxUpdateGapSeconds) { labelled = null; }
        lastUpdate = now;
        CountTruth(now);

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

    private float BeamGain(float bearing) =>
        BeamBearing is float beam ? WaterfallLook.BeamGain(bearing, beam) : 1.0f;

    /// <summary>
    /// The contact the corner text names (D5, issue 52): one the rows being drawn show, that is a contact that showed on
    /// the beam within the short hold (<see cref="Contact.IsShown"/>), with the beam still on its true bearing. A
    /// contact that is only marked on the display (heard at some bearing) is not named.
    /// </summary>
    private Contact? FindBeamContact(HearingModel hearing, double now)
    {
        Contact? best = null;
        foreach (Contact contact in hearing.Contacts)
        {
            if (!contact.IsShown(now) || BeamGain(contact.Bearing) < WaterfallLook.UnderBeamGain) { continue; }
            // Showing right now beats shown a moment ago; then the stronger trace, then the more recent one.
            if (best == null
                || (contact.ShowsNow, contact.ShownDb, contact.LastShown).CompareTo((best.ShowsNow, best.ShownDb, best.LastShown)) > 0)
            {
                best = contact;
            }
        }
        return best;
    }

    /// <summary>The test counters: is the name in the corner backed by a trace on the rows that were drawn?</summary>
    private void CountTruth(double now)
    {
        Contact? contact = BeamContact;
        if (contact == null) { labelled = null; return; }
        if (!ReferenceEquals(contact, labelled))
        {
            labelled = contact;
            labelledSince = now;
        }
        bool traced = now - contact.LastDrawnTrace <= HearingModel.HoldSeconds + TraceGraceSeconds;
        // The first rows of a new label are drawn a frame or two after it appears, so it gets a moment before it counts.
        if (now - labelledSince < TraceGraceSeconds) { return; }
        LabelFrames++;
        if (!traced) { LabelWithoutTrace++; }
        TruthRecords.NoteLabelled(contact, traced, now);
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

        // The blur and the known background are final here, so a contact's own drawn trace can be measured as it is added.
        // Low skill makes lines wider and softer (sigma in columns); the evening-out below keeps them visible.
        blur.Update(WaterfallLook.BlurSigma(hearing.HelmSkill));
        WaterfallLook.ToColumns(background, columns);
        blur.Apply(columns, backgroundColumns);

        foreach (Contact contact in contacts)
        {
            // A contact whose rock was never measured draws nothing: damping 0 would draw it unblocked (issue 52).
            if (!contact.RockKnown) { continue; }
            float gain = BeamGain(contact.Bearing) * Bands.FromDb(-contact.RockDb);
            if (gain < 1e-4f) { continue; }
            // For the test check (TraceFloorDb): every contact that shows under the beam is measured on its own, not only
            // the one holding the label, so one that takes the label over already has its trace. A few contacts at most.
            bool measure = contact.IsShown(now) && BeamGain(contact.Bearing) >= WaterfallLook.UnderBeamGain;
            if (measure) { Array.Copy(power, traceBefore, power.Length); }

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

            if (measure)
            {
                // How far this contact's own noise stands above the known background on this row, as drawn.
                for (int b = 0; b < Bands.Count; b++) { traceDelta[b] = Math.Max(power[b] - traceBefore[b], 0.0f); }
                WaterfallLook.ToColumns(traceDelta, traceColumns);
                blur.Apply(traceColumns, traceBlurred);
                float ratio = 0.0f;
                for (int c = 0; c < Columns; c++) { ratio = Math.Max(ratio, traceBlurred[c] / backgroundColumns[c]); }
                if (Bands.ToDb(1.0f + ratio) >= TraceFloorDb) { contact.LastDrawnTrace = now; }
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
                    float value = WaterfallLook.ColourShare(row[c]);
                    pixels[pixelRow + c] = ToolBox.GradientLerp(value, WaterfallLook.Ramp);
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
