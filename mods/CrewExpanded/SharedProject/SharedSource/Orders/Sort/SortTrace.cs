using Barotrauma;
using CrewExpanded.Core;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Sort;

/// <summary>
/// Optional console trace of what Sort Storage bots decide (which item they move where, and what they give up on),
/// switched with the cheat-only <c>bloat_crewexpanded_sorttrace</c> command. Off by default.
/// </summary>
public static class SortTrace
{
    public static bool Enabled { get; set; }

    public static void Log(Character character, string message)
    {
        if (!Enabled) { return; }
        // The id lets scenarios tell bots apart (names are random).
        Services.DebugConsole.NewMessage($"[Sort] {character.Name} ({character.ID}): {message}", Color.LightSkyBlue);
    }
}
