using Barotrauma;
using Barotrauma.Items.Components;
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
    private const string GunnerSwitchCommand = "bloat_crewexpanded_gunnerswitch";

    public static void Register()
    {
        DebugCommands.Register(GunnersCommand,
            $"{GunnersCommand}: Lists the bots on Operate Weapons the mod watches: the turret each is at and the one it was ordered to. For testing.",
            static (args, reply) => Print(TurretSwitching.Describe(), reply));
        DebugCommands.Register(DockingCommand,
            $"{DockingCommand}: Lists the docking approaches under way: the bot, the phase and how far the ports are apart. For testing.",
            static (args, reply) => Print(DockingPilot.Describe(), reply));
        DebugCommands.Register(GunnerSwitchCommand,
            $"{GunnerSwitchCommand} [character id] [turret item id]: Makes a bot on Operate Weapons change to the turret as "
            + "if that turret had something in reach. For testing what follows a change where no creature is active "
            + "(a server without players).",
            GunnerSwitch);
    }

    private static void GunnerSwitch(string[] args, Action<string> reply)
    {
        Character? character = args.Length > 0 && ushort.TryParse(args[0], out ushort characterId) ? Entity.FindEntityByID(characterId) as Character : null;
        Turret? turret = args.Length > 1 && ushort.TryParse(args[1], out ushort itemId) ? (Entity.FindEntityByID(itemId) as Item)?.GetComponent<Turret>() : null;
        if (character == null || turret == null)
        {
            reply($"Usage: {GunnerSwitchCommand} [character id] [turret item id]; character or turret not found.");
            return;
        }
        reply(TurretSwitching.ForceSwitch(character, turret));
    }

    private static void Print(IEnumerable<string> lines, Action<string> reply)
    {
        foreach (string line in lines.ToList()) { reply(line); }
    }
}
