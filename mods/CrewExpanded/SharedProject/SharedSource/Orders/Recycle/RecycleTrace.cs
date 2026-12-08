using Barotrauma;
using CrewExpanded.Core;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Recycle;

/// <summary>
/// Optional console trace of what Recycle bots decide (the jobs they pick, why they skip something, what they say),
/// switched with the cheat-only <c>bloat_crewexpanded_recycletrace</c> command. Off by default.
/// </summary>
public static class RecycleTrace
{
    public static bool Enabled { get; set; }

    public static void Log(Character character, string message)
    {
        if (!Enabled) { return; }
        Services.DebugConsole.NewMessage($"[Recycle] {character.Name}: {message}", Color.LightSkyBlue);
    }
}
