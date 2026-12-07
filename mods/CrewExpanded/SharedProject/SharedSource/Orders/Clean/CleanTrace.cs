using Barotrauma;
using CrewExpanded.Core;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Clean;

/// <summary>
/// Optional console trace of what cleaning bots decide (getting ready, picks, sprays, give-ups), switched with the
/// cheat-only <c>bloat_crewexpanded_cleantrace</c> command. Off by default; only logs on changes, never every update.
/// </summary>
public static class CleanTrace
{
    public static bool Enabled { get; set; }

    public static void Log(Character character, string message)
    {
        if (!Enabled) { return; }
        Services.DebugConsole.NewMessage($"[Clean] {character.Name}: {message}", Color.LightSkyBlue);
    }
}
