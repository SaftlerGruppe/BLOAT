using System.Text.Json.Nodes;
using Barotrauma;
using Microsoft.Xna.Framework;

namespace BaroRemote.Testing;

public enum LogLevel
{
    Info = 0,
    Warning = 1,
    Error = 2,
}

public readonly record struct LogEntry(long Cursor, LogLevel Level, string Text, string Time, bool IsCommand);

/// <summary>
/// A ring buffer of everything written to the game's debug console: errors, exceptions,
/// content-loading warnings, command output.
/// </summary>
/// <remarks>
/// Fed by <c>DebugConsole.MessageHandler</c>, the game's own message event. Mods may write to the
/// console from any thread, so the buffer is locked. Messages written before this plugin loaded
/// are copied in once from the console's backlog, which makes load failures of mods that
/// initialize earlier visible too.
/// </remarks>
public static class LogCapture
{
    private const int Capacity = 4000;
    private const int MaxTextLength = 4000;

    private static readonly Identifier HandlerId = "bloat_baroremote_logcapture".ToIdentifier();
    private static readonly object Gate = new();
    private static readonly Queue<LogEntry> Entries = new();
    private static long nextCursor = 1;

    /// <summary>The cursor the next message will get. Entries with a cursor at or above it are "new".</summary>
    public static long NextCursor
    {
        get { lock (Gate) { return nextCursor; } }
    }

    public static void Start()
    {
        lock (Gate)
        {
            Entries.Clear();
            nextCursor = 1;
        }

        Backfill();
        DebugConsole.MessageHandler.Register(HandlerId, Add);
    }

    public static void Stop() => DebugConsole.MessageHandler.Deregister(HandlerId);

    private static void Backfill()
    {
        try
        {
            // Messages the console has already taken over, then those still waiting in its queue.
            foreach (ColoredText message in DebugConsole.Messages.ToArray()) { Add(message); }
            foreach (ColoredText message in DebugConsole.queuedMessages.ToArray()) { Add(message); }
        }
        catch (Exception)
        {
            // On the client the plugin is initialized on the loading thread while the console may
            // be changing its list. Missing the backlog is acceptable, crashing the load is not.
        }
    }

    private static void Add(ColoredText message)
    {
        string text = message.Text ?? "";
        if (text.Length > MaxTextLength) { text = text[..MaxTextLength] + " ... (truncated)"; }

        lock (Gate)
        {
            Entries.Enqueue(new LogEntry(nextCursor++, Classify(message), text, message.Time, message.IsCommand));
            while (Entries.Count > Capacity) { Entries.Dequeue(); }
        }
    }

    private static LogLevel Classify(in ColoredText message)
    {
        if (message.IsError) { return LogLevel.Error; }

        // DebugConsole.AddWarning prefixes "WARNING:", mod and package tags may come before it.
        string text = message.Text ?? "";
        int index = text.IndexOf("WARNING:", StringComparison.Ordinal);
        if (index >= 0 && index < 120) { return LogLevel.Warning; }
        if (message.Color == Color.Red) { return LogLevel.Error; }
        if (message.Color == Color.Yellow || message.Color == Color.Orange) { return LogLevel.Warning; }
        return LogLevel.Info;
    }

    /// <summary>Entries from <paramref name="sinceCursor"/> on that pass the filters, oldest first.</summary>
    public static List<LogEntry> Read(long sinceCursor, LogLevel minLevel, string? contains, int limit, out long oldestCursor, out bool more)
    {
        var result = new List<LogEntry>();
        more = false;
        lock (Gate)
        {
            oldestCursor = Entries.Count > 0 ? Entries.Peek().Cursor : nextCursor;
            foreach (LogEntry entry in Entries)
            {
                if (entry.Cursor < sinceCursor || entry.Level < minLevel) { continue; }
                if (contains != null && !entry.Text.Contains(contains, StringComparison.OrdinalIgnoreCase)) { continue; }
                if (result.Count >= limit)
                {
                    more = true;
                    break;
                }
                result.Add(entry);
            }
        }
        return result;
    }

    /// <summary>The newest entries that pass the filters, oldest first.</summary>
    public static List<LogEntry> ReadLast(LogLevel minLevel, string? contains, int limit)
    {
        List<LogEntry> all = Read(0, minLevel, contains, int.MaxValue, out _, out _);
        return all.Count > limit ? all.GetRange(all.Count - limit, limit) : all;
    }

    public static JsonObject ToJson(in LogEntry entry) => new()
    {
        ["cursor"] = entry.Cursor,
        ["level"] = entry.Level.ToString().ToLowerInvariant(),
        ["time"] = entry.Time,
        ["text"] = entry.Text,
    };

    public static LogLevel ParseLevel(string? text) => text?.ToLowerInvariant() switch
    {
        null or "" or "info" or "all" => LogLevel.Info,
        "warning" or "warn" => LogLevel.Warning,
        "error" => LogLevel.Error,
        _ => throw new Tools.ToolException($"Unknown log level \"{text}\". Use info, warning or error."),
    };
}
