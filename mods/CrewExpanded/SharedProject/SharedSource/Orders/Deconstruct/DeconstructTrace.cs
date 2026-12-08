using Barotrauma;
using CrewExpanded.Core;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Deconstruct;

/// <summary>
/// Optional console trace of what Deconstruct bots decide (what they feed, collect and store, and why they skip
/// something), switched with the cheat-only <c>bloat_crewexpanded_deconstructtrace</c> command. Off by default.
/// </summary>
public static class DeconstructTrace
{
    public static bool Enabled { get; set; }

    public static void Log(Character character, string message)
    {
        if (!Enabled) { return; }
        Services.DebugConsole.NewMessage($"[Deconstruct] {character.Name}: {message}", Color.LightSkyBlue);
    }
}
