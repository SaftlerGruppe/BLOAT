using CrewExpanded.Core;
using CrewExpanded.Orders.Gunnery;

namespace CrewExpanded.Orders.Helm;

/// <summary>
/// Cheat-only console commands for testing the additions to Operate Weapons and Steer (automated scenarios in tests/).
/// Registered through <see cref="DebugCommands"/>.
/// </summary>
public static class CrewDutyDebugCommands
{
    private const string GunnersCommand = "bloat_crewexpanded_gunners";
    private const string DockingCommand = "bloat_crewexpanded_docking";

    public static void Register()
    {
        DebugCommands.Register(GunnersCommand,
            $"{GunnersCommand}: Lists the bots on Operate Weapons the mod watches: the turret each is at and the one it was ordered to. For testing.",
            static (args, reply) => Print(TurretSwitching.Describe(), reply));
        DebugCommands.Register(DockingCommand,
            $"{DockingCommand}: Lists the docking approaches under way: the bot, the phase and how far the ports are apart. For testing.",
            static (args, reply) => Print(DockingPilot.Describe(), reply));
    }

    private static void Print(IEnumerable<string> lines, Action<string> reply)
    {
        foreach (string line in lines.ToList()) { reply(line); }
    }
}
