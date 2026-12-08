using Barotrauma;
using EngineerExpanded.Core;
using Microsoft.Xna.Framework;

namespace EngineerExpanded.UI;

/// <summary>
/// Loads and caches the 12 custom 64x64 Engineer symptom icon sprites from Content/UI/SymptomIcons.png.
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

    private static readonly Sprite?[] Sprites = new Sprite?[12];
    private static bool attemptedLoad;

    public static Sprite? Get(Kind kind)
    {
        EnsureLoaded();
        int idx = (int)kind;
        return idx >= 0 && idx < Sprites.Length ? Sprites[idx] : null;
    }

    private static void EnsureLoaded()
    {
        if (attemptedLoad) { return; }
        attemptedLoad = true;

        string? packageDir = Services.ContentPackage.ContentPackage?.Dir;
        if (string.IsNullOrEmpty(packageDir)) { return; }

        string path = Path.Combine(packageDir, "Content", "UI", "SymptomIcons.png");
        if (!File.Exists(path)) { return; }

        for (int i = 0; i < Sprites.Length; i++)
        {
            Sprites[i] = new Sprite(path, new Rectangle(i * 64, 0, 64, 64), new Vector2(0.5f, 0.5f), 0f);
        }
    }

    public static void Dispose()
    {
        for (int i = 0; i < Sprites.Length; i++)
        {
            Sprites[i]?.Remove();
            Sprites[i] = null;
        }
        attemptedLoad = false;
    }
}
