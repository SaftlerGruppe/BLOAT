using Barotrauma;

namespace SonarExpanded.Hearing;

/// <summary>One narrow "chatter" line of a species: a waterfall column and its strength (0..1).</summary>
internal readonly record struct ChatterLine(int Column, float Level);

/// <summary>
/// D33 (fallback after the display-only trial): what makes a species recognisable on the waterfall. In game terms,
/// creatures keep up a constant low chatter between their calls, on the pitches their calls are built on.
/// </summary>
/// <remarks>
/// Nothing is invented per species. The lines are the strongest peaks of the average spectrum of the species' own
/// call sounds (every clip in its character file), and the lines pulse with the loudness of its longest idle call, so
/// creature mods get signatures of their own. Variants that share their parent's sounds (a large crawler) share its
/// lines; their size still shows in the swim band.
/// </remarks>
internal sealed class Signature
{
    /// <summary>Waterfall columns of the chatter lines, strongest first (one to three).</summary>
    public required ChatterLine[] Lines { get; init; }

    /// <summary>Chatter loudness over time, looped (one value per <see cref="Signatures.PatternStep"/>, 0.25..1).</summary>
    public required float[] Pattern { get; init; }

    /// <summary>The pattern's average loudness: how bright the lines look over a few seconds.</summary>
    public float MeanPattern => Pattern.Average();

    /// <summary>The pattern's loudness at <paramref name="time"/> for a contact with the given phase offset.</summary>
    public float PatternAt(double time, float phase)
    {
        double period = Pattern.Length * Signatures.PatternStep;
        double position = (time + phase / MathF.Tau * period) % period;
        return Pattern[Math.Clamp((int)(position / Signatures.PatternStep), 0, Pattern.Length - 1)];
    }
}

/// <summary>Builds and caches one <see cref="Signature"/> per species, from its sound fingerprints.</summary>
internal static class Signatures
{
    /// <summary>
    /// The chatter runs at two thirds of the call's speed (a slower murmur of the same call), which also puts about
    /// one pattern step on each waterfall row.
    /// </summary>
    public const float PatternStep = Fingerprint.FrameDuration * 1.5f;

    private const int MaxLines = 3;

    /// <summary>Lines must be this many columns apart to read as separate lines.</summary>
    private const int MinLineSpacing = 4;

    /// <summary>Lines are only taken from 45 Hz to 3 kHz, where the waterfall's scale has room to show them.</summary>
    private const float LowestLineHz = 45.0f, HighestLineHz = 3000.0f;

    /// <summary>A peak weaker than this, relative to the strongest column, is not a line (-13 dB).</summary>
    private const float MinPeakLevel = 0.05f;

    private static readonly Dictionary<Identifier, Signature> cache = new();

    /// <summary>The species' signature, or null while its sound fingerprints are still being computed.</summary>
    public static Signature? Get(Character character)
    {
        if (cache.TryGetValue(character.SpeciesName, out Signature? signature)) { return signature; }

        List<Fingerprint> all = new();
        Fingerprint? idle = null;
        // Sorted by file name, so the pattern does not depend on the order the game loaded the clips in.
        foreach (CharacterSound sound in (character.sounds ?? new List<CharacterSound>())
                     .Where(s => s.Sound?.Filename != null)
                     .OrderBy(s => s.Sound.Filename, StringComparer.OrdinalIgnoreCase))
        {
            if (!Fingerprints.TryGet(sound.Sound, out Fingerprint? fingerprint, out bool pending))
            {
                if (pending) { return null; }
                continue;
            }
            all.Add(fingerprint!);
            if (sound.Type == CharacterSound.SoundType.Idle && (idle == null || fingerprint!.Frames.Length > idle.Frames.Length))
            {
                idle = fingerprint;
            }
        }

        signature = all.Count > 0
            ? FromSounds(all, idle ?? all.OrderByDescending(f => f.Frames.Length).First())
            : FromSize(character.Mass);
        cache[character.SpeciesName] = signature;
        return signature;
    }

    public static void Clear() => cache.Clear();

    private static Signature FromSounds(List<Fingerprint> all, Fingerprint rhythm) =>
        new() { Lines = FindLines(all), Pattern = MakePattern(rhythm) };

    /// <summary>
    /// The columns where the calls' average spectrum peaks most clearly: each column's level against the average of
    /// its neighbourhood (a peak that stands out, not just the loud low end every growl has), weighted a little by
    /// its absolute level so a bump in a nearly silent range does not win.
    /// </summary>
    private static ChatterLine[] FindLines(List<Fingerprint> fingerprints)
    {
        int columns = Waterfall.Columns;
        var spectrum = new float[columns];
        int frames = 0;
        foreach (Fingerprint fingerprint in fingerprints)
        {
            foreach (float[] bands in fingerprint.Frames)
            {
                for (int c = 0; c < columns; c++) { spectrum[c] += bands[2 * c] + bands[2 * c + 1]; }
                frames++;
            }
        }
        float top = 0.0f;
        for (int c = 0; c < columns; c++)
        {
            spectrum[c] /= Math.Max(frames, 1);
            top = Math.Max(top, spectrum[c]);
        }
        if (top <= 0.0f) { return new[] { new ChatterLine(columns / 2, 1.0f) }; }

        int first = Math.Max(Bands.IndexOf(LowestLineHz) / 2, 1);
        int last = Math.Min(Bands.IndexOf(HighestLineHz) / 2, columns - 2);
        var candidates = new List<(int Column, float Score, float Level)>();
        for (int c = first; c <= last; c++)
        {
            float value = spectrum[c];
            // A local maximum (>= on the left, so a flat run of shared low bins counts once).
            if (value < spectrum[c - 1] || value <= spectrum[c + 1] || value < top * MinPeakLevel) { continue; }

            float neighbourhood = 0.0f;
            int count = 0;
            for (int k = -6; k <= 6; k++)
            {
                int n = c + k;
                if (n < 0 || n >= columns || Math.Abs(k) < 2) { continue; }
                neighbourhood += spectrum[n];
                count++;
            }
            float prominence = value / Math.Max(neighbourhood / count, 1e-9f);
            candidates.Add((c, prominence * MathF.Pow(value / top, 0.3f), value / top));
        }

        var lines = new List<ChatterLine>();
        foreach (var candidate in candidates.OrderByDescending(c => c.Score))
        {
            if (lines.Any(l => Math.Abs(l.Column - candidate.Column) < MinLineSpacing)) { continue; }
            // Weaker lines are drawn a little fainter, but not so faint that they vanish.
            lines.Add(new ChatterLine(candidate.Column, Math.Clamp(MathF.Sqrt(candidate.Level), 0.4f, 1.0f)));
            if (lines.Count == MaxLines) { break; }
        }
        if (lines.Count == 0)
        {
            int loudest = Array.IndexOf(spectrum, top);
            lines.Add(new ChatterLine(Math.Clamp(loudest, first, last), 1.0f));
        }
        // Strongest first.
        return lines.OrderByDescending(l => l.Level).ToArray();
    }

    /// <summary>The idle call's loudness over time, as the chatter's rhythm.</summary>
    private static float[] MakePattern(Fingerprint fingerprint)
    {
        int length = Math.Max(fingerprint.Frames.Length, 3);
        var pattern = new float[length];
        float peak = 0.0f;
        for (int f = 0; f < fingerprint.Frames.Length; f++)
        {
            pattern[f] = fingerprint.Frames[f].Sum();
            peak = Math.Max(peak, pattern[f]);
        }
        for (int f = 0; f < length; f++)
        {
            // Square root and a floor: the lines pulse with the call but never break off (steady lines, the look
            // the user picked over dashed and bent ones, 2026-12-07).
            pattern[f] = 0.25f + 0.75f * MathF.Sqrt(peak > 0.0f ? pattern[f] / peak : 0.0f);
        }
        return pattern;
    }

    /// <summary>
    /// For a species whose sounds cannot be read (streamed clips, no sounds): one line in the middle of its swim band,
    /// steady. Derived from size like the swim band itself.
    /// </summary>
    private static Signature FromSize(float mass)
    {
        float size = MathF.Pow(19.0f / Math.Max(mass, 0.5f), 1.0f / 3.0f);
        float hz = MathF.Sqrt(Math.Max(30.0f, 70.0f * size) * Math.Min(4000.0f, Math.Max(120.0f, 900.0f * size)));
        int column = Math.Clamp(Bands.IndexOf(Math.Clamp(hz, LowestLineHz, HighestLineHz)) / 2, 0, Waterfall.Columns - 1);
        return new Signature { Lines = new[] { new ChatterLine(column, 1.0f) }, Pattern = new[] { 1.0f } };
    }
}
