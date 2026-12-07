using System.Text.Json.Nodes;
using BaroRemote.Testing;

namespace BaroRemote.Tools;

public static class LogTools
{
    public static ToolDef[] Create() =>
    [
        ToolDef.Sync(
            "logs_tail",
            "Returns captured debug console output: errors, exceptions with stack traces, content-loading warnings, " +
            "command output, including what was logged before this server started (mod load failures). " +
            "Without since_cursor it returns the newest entries; with since_cursor it returns entries from that cursor " +
            "on, oldest first. Pass the returned next_cursor to the next call to read only what is new. " +
            "Use min_level=error after loading or reloading a mod, and after a test step, to see what broke. " +
            "Levels: error = the game flagged the line as an error (exceptions, ThrowError); warning = \"WARNING:\" lines and " +
            "lines printed in red, orange or yellow without that flag (those in red carry red=true); info = the rest.",
            """
            {"type":"object","properties":{
              "since_cursor":{"type":"integer","minimum":0,"description":"Return entries with this cursor or a later one. Omit for the newest entries."},
              "min_level":{"type":"string","enum":["info","warning","error"],"default":"info","description":"Lowest level to return."},
              "contains":{"type":"string","description":"Only entries whose text contains this (case-insensitive), for example a mod name."},
              "limit":{"type":"integer","minimum":1,"maximum":500,"default":100}
            },"additionalProperties":false}
            """,
            LogsTail),

        ToolDef.Sync(
            "events_poll",
            "Returns game events recorded since a cursor, oldest first: " + string.Join(", ", GameEvents.Types) + ". " +
            "Each event has a type, the simulated time, the round time and data (character events: id, species, name, " +
            "team, job; deaths also cause and affliction). Pass next_cursor to the next call. " +
            "Use it to check that something happened during a test step, instead of polling world state.",
            """
            {"type":"object","properties":{
              "since_cursor":{"type":"integer","minimum":0,"default":0,"description":"Return events with this cursor or a later one."},
              "types":{"type":"array","items":{"type":"string"},"description":"Only these event types."},
              "limit":{"type":"integer","minimum":1,"maximum":500,"default":100}
            },"additionalProperties":false}
            """,
            EventsPoll),
    ];

    private static JsonObject LogsTail(JsonObject args)
    {
        LogLevel minLevel = LogCapture.ParseLevel(Args.Str(args, "min_level"));
        string? contains = Args.Str(args, "contains");
        int limit = Math.Clamp(Args.Int(args, "limit", 100), 1, 500);

        List<LogEntry> entries;
        long oldest = 0;
        bool more = false;
        if (Args.Has(args, "since_cursor"))
        {
            entries = LogCapture.Read((long)Args.Num(args, "since_cursor")!.Value, minLevel, contains, limit, out oldest, out more);
        }
        else
        {
            entries = LogCapture.ReadLast(minLevel, contains, limit);
        }

        var list = new JsonArray();
        foreach (LogEntry entry in entries) { list.Add(LogCapture.ToJson(entry)); }

        var result = new JsonObject
        {
            ["entries"] = list,
            ["next_cursor"] = more ? entries[^1].Cursor + 1 : LogCapture.NextCursor,
            ["more"] = more,
        };
        if (Args.Has(args, "since_cursor") && oldest > (long)Args.Num(args, "since_cursor")!.Value && oldest > 1)
        {
            result["note"] = $"Entries before cursor {oldest} were dropped from the buffer.";
        }
        return result;
    }

    private static JsonObject EventsPoll(JsonObject args)
    {
        long since = (long)(Args.Num(args, "since_cursor") ?? 0);
        int limit = Math.Clamp(Args.Int(args, "limit", 100), 1, 500);
        HashSet<string>? types = Args.Arr(args, "types")?.Select(n => n?.ToString() ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);

        var list = new JsonArray();
        long next = GameEvents.NextCursor;
        bool more = false;
        foreach (GameEvent e in GameEvents.Since(since))
        {
            if (types != null && !types.Contains(e.Type)) { continue; }
            if (list.Count >= limit)
            {
                more = true;
                next = e.Cursor;
                break;
            }
            list.Add(GameEvents.ToJson(e));
        }

        var result = new JsonObject { ["events"] = list, ["next_cursor"] = next, ["more"] = more };
        if (GameEvents.OldestCursor > since && GameEvents.OldestCursor > 1)
        {
            result["note"] = $"Events before cursor {GameEvents.OldestCursor} were dropped from the buffer.";
        }
        return result;
    }
}
