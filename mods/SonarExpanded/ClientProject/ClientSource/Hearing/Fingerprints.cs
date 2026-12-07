using System.Collections.Concurrent;
using Barotrauma.Sounds;
using OpenAL;

namespace SonarExpanded.Hearing;

/// <summary>
/// The spectrum of one sound clip over time, in the waterfall's bands, at 10 frames per second (D10: signatures
/// come from each creature's own sound files, so creature mods work too).
/// </summary>
internal sealed class Fingerprint
{
    public const float FrameDuration = 0.1f;

    /// <summary>Power per band per frame, relative to the loudest band of the loudest frame (which is 1).</summary>
    public required float[][] Frames { get; init; }

    public float Duration => Frames.Length * FrameDuration;
}

/// <summary>
/// Computes and caches fingerprints per sound file. The game has already decoded every non-streamed clip into
/// memory (<c>OggSound.sampleBuffer</c>), so this only runs an FFT over it, once per file, on a worker thread.
/// </summary>
internal static class Fingerprints
{
    private const int MaxFrames = 100;

    // Null value = still being computed, or the clip has no in-memory samples (streamed); callers then use a
    // generic shape.
    private static readonly ConcurrentDictionary<string, Fingerprint?> cache = new();

    // Clips that will never have a fingerprint (streamed, not Ogg, or unreadable).
    private static readonly ConcurrentDictionary<string, bool> unavailable = new();

    // Bin-to-band maps per (sample rate, FFT size).
    private static readonly ConcurrentDictionary<(int, int), (int[] First, int[] Last)> bandMaps = new();

    /// <summary>The clip's fingerprint, or null if it is not ready yet (computing starts on the first request).</summary>
    public static Fingerprint? Get(Sound? sound)
    {
        if (sound == null || sound.Filename == null) { return null; }
        if (cache.TryGetValue(sound.Filename, out Fingerprint? fingerprint)) { return fingerprint; }
        if (sound.Loading) { return null; }
        if (sound is not OggSound ogg)
        {
            unavailable.TryAdd(sound.Filename, true);
            cache.TryAdd(sound.Filename, null);
            return null;
        }

        short[] samples = ogg.sampleBuffer;
        if (samples == null || samples.Length == 0)
        {
            unavailable.TryAdd(sound.Filename, true);
            cache.TryAdd(sound.Filename, null);
            return null;
        }
        if (!cache.TryAdd(sound.Filename, null)) { return null; }

        int channels = sound.ALFormat == Al.FormatStereo16 ? 2 : 1;
        int sampleRate = sound.SampleRate;
        string key = sound.Filename;
        Task.Run(() =>
        {
            try
            {
                cache[key] = Compute(samples, channels, sampleRate);
            }
            catch (Exception)
            {
                // A clip we cannot read simply stays without a fingerprint and uses the generic shape.
                unavailable.TryAdd(key, true);
            }
        });
        return null;
    }

    /// <summary>
    /// Like <see cref="Get"/>, but also says whether a missing fingerprint may still come (true) or never will.
    /// </summary>
    public static bool TryGet(Sound? sound, out Fingerprint? fingerprint, out bool pending)
    {
        fingerprint = Get(sound);
        pending = fingerprint == null && sound?.Filename != null && !unavailable.ContainsKey(sound.Filename);
        return fingerprint != null;
    }

    public static void Clear()
    {
        cache.Clear();
        unavailable.Clear();
    }

    private static Fingerprint Compute(short[] samples, int channels, int sampleRate)
    {
        int frameCount = samples.Length / channels;
        int hop = Math.Max(sampleRate / 10, 1);
        int size = 1;
        while (size < sampleRate * 0.09f) { size <<= 1; }

        int frames = Math.Clamp((frameCount + hop - 1) / hop, 1, MaxFrames);
        var (first, last) = bandMaps.GetOrAdd((sampleRate, size), key => CreateBandMap(key.Item1, key.Item2));

        var window = new float[size];
        for (int i = 0; i < size; i++) { window[i] = 0.5f - 0.5f * MathF.Cos(2.0f * MathF.PI * i / (size - 1)); }

        var re = new float[size];
        var im = new float[size];
        var result = new float[frames][];
        float peak = 0.0f;
        for (int f = 0; f < frames; f++)
        {
            int start = f * hop - size / 2;
            for (int i = 0; i < size; i++)
            {
                int index = start + i;
                float value = 0.0f;
                if (index >= 0 && index < frameCount)
                {
                    for (int c = 0; c < channels; c++) { value += samples[index * channels + c]; }
                    value /= channels * 32768.0f;
                }
                re[i] = value * window[i];
                im[i] = 0.0f;
            }
            Fft.Forward(re, im);

            var bands = new float[Bands.Count];
            for (int b = 0; b < Bands.Count; b++)
            {
                float sum = 0.0f;
                for (int k = first[b]; k <= last[b]; k++) { sum += re[k] * re[k] + im[k] * im[k]; }
                bands[b] = sum / (last[b] - first[b] + 1);
                peak = Math.Max(peak, bands[b]);
            }
            result[f] = bands;
        }

        if (peak > 0.0f)
        {
            foreach (float[] bands in result)
            {
                for (int b = 0; b < Bands.Count; b++) { bands[b] /= peak; }
            }
        }

        return new Fingerprint { Frames = result };
    }

    /// <summary>
    /// The FFT bins that make up each band. Low bands are narrower than one bin, so they take the nearest bin;
    /// neighbouring low bands then share a value, which the waterfall's blur hides.
    /// </summary>
    private static (int[] First, int[] Last) CreateBandMap(int sampleRate, int size)
    {
        var first = new int[Bands.Count];
        var last = new int[Bands.Count];
        float binWidth = sampleRate / (float)size;
        int maxBin = size / 2 - 1;
        for (int b = 0; b < Bands.Count; b++)
        {
            int lo = (int)MathF.Ceiling(Bands.Edges[b] / binWidth);
            int hi = (int)MathF.Floor(Bands.Edges[b + 1] / binWidth - 0.0001f);
            if (hi < lo)
            {
                lo = hi = (int)MathF.Round(Bands.Centres[b] / binWidth);
            }
            first[b] = Math.Clamp(lo, 1, maxBin);
            last[b] = Math.Clamp(hi, first[b], maxBin);
        }
        return (first, last);
    }
}
