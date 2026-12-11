using System.Text.RegularExpressions;
using Barotrauma;
using EngineerExpanded.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace EngineerExpanded.UI;

/// <summary>
/// The hand of whoever kept the Field Manual: handwritten text and lines drawn without a ruler. The game's
/// text blocks only take the game's own fonts, so the manual lays out and draws its text itself, with the
/// handwriting font that ships with the mod (Caveat, SIL Open Font License, <c>Content/Fonts</c>).
/// Nothing here is random at run time: every wobble comes from a seed, so a page looks the same each frame.
/// </summary>
internal static partial class ManualHand
{
    public enum Pen
    {
        /// <summary>Page numbers, running heads, labels in a diagram.</summary>
        Small,
        /// <summary>The text of a page.</summary>
        Body,
        /// <summary>Pressed harder: a label, a line of the contents.</summary>
        Strong,
        /// <summary>The title of a page.</summary>
        Heading,
        /// <summary>The title of the manual.</summary>
        Title,
    }

    public enum Align
    {
        Left,
        Center,
        Right,
    }

    /// <summary>A text that has been broken into lines for a width.</summary>
    public sealed class Block
    {
        public readonly List<Line> Lines = new();
        public ScalableFont? Font;
        public float Scale = 1f;
        public int Height;
        /// <summary>The width of the widest line.</summary>
        public float Width;
    }

    public sealed class Line
    {
        public readonly List<(float X, string Text, Color Color)> Parts = new();
        public float X;
        public float Y;
        public float Width;
        public int Seed;
    }

    private static readonly Dictionary<Pen, ScalableFont> Fonts = new();
    private static readonly HashSet<Pen> FontsTried = new();

    [GeneratedRegex(@"‖color:(\d+),(\d+),(\d+)‖(.*?)‖color:end‖", RegexOptions.Singleline)]
    private static partial Regex ColorPattern();

    /// <summary>Frees the fonts. They are made for one interface scale, so a change of resolution needs new ones.</summary>
    public static void Dispose()
    {
        foreach (ScalableFont font in Fonts.Values)
        {
            font.Dispose();
        }
        Fonts.Clear();
        FontsTried.Clear();
    }

    // ---------------------------------------------------------------------------------------------------
    // Fonts
    // ---------------------------------------------------------------------------------------------------

    private static (string File, int Size) Describe(Pen pen) => pen switch
    {
        Pen.Small => ("Caveat-Regular.ttf", 21),
        Pen.Body => ("Caveat-Regular.ttf", 26),
        Pen.Strong => ("Caveat-Bold.ttf", 27),
        Pen.Heading => ("Caveat-Bold.ttf", 42),
        _ => ("Caveat-Bold.ttf", 58),
    };

    /// <summary>The game's font that stands in when the handwriting cannot be used.</summary>
    private static ScalableFont? Printed(Pen pen) => pen switch
    {
        Pen.Small => GUIStyle.SmallFont.Value,
        Pen.Heading or Pen.Title => GUIStyle.LargeFont.Value,
        _ => GUIStyle.Font.Value,
    };

    /// <summary>
    /// The handwriting covers Latin and Cyrillic. A translation into another script is set in the game's
    /// font for that language instead of showing empty boxes.
    /// </summary>
    private static bool CanWrite(string text)
    {
        foreach (char c in text)
        {
            if (c is >= '԰' and < ' ' or >= '⺀') { return false; }
        }
        return true;
    }

    private static ScalableFont? FontFor(Pen pen, string text)
    {
        if (!CanWrite(text)) { return Printed(pen); }
        if (Fonts.TryGetValue(pen, out ScalableFont? font)) { return font; }
        if (!FontsTried.Add(pen)) { return Printed(pen); }

        (string file, int size) = Describe(pen);
        string? packageDir = Services.ContentPackage.ContentPackage?.Dir;
        string path = string.IsNullOrEmpty(packageDir) ? string.Empty : Path.Combine(packageDir, "Content", "Fonts", file);
        if (!File.Exists(path)) { return Printed(pen); }

        try
        {
            font = new ScalableFont(path, (uint)Math.Max(8, GUI.IntScale(size)), GameMain.Instance.GraphicsDevice);
            Fonts[pen] = font;
            return font;
        }
        catch (Exception e)
        {
            Services.DebugConsole.NewMessage($"[EngineerExpanded] The Field Manual's handwriting could not be loaded ({e.Message}). Using the game's font.", Color.Orange);
            return Printed(pen);
        }
    }

    // ---------------------------------------------------------------------------------------------------
    // Text
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// Breaks a text into lines no wider than <paramref name="width"/>. The text may carry the game's
    /// colour tags (<c>‖color:r,g,b‖…‖color:end‖</c>): a different pen for a few words.
    /// </summary>
    public static Block Layout(string text, Pen pen, float scale, int width, Color ink, Align align = Align.Left)
    {
        var block = new Block { Scale = scale };
        ScalableFont? font = FontFor(pen, text);
        block.Font = font;
        if (font == null || string.IsNullOrEmpty(text)) { return block; }

        // Written lines stand closer than the game sets its printed ones.
        bool handwritten = Fonts.ContainsValue(font);
        float step = font.LineHeight * scale * (handwritten ? 0.82f : 1f);
        float lift = handwritten ? font.LineHeight * scale * 0.14f : 0f;
        float space = font.MeasureString("a a").X - font.MeasureString("aa").X;
        if (space <= 0f) { space = font.Size * 0.25f; }
        space *= scale;

        // Words are what stays together on a line; a word can change pens inside (a coloured term and its colon).
        var words = new List<List<(string Text, Color Color)>?>();   // null: the end of a paragraph line
        var word = new List<(string Text, Color Color)>();
        void EndWord()
        {
            if (word.Count > 0) { words.Add(word); word = new List<(string, Color)>(); }
        }
        void Feed(string run, Color color)
        {
            int start = 0;
            for (int i = 0; i <= run.Length; i++)
            {
                bool atEnd = i == run.Length;
                if (!atEnd && run[i] != ' ' && run[i] != '\n') { continue; }
                if (i > start) { word.Add((run[start..i], color)); }
                if (!atEnd)
                {
                    EndWord();
                    if (run[i] == '\n') { words.Add(null); }
                }
                start = i + 1;
            }
        }

        int at = 0;
        foreach (Match match in ColorPattern().Matches(text))
        {
            Feed(text[at..match.Index], ink);
            Feed(match.Groups[4].Value, new Color(int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value), int.Parse(match.Groups[3].Value)));
            at = match.Index + match.Length;
        }
        Feed(text[at..], ink);
        EndWord();

        float y = -lift;
        var line = new Line { Y = y };
        bool lineIsEmpty = true;
        void EndLine(bool paragraphGap)
        {
            if (!lineIsEmpty)
            {
                line.Seed = block.Lines.Count * 7919 + text.Length * 31 + (line.Parts.Count > 0 ? line.Parts[0].Text.GetHashCode(StringComparison.Ordinal) : 0);
                line.X = align switch
                {
                    Align.Center => (width - line.Width) / 2f,
                    Align.Right => width - line.Width,
                    _ => 0f,
                };
                block.Lines.Add(line);
                block.Width = Math.Max(block.Width, line.Width);
                y += step;
            }
            else if (paragraphGap)
            {
                // An empty line between paragraphs is a small gap, not a whole line.
                y += step * 0.5f;
            }
            line = new Line { Y = y };
            lineIsEmpty = true;
        }

        foreach (List<(string Text, Color Color)>? next in words)
        {
            if (next == null)
            {
                EndLine(paragraphGap: true);
                continue;
            }

            float wordWidth = 0f;
            foreach ((string part, _) in next) { wordWidth += font.MeasureString(part).X * scale; }

            if (!lineIsEmpty && line.Width + space + wordWidth > width) { EndLine(paragraphGap: false); }
            float x = lineIsEmpty ? 0f : line.Width + space;
            foreach ((string part, Color color) in next)
            {
                line.Parts.Add((x, part, color));
                x += font.MeasureString(part).X * scale;
            }
            line.Width = x;
            lineIsEmpty = false;
        }
        EndLine(paragraphGap: false);

        block.Height = block.Lines.Count == 0 ? 0 : (int)MathF.Ceiling(block.Lines[^1].Y + step + lift);
        return block;
    }

    /// <summary>Writes a block. No line is quite level and none starts quite where the last one did.</summary>
    public static void Draw(SpriteBatch sb, Block block, Vector2 origin)
    {
        if (block.Font == null) { return; }
        bool handwritten = Fonts.ContainsValue(block.Font);
        var scale = new Vector2(block.Scale);

        foreach (Line line in block.Lines)
        {
            float tilt = handwritten ? Wobble(line.Seed, 1) * 0.006f : 0f;
            var along = new Vector2(MathF.Cos(tilt), MathF.Sin(tilt));
            var start = new Vector2(
                origin.X + line.X + (handwritten ? Wobble(line.Seed, 2) * 1.5f * GUI.Scale : 0f),
                origin.Y + line.Y + (handwritten ? Wobble(line.Seed, 3) * 1.0f * GUI.Scale : 0f));
            // Tilted around the middle of the line, so that a long line does not drift off its place.
            start -= along * (line.Width / 2f) - new Vector2(line.Width / 2f, 0f);

            foreach ((float x, string text, Color color) in line.Parts)
            {
                block.Font.DrawString(sb, text, start + along * x, color, tilt, Vector2.Zero, scale, SpriteEffects.None, 0f);
            }
        }
    }

    /// <summary>The width of a short text on one line.</summary>
    public static float Measure(string text, Pen pen, float scale = 1f)
    {
        ScalableFont? font = FontFor(pen, text);
        return font == null ? 0f : font.MeasureString(text).X * scale;
    }

    // ---------------------------------------------------------------------------------------------------
    // Lines
    // ---------------------------------------------------------------------------------------------------

    /// <summary>A value from -1 to 1 that depends only on the seed and the channel.</summary>
    public static float Wobble(int seed, int channel)
    {
        unchecked
        {
            uint h = (uint)seed * 2654435761u + (uint)channel * 40503u;
            h ^= h >> 15;
            h *= 2246822519u;
            h ^= h >> 13;
            h *= 3266489917u;
            h ^= h >> 16;
            return (h & 0xFFFF) / 32767.5f - 1f;
        }
    }

    /// <summary>
    /// A short piece of a pencil line. Graphite is not a solid line: it is a few thin, faint strokes side by
    /// side that do not quite cover each other, darker where the hand pressed and missing where the paper
    /// was rough.
    /// </summary>
    private static void Graphite(SpriteBatch sb, Vector2 from, Vector2 to, Color color, int seed, float weight)
    {
        Vector2 delta = to - from;
        float length = delta.Length();
        if (length < 0.01f) { return; }
        var across = new Vector2(-delta.Y, delta.X) / length;
        float pressure = 0.75f + 0.25f * Wobble(seed / 7, 40);        // changes slowly along the line
        int strands = Math.Max(2, (int)MathF.Round(weight * 1.6f * GUI.Scale));

        for (int k = 0; k < strands; k++)
        {
            float grain = Wobble(seed, k + 20);
            // The paper's tooth: now and then a strand leaves no mark.
            if (grain > 0.72f) { continue; }
            float offset = (k - (strands - 1) / 2f) * 0.75f + Wobble(seed, k + 30) * 0.45f;
            float alpha = Math.Clamp(pressure * (0.46f + 0.2f * grain), 0.1f, 0.8f);
            GUI.DrawLine(sb, from + across * offset, to + across * (offset + Wobble(seed, k + 35) * 0.3f), color * alpha, width: 1f);
        }
    }

    /// <summary>A line drawn by hand in pencil: it wanders a little, and the pencil went over it twice.</summary>
    public static void Stroke(SpriteBatch sb, Vector2 from, Vector2 to, Color color, int seed, float width = 2f, bool twice = true)
    {
        Vector2 delta = to - from;
        float length = delta.Length();
        if (length < 1f) { return; }
        Vector2 along = delta / length;
        var across = new Vector2(-along.Y, along.X);
        int pieces = Math.Max(1, (int)(length / (8f * GUI.Scale)));
        float sway = 0.9f * GUI.Scale;

        for (int pass = 0; pass < (twice ? 2 : 1); pass++)
        {
            int s = seed + pass * 101;
            // The second pass starts and ends a little off the first, as a hand does.
            Vector2 previous = from + across * Wobble(s, 0) * sway * pass - along * Wobble(s, 50) * 2f * pass;
            for (int i = 1; i <= pieces; i++)
            {
                // A slow bend over the whole length, and the tremble of the hand on top of it.
                float bend = MathF.Sin(i / (float)pieces * MathF.PI * (1f + Math.Abs(Wobble(s, 60)))) * Wobble(s, 61) * 1.6f * GUI.Scale;
                Vector2 point = from + along * (length * i / pieces) + across * (Wobble(s, i) * sway + bend);
                if (i == pieces && pass == 1) { point += along * Wobble(s, 51) * 3f * GUI.Scale; }
                Graphite(sb, previous, point, pass == 0 ? color : color * 0.6f, s * 31 + i, width);
                previous = point;
            }
        }
    }

    /// <summary>
    /// A frame drawn by hand around an area: a loop of the pen with round corners, never quite a rectangle,
    /// a little tilted, and closed where the hand happened to arrive. It stays outside the area it frames.
    /// A long frame cannot be drawn in one sure movement: its long sides sag and waver, the pen stutters,
    /// and it went round a second time over part of the way.
    /// </summary>
    public static void Box(SpriteBatch sb, Rectangle area, Color color, int seed, float width = 2f)
    {
        bool isLong = area.Width > area.Height * 4;
        Loop(sb, area, color, seed, width, from: 0f, to: 1f, isLong);
        if (isLong)
        {
            // The second time round: fainter, a little off, and given up before it is all the way round.
            float begin = 0.08f + Math.Abs(Wobble(seed, 30)) * 0.25f;
            Rectangle outer = area;
            outer.Inflate((int)(2.5f * GUI.Scale), (int)(2.5f * GUI.Scale));
            Loop(sb, outer, color * 0.6f, seed + 977, Math.Max(1f, width - 1f), begin, begin + 0.45f + Math.Abs(Wobble(seed, 31)) * 0.25f, isLong);
        }
    }

    private static void Loop(SpriteBatch sb, Rectangle area, Color color, int seed, float width, float from, float to, bool isLong)
    {
        Vector2 center = area.Center.ToVector2();
        float sway = 1.6f * GUI.Scale;
        // The loop runs outside the area, so that it does not touch what it frames.
        float clearance = (isLong ? 3.2f : 2f) * sway;
        float a = area.Width / 2f + clearance;
        float b = area.Height / 2f + clearance;
        // Rounder for a small frame, squarer for a long one (a superellipse).
        float squareness = Math.Clamp(a / b, 2.2f, 6f);
        float tilt = Wobble(seed, 1) * 0.05f * b / a;
        float phase1 = Wobble(seed, 2) * MathF.PI;
        float phase2 = Wobble(seed, 3) * MathF.PI;
        float phase3 = Wobble(seed, 6) * MathF.PI;
        float phase4 = Wobble(seed, 7) * MathF.PI;
        float start = -2.4f + Wobble(seed, 4) * 0.5f;          // near the top left corner
        float overrun = 0.05f + Math.Abs(Wobble(seed, 5)) * 0.12f;

        int steps = Math.Clamp((int)((a + b) / (4f * GUI.Scale)), 28, 160);
        Vector2 previous = default;
        bool hasPrevious = false;
        for (int i = (int)(from * steps); i <= (int)(to * steps); i++)
        {
            float progress = i / (float)steps;
            float t = start + progress * (MathF.Tau + overrun);
            float cos = MathF.Cos(t);
            float sin = MathF.Sin(t);
            var point = new Vector2(
                a * MathF.Sign(cos) * MathF.Pow(Math.Abs(cos), 2f / squareness),
                b * MathF.Sign(sin) * MathF.Pow(Math.Abs(sin), 2f / squareness));
            // The hand wanders in and out, and ends a little outside of where it began.
            float drift = sway * (MathF.Sin(2f * t + phase1) + 0.6f * MathF.Sin(5f * t + phase2)) + sway * 1.6f * progress * progress;
            point += new Vector2(cos, sin) * drift;
            if (isLong)
            {
                // Along a long side the line sags and wavers, and the pen stutters.
                float along = point.X / a;
                float side = MathF.Sign(sin);
                point.Y += sway * (2.0f * MathF.Sin(along * 2.6f + phase3 * side) + 1.0f * MathF.Sin(along * 7.3f + phase4 + side) + 0.5f * Wobble(seed + i, 8));
                point.X += sway * 0.5f * Wobble(seed + i, 9);
            }
            point = new Vector2(point.X + point.Y * tilt * 2f, point.Y - point.X * tilt);
            point += center;

            if (hasPrevious)
            {
                // The pen presses harder in places.
                float press = isLong ? width + 0.8f * Wobble(seed + i / 5, 10) : width;
                Graphite(sb, previous, point, color, seed * 31 + i, Math.Max(1f, press));
            }
            previous = point;
            hasPrevious = true;
        }
    }

    /// <summary>An arrow from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public static void Arrow(SpriteBatch sb, Vector2 from, Vector2 to, Color color, int seed, float head, float width = 2f)
    {
        Vector2 along = Vector2.Normalize(to - from);
        var across = new Vector2(-along.Y, along.X);
        Stroke(sb, from, to, color, seed, width);
        Stroke(sb, to - along * head + across * head * 0.8f, to, color, seed + 7, width, twice: false);
        Stroke(sb, to - along * head - across * head * 0.8f, to, color, seed + 8, width, twice: false);
    }

    /// <summary>A stroke of a highlighter across an area.</summary>
    public static void Highlight(SpriteBatch sb, Rectangle area, Color color, int seed)
    {
        int bands = 3;
        int bandHeight = Math.Max(1, area.Height / bands);
        for (int i = 0; i < bands; i++)
        {
            int inset = (int)(Math.Abs(Wobble(seed, i)) * 6f * GUI.Scale);
            int outset = (int)(Math.Abs(Wobble(seed, i + 10)) * 6f * GUI.Scale);
            GUI.DrawRectangle(sb, new Rectangle(area.X - inset, area.Y + i * bandHeight, area.Width + inset + outset, bandHeight), color, isFilled: true);
        }
    }
}
