using Barotrauma;
using CrewExpanded.Core;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Mine;

/// <summary>
/// Optional console trace of what Mine Nearby bots decide (state and phase changes, picks, give-ups), switched with the
/// cheat-only <c>bloat_crewexpanded_minetrace</c> command. Off by default; only logs on changes, never every update.
/// </summary>
public static class MiningTrace
{
    public static bool Enabled { get; set; }

    public static void Log(Character character, string message)
    {
        if (!Enabled) { return; }
        Services.DebugConsole.NewMessage($"[Mine] {character.Name}: {message}", Color.LightSkyBlue);
    }
}
