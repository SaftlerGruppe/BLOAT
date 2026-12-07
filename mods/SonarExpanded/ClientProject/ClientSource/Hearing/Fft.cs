namespace SonarExpanded.Hearing;

/// <summary>A small in-place radix-2 FFT, enough for fingerprinting sound clips (no external library needed).</summary>
internal static class Fft
{
    /// <summary>Transforms <paramref name="re"/>/<paramref name="im"/> in place. The length must be a power of two.</summary>
    public static void Forward(float[] re, float[] im)
    {
        int n = re.Length;

        // Bit-reversal permutation.
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) { j ^= bit; }
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (int length = 2; length <= n; length <<= 1)
        {
            double angle = -2.0 * Math.PI / length;
            float wRe = (float)Math.Cos(angle), wIm = (float)Math.Sin(angle);
            int half = length >> 1;
            for (int start = 0; start < n; start += length)
            {
                float curRe = 1.0f, curIm = 0.0f;
                for (int k = 0; k < half; k++)
                {
                    int a = start + k, b = a + half;
                    float tRe = re[b] * curRe - im[b] * curIm;
                    float tIm = re[b] * curIm + im[b] * curRe;
                    re[b] = re[a] - tRe;
                    im[b] = im[a] - tIm;
                    re[a] += tRe;
                    im[a] += tIm;
                    float nextRe = curRe * wRe - curIm * wIm;
                    curIm = curRe * wIm + curIm * wRe;
                    curRe = nextRe;
                }
            }
        }
    }
}
