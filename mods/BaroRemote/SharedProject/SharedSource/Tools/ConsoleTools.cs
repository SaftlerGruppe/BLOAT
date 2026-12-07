using System.Text.Json.Nodes;
using Barotrauma;
using BaroRemote.Testing;
using Microsoft.Xna.Framework;

namespace BaroRemote.Tools;

public static class ConsoleTools
{
    private const int MaxLines = 200;
    private static readonly Identifier CaptureId = "bloat_baroremote_console_exec".ToIdentifier();

    public static ToolDef[] Create() =>
    [
        ToolDef.Sync(
            "console_exec",
            "Runs a debug console command exactly as if it was typed into the game's console (F3) and returns what the " +
            "command printed. Works for vanilla commands and for commands registered by mods. Use \"help\" to list " +
            "commands. Cheat commands (spawning, killing, teleporting ...) need \"enablecheats\" first; on a client this disables " +
            "Steam achievements for the session. Output that a command prints later, from a coroutine, is not included: read it with logs_tail. " +
            "Each output line has a level: error (the game flagged it as an error), warning (printed in red, e.g. \"Failed to ...\") or info. " +
            "An unknown command fails the call. " +
            "A command that asks a question takes the next console_exec call as its answer.",
            """{"type":"object","properties":{"command":{"type":"string","description":"The command line, e.g. \"spawnitem oxygentank cursor\" or \"teleportsub start\"."}},"required":["command"],"additionalProperties":false}""",
            Exec, mutating: true),
    ];

    /// <remarks>
    /// The plugin API (IDebugConsole) can register commands but not run them, so this calls the
    /// game's internal <c>DebugConsole.ExecuteCommand</c>, which the publicized reference assemblies
    /// expose. The output is collected through the console's own message event while the command runs.
    /// </remarks>
    private static JsonObject Exec(JsonObject args)
    {
        string command = Args.RequiredStr(args, "command");

        var lines = new List<ColoredText>();
        DebugConsole.MessageHandler.Register(CaptureId, message =>
        {
            lock (lines) { lines.Add(message); }
        });
        try
        {
            DebugConsole.ExecuteCommand(command);
        }
        finally
        {
            DebugConsole.MessageHandler.Deregister(CaptureId);
        }

        var output = new JsonArray();
        int errors = 0, warnings = 0;
        string? notFound = null;
        lock (lines)
        {
            foreach (ColoredText line in lines)
            {
                if (line.IsCommand) { continue; }    // the echo of the command itself
                bool red = !line.IsError && line.Color == Color.Red;
                if (line.IsError) { errors++; }
                if (red) { warnings++; }

                // DebugConsole.ExecuteCommand reports an unknown command as: Command "name" not found.
                if (line.IsError && line.Text.Contains("Command \"", StringComparison.Ordinal) && line.Text.Contains("\" not found.", StringComparison.Ordinal))
                {
                    notFound = line.Text;
                }
                if (output.Count < MaxLines)
                {
                    output.Add(new JsonObject { ["level"] = line.IsError ? "error" : red ? "warning" : "info", ["text"] = line.Text });
                }
            }
        }

        if (notFound != null)
        {
            throw new ToolException(notFound.Trim() + " Use the command \"help\" to list commands; a mod's command exists only while the mod is loaded.");
        }

        return new JsonObject
        {
            ["command"] = command,
            ["output"] = output,
            ["errors"] = errors,
            ["warnings"] = warnings,
            ["logs_cursor"] = LogCapture.NextCursor,
        };
    }
}
