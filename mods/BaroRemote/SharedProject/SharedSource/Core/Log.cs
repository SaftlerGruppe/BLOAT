using Microsoft.Xna.Framework;

namespace BaroRemote.Core;

/// <summary>
/// Console output of the plugin itself. The game's console service puts the plugin prefix
/// (<c>[BaroRemote] [BaroRemoteServer]</c> or <c>[BaroRemoteClient]</c>) in front of every line.
/// Safe to call from any thread: the game's console queues messages.
/// </summary>
public static class Log
{
    /// <summary>Mod version, reported to MCP clients. Keep in step with modversion in filelist.xml.</summary>
    public const string ModVersion = "0.1.0";

    public static void Info(string message, Color? color = null) => Services.DebugConsole.NewMessage(message, color);

    public static void Warning(string message) => Services.DebugConsole.AddWarning(message);

    public static void Error(string message, Exception? e = null) => Services.DebugConsole.ThrowError(message, e);
}
