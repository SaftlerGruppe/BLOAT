using Barotrauma;
using EngineerExpanded.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace EngineerExpanded.UI;

/// <summary>
/// Loads and caches the symptom icons from Content/UI/SymptomIcons.png (art/make_ui_sprites.py): 64x64 cells that
/// show the faulty part itself, one per <see cref="Kind"/>, and after them the dark disc with a steel ring that goes
/// under each icon, as on the vanilla status icons.
/// </summary>
public static class SymptomIcons
{
    public enum Kind
    {
        HousingOpen = 0,
        Moisture = 1,
        Corrosion = 2,
        BlownFuse = 3,
        WireBypass = 4,
        LooseTerminal = 5,
        CapacitorRipple = 6,
        ScorchedInsulation = 7,
        TapePatch = 8,
        FriedBoard = 9,
        FineTuned = 10,
        Nominal = 11,
    }

    private const int Cell = 64;
    private const int IconCount = 12;
    private const int FrameCell = 12;

    private static readonly Sprite?[] Icons = new Sprite?[IconCount];
    private static Sprite? frame;
    private static bool attemptedLoad;

    public static Sprite? Get(Kind kind)
    {
        EnsureLoaded();
        int idx = (int)kind;
        return idx >= 0 && idx < Icons.Length ? Icons[idx] : null;
    }

    /// <summary>
    /// Draws a symptom icon on its disc. Returns false when the sprites are missing, so the caller can draw a fallback.
    /// </summary>
    public static bool Draw(SpriteBatch sb, Rectangle rect, Kind kind)
    {
        Sprite? icon = Get(kind);
        if (icon == null || frame == null) { return false; }
        float scale = Math.Min(rect.Width, rect.Height) / (float)Cell;
        Vector2 center = rect.Center.ToVector2();
        frame.Draw(sb, center, Color.White, frame.Origin, 0f, scale);
        icon.Draw(sb, center, Color.White, icon.Origin, 0f, scale);
        return true;
    }

    private static void EnsureLoaded()
    {
        if (attemptedLoad) { return; }
        attemptedLoad = true;

        string? packageDir = Services.ContentPackage.ContentPackage?.Dir;
        if (string.IsNullOrEmpty(packageDir)) { return; }

        string path = Path.Combine(packageDir, "Content", "UI", "SymptomIcons.png");
        if (!File.Exists(path)) { return; }

        for (int i = 0; i < Icons.Length; i++)
        {
            Icons[i] = new Sprite(path, new Rectangle(i * Cell, 0, Cell, Cell), new Vector2(0.5f, 0.5f), 0f);
        }
        frame = new Sprite(path, new Rectangle(FrameCell * Cell, 0, Cell, Cell), new Vector2(0.5f, 0.5f), 0f);
    }

    public static void Dispose()
    {
        for (int i = 0; i < Icons.Length; i++)
        {
            Icons[i]?.Remove();
            Icons[i] = null;
        }
        frame?.Remove();
        frame = null;
        attemptedLoad = false;
    }
}
