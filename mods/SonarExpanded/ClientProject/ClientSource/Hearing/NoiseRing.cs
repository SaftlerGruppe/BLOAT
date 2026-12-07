using Barotrauma;
using Barotrauma.Items.Components;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace SonarExpanded.Hearing;

/// <summary>
/// D36 (user, 2026-12-07): the crew's estimate of how far creatures can hear our sub, drawn on the sonar display as a
/// soft orange band around the centre: "probably heard inside here". Deliberately rough:
/// <list type="bullet">
/// <item>Built only from what the crew would know: the machinery they run (engines at their throttle, reactor load,
/// pumps, turrets firing, pings, doors and other devices), read from those items' AI sound ranges. Left out: the
/// hulls' lingering sound range and crew footsteps.</item>
/// <item>One circle around the sub, from the loudest source, ignoring direction: a directional ping counts like a
/// full one, and the captain has to know it is only that loud inside its cone.</item>
/// <item>Averaged over a few seconds, so a ping or a turret shot only nudges it.</item>
/// <item>A band, not a line: it starts at half the range (creatures without line of sight hear only half as far)
/// and fades out past the full range. Low Helm skill makes it wider, fainter and off by up to about 35%, drifting
/// slowly; Helm 100 is close to the truth.</item>
/// </list>
/// Display only; the creature AI is not touched. Drawn for a hearing of 1 (most species).
/// </summary>
internal sealed class NoiseRing
{
    private const double ItemRefreshSeconds = 10.0;

    /// <summary>Time constant of the average, in seconds.</summary>
    private const float AverageSeconds = 4.0f;

    /// <summary>Largest error of the estimate at Helm 0 and Helm 100 (share of the range).</summary>
    private const float MaxErrorAtLowSkill = 0.35f, MaxErrorAtHighSkill = 0.05f;

    /// <summary>How far past the estimate the band fades out (share of the range), at Helm 0 and Helm 100.</summary>
    private const float WidthAtLowSkill = 0.35f, WidthAtHighSkill = 0.10f;

    private const int Segments = 96;
    // Orange, so it stands apart from the green and cyan contacts and walls (user, 2026-12-07; was faint LimeGreen).
    private static readonly Color BandColor = new(255, 150, 40);

    private readonly List<Item> items = new();
    private Submarine? itemsSub;
    private double itemsRefreshAt;

    private float averageRange;
    private float helmSkill;
    private double now;
    private readonly float phase1 = Rand.Range(0.0f, MathHelper.TwoPi);
    private readonly float phase2 = Rand.Range(0.0f, MathHelper.TwoPi);

    public void Clear()
    {
        items.Clear();
        itemsSub = null;
        averageRange = 0.0f;
    }

    public void Update(Submarine? sub, double now, float deltaTime, float helmSkill)
    {
        this.now = now;
        this.helmSkill = helmSkill;
        float loudest = 0.0f;
        if (sub != null)
        {
            if (sub != itemsSub || now >= itemsRefreshAt)
            {
                itemsSub = sub;
                itemsRefreshAt = now + ItemRefreshSeconds;
                items.Clear();
                foreach (Item item in sub.GetItems(alsoFromConnectedSubs: true))
                {
                    if (item.AiTarget != null) { items.Add(item); }
                }
            }
            foreach (Item item in items)
            {
                if (item.Removed || item.AiTarget == null) { continue; }
                loudest = Math.Max(loudest, item.AiTarget.SoundRange);
            }
        }
        averageRange += (loudest - averageRange) * (1.0f - MathF.Exp(-deltaTime / AverageSeconds));
    }

    /// <summary>The crew's estimate of the range (world units): the average, off by a slowly drifting error.</summary>
    private float EstimatedRange()
    {
        float maxError = MathHelper.Lerp(MaxErrorAtLowSkill, MaxErrorAtHighSkill, helmSkill);
        float t = (float)now;
        float drift = 0.6f * MathF.Sin(t * MathHelper.TwoPi / 37.0f + phase1) + 0.4f * MathF.Sin(t * MathHelper.TwoPi / 13.0f + phase2);
        return averageRange * (1.0f + maxError * drift);
    }

    public void Draw(SpriteBatch spriteBatch, Sonar sonar)
    {
        float scale = sonar.DisplayScale;
        float displayRadius = sonar.DisplayRadius;
        float estimate = EstimatedRange() * scale;
        if (scale <= 0.0f || estimate < 4.0f) { return; }

        float width = MathHelper.Lerp(WidthAtLowSkill, WidthAtHighSkill, helmSkill);
        float peak = MathHelper.Lerp(0.22f, 0.32f, helmSkill);
        float inner = estimate * 0.5f;
        float outer = estimate * (1.0f + 2.5f * width);
        // Rings about 3 px apart and 3 px wide, so the band reads as one soft gradient.
        int rings = Math.Clamp((int)((outer - inner) / 3.0f), 3, 40);

        for (int k = 0; k <= rings; k++)
        {
            float radius = MathHelper.Lerp(inner, outer, k / (float)rings);
            if (radius > displayRadius) { break; }
            float alpha = Profile(radius / estimate, width) * peak;
            if (alpha <= 0.005f) { continue; }
            DrawCircle(spriteBatch, sonar, radius, BandColor * alpha);
        }
    }

    /// <summary>Band strength at <paramref name="x"/> times the estimate: rises from half the range, fades past it.</summary>
    private static float Profile(float x, float width)
    {
        if (x <= 0.5f) { return 0.0f; }
        if (x <= 1.0f)
        {
            float s = Math.Clamp((x - 0.5f) / 0.4f, 0.0f, 1.0f);
            return s * s * (3.0f - 2.0f * s);
        }
        float d = (x - 1.0f) / width;
        return MathF.Exp(-d * d);
    }

    private static void DrawCircle(SpriteBatch spriteBatch, Sonar sonar, float radius, Color color)
    {
        Vector2 previous = new(radius, 0.0f);
        for (int i = 1; i <= Segments; i++)
        {
            float angle = MathHelper.TwoPi * i / Segments;
            var point = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
            sonar.DrawLine(spriteBatch, previous, point, color, width: 3);
            previous = point;
        }
    }
}
