namespace SonarExpanded.Hearing;

/// <summary>
/// The frequency axis shared by the fingerprints, the noise model and the waterfall: log-spaced bands from
/// 40 Hz to 4 kHz (the range the mockups were drawn with), and three coarse bands for the cheap detection maths.
/// </summary>
internal static class Bands
{
    public const int Count = 160;
    public const float MinFrequency = 40.0f;
    public const float MaxFrequency = 4000.0f;

    /// <summary>Coarse bands used to decide what is audible: low (below 250 Hz), mid (to 1 kHz), high.</summary>
    public const int CoarseCount = 3;
    public const int Low = 0, Mid = 1, High = 2;

    /// <summary>Band edges in Hz; band i spans Edges[i]..Edges[i + 1].</summary>
    public static readonly float[] Edges = CreateEdges();

    /// <summary>Geometric centre of each band in Hz.</summary>
    public static readonly float[] Centres = CreateCentres();

    /// <summary>The coarse band each fine band belongs to.</summary>
    public static readonly int[] CoarseOf = CreateCoarseMap();

    /// <summary>How many fine bands each coarse band has.</summary>
    public static readonly int[] CoarseSize = CreateCoarseSizes();

    private static float[] CreateEdges()
    {
        var edges = new float[Count + 1];
        for (int i = 0; i <= Count; i++)
        {
            edges[i] = MinFrequency * MathF.Pow(MaxFrequency / MinFrequency, i / (float)Count);
        }
        return edges;
    }

    private static float[] CreateCentres()
    {
        var centres = new float[Count];
        for (int i = 0; i < Count; i++) { centres[i] = MathF.Sqrt(Edges[i] * Edges[i + 1]); }
        return centres;
    }

    private static int[] CreateCoarseMap()
    {
        var map = new int[Count];
        for (int i = 0; i < Count; i++)
        {
            map[i] = Centres[i] < 250.0f ? Low : Centres[i] < 1000.0f ? Mid : High;
        }
        return map;
    }

    private static int[] CreateCoarseSizes()
    {
        var sizes = new int[CoarseCount];
        foreach (int coarse in CoarseOf) { sizes[coarse]++; }
        return sizes;
    }

    /// <summary>The fine band that contains <paramref name="frequency"/>, or -1 outside the axis.</summary>
    public static int IndexOf(float frequency)
    {
        if (frequency < MinFrequency || frequency >= MaxFrequency) { return -1; }
        int index = (int)(MathF.Log(frequency / MinFrequency) / MathF.Log(MaxFrequency / MinFrequency) * Count);
        return Math.Clamp(index, 0, Count - 1);
    }

    public static float ToDb(float power) => 10.0f * MathF.Log10(Math.Max(power, 1e-12f));

    public static float FromDb(float db) => MathF.Pow(10.0f, db / 10.0f);
}
