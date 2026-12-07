using Barotrauma;
using Barotrauma.Plugins;
#if SERVER
using Barotrauma.Networking;
#endif

namespace CrewExpanded.Core;

/// <summary>
/// Registers the mod's cheat-only test commands. They need "enablecheats" in singleplayer; in multiplayer they run on
/// the server and need console permissions. The game removes them when the plugin unloads.
/// </summary>
public static class DebugCommands
{
    /// <summary>
    /// Registers a command that runs where the bots' AI runs: locally in singleplayer, on the server in
    /// multiplayer (clients relay it there), replying to whoever typed it.
    /// </summary>
    public static void Register(string name, string help, Action<string[], Action<string>> run,
        Func<string[][]>? getValidArgs = null)
    {
        Action<string> replyLocal = static message => Services.DebugConsole.NewMessage(message);
#if SERVER
        Services.DebugConsole.RegisterCommand(name, help, CommandFlags.IsCheat,
            onCommandExecuted: args => run(args, replyLocal),
            onCommandExecutedByClient: (client, _, args) => run(args, message => GameMain.Server?.SendConsoleMessage(message, client)),
            getValidArgs: getValidArgs);
#else
        Services.DebugConsole.RegisterCommand(name, help, CommandFlags.IsCheat,
            onCommandExecuted: args => run(args, replyLocal),
            getValidArgs: getValidArgs);
#endif
    }
}
