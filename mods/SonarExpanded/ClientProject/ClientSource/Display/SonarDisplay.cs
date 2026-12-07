using Barotrauma;
using Barotrauma.Items.Components;
using Microsoft.Xna.Framework;
using SonarExpanded.Components;

namespace SonarExpanded.Display;

/// <summary>
/// Shared numbers and lookups for the changes to the vanilla sonar display (milestones M1 and M2).
/// </summary>
internal static class SonarDisplay
{
    /// <summary>Furthest zoom-out: the display shows 2x the terminal's range (D27). Vanilla stops at 1.</summary>
    public const float MinZoom = 0.5f;

    /// <summary>Vanilla's closest zoom, unchanged.</summary>
    public const float MaxZoom = 4.0f;

    /// <summary>A directional ping reaches this multiple of the terminal's range on the display (D26).</summary>
    public const float DirectionalReach = 2.0f;

    /// <summary>Vanilla's directional ping sector is 30 degrees, so 15 to each side.</summary>
    public static readonly float DirectionalDot = MathF.Cos(MathHelper.ToRadians(15.0f));

    // Same tag ItemExtensions.xml uses, so the patches act on exactly the terminals that carry our component.
    private static readonly Identifier NavTerminalTag = "navterminal".ToIdentifier();

    /// <summary>
    /// True for the sonar of a nav terminal. Usable while the item is still being built (before our
    /// component exists), which <see cref="Sonar.CreateGUI"/> needs.
    /// </summary>
    public static bool IsNavTerminal(Sonar sonar) => sonar.Item.Prefab.Tags.Contains(NavTerminalTag);

    /// <summary>Our component on the same item, or null for sonars the mod leaves alone (handheld, monitors, beacons).</summary>
    public static SonarExpandedConsole? GetConsole(Sonar sonar) => sonar.Item.GetComponent<SonarExpandedConsole>();

    /// <summary>How much faster blips fade on a damaged terminal, relative to an intact one (vanilla: 0.5/s to 2/s).</summary>
    public static float DamageFadeFactor(Item item)
    {
        if (item.MaxCondition <= 0.0f) { return 1.0f; }
        float distort = MathHelper.Clamp(1.0f - item.Condition / item.MaxCondition, 0.0f, 1.0f);
        return MathHelper.Lerp(1.0f, 4.0f, distort);
    }
}
