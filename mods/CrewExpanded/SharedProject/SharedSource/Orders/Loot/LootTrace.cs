using Barotrauma;
using CrewExpanded.Core;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Loot;

/// <summary>
/// Optional console trace of what looting bots do (items picked, taken, stored, skipped), switched with the cheat-only
/// <c>bloat_crewexpanded_loottrace</c> command. Off by default; only logs on changes, never every update.
/// </summary>
public static class LootTrace
{
    public static bool Enabled { get; set; }

    public static void Log(Character character, string message)
    {
        if (!Enabled) { return; }
        Services.DebugConsole.NewMessage($"[Loot] {character.Name} ({character.ID}): {message}", Color.Khaki);
    }
}
