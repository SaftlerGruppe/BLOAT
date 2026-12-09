using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BaroRemote.Tools;

/// <summary>
/// Thrown by a tool to report a failure the caller can act on.
/// It becomes a tool result with <c>isError: true</c>, never a JSON-RPC error.
/// </summary>
public sealed class ToolException(string message) : Exception(message);

/// <summary>The outcome of one tool call.</summary>
public sealed record ToolResult(JsonObject Data, bool IsError = false)
{
    public static ToolResult Error(string message) => new(new JsonObject { ["error"] = message }, IsError: true);
}

/// <summary>
/// One MCP tool.
/// </summary>
/// <param name="Run">
/// Runs on the game's main thread. The enumerator is advanced once per game update:
/// yield <c>null</c> to wait for the next update, yield a result to finish.
/// </param>
/// <param name="Mutating">Changes game state: logged, and blocked while players are connected.</param>
/// <param name="MaxSeconds">Upper bound of the real time the tool may take, used for the HTTP timeout.</param>
public sealed record ToolDef(
    string Name,
    string Description,
    JsonObject InputSchema,
    Func<JsonObject, IEnumerator<ToolResult?>> Run,
    bool Mutating = false,
    double MaxSeconds = 10)
{
    /// <summary>A tool that finishes within the update it starts in.</summary>
    public static ToolDef Sync(string name, string description, string schema, Func<JsonObject, JsonObject> run, bool mutating = false)
        => new(name, description, ParseSchema(schema), args => Once(run, args), mutating);

    public static ToolDef Async(string name, string description, string schema, Func<JsonObject, IEnumerator<ToolResult?>> run,
        bool mutating = false, double maxSeconds = 10)
        => new(name, description, ParseSchema(schema), run, mutating, maxSeconds);

    private static IEnumerator<ToolResult?> Once(Func<JsonObject, JsonObject> run, JsonObject args)
    {
        yield return new ToolResult(run(args));
    }

    private static JsonObject ParseSchema(string schema) => JsonNode.Parse(schema)!.AsObject();

    /// <summary>
    /// Refuses arguments the tool's schema does not name.
    /// </summary>
    /// <remarks>
    /// The tools read their arguments by name, so a misspelt one would simply be skipped and the
    /// call would run with the default: <c>events_poll</c> with "cursor" instead of "since_cursor"
    /// returns the first page again and again, <c>world_list</c> with a nested "filter" lists
    /// everything. Objects the schema leaves open (no "properties") are checked by their readers.
    /// </remarks>
    public void RejectUnknownArgs(JsonObject args) => RejectUnknown(Name, InputSchema, args);

    private static void RejectUnknown(string owner, JsonObject schema, JsonObject args)
    {
        if (schema["properties"] is not JsonObject known) { return; }
        foreach (KeyValuePair<string, JsonNode?> arg in args)
        {
            if (!known.TryGetPropertyValue(arg.Key, out JsonNode? argSchema))
            {
                throw new ToolException($"Unknown argument \"{arg.Key}\" for {owner}. Arguments: {Args.NameList(known.Select(p => p.Key))}.");
            }
            if (arg.Value is JsonObject nested && argSchema is JsonObject nestedSchema)
            {
                RejectUnknown($"{owner}.{arg.Key}", nestedSchema, nested);
            }
        }
    }
}

/// <summary>Reads tool arguments with error messages that name the argument.</summary>
public static class Args
{
    public static bool Has(JsonObject args, string name) => args.TryGetPropertyValue(name, out JsonNode? node) && node is not null;

    /// <summary>Names for an error message: "a, b, c", or "none".</summary>
    public static string NameList(IEnumerable<string> names) => string.Join(", ", names) is { Length: > 0 } list ? list : "none";

    public static string? Str(JsonObject args, string name)
    {
        if (!args.TryGetPropertyValue(name, out JsonNode? node) || node is null) { return null; }
        return node is JsonValue value ? ScalarToString(value) : throw new ToolException($"Argument \"{name}\" must be a string.");
    }

    public static string RequiredStr(JsonObject args, string name)
        => Str(args, name) is { Length: > 0 } s ? s : throw new ToolException($"Missing required argument \"{name}\".");

    public static double? Num(JsonObject args, string name)
    {
        if (!args.TryGetPropertyValue(name, out JsonNode? node) || node is null) { return null; }
        if (node is JsonValue value)
        {
            if (value.TryGetValue(out double d)) { return d; }
            if (value.TryGetValue(out string? s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) { return d; }

            // A value created in code from another numeric type (ushort, float ...) only converts through its text.
            if (value.GetValueKind() == System.Text.Json.JsonValueKind.Number
                && double.TryParse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) { return d; }
        }
        throw new ToolException($"Argument \"{name}\" must be a number.");
    }

    public static int Int(JsonObject args, string name, int fallback) => Num(args, name) is { } d ? (int)d : fallback;

    public static bool? Bool(JsonObject args, string name)
    {
        if (!args.TryGetPropertyValue(name, out JsonNode? node) || node is null) { return null; }
        if (node is JsonValue value)
        {
            if (value.TryGetValue(out bool b)) { return b; }
            if (value.TryGetValue(out string? s) && bool.TryParse(s, out b)) { return b; }
        }
        throw new ToolException($"Argument \"{name}\" must be true or false.");
    }

    public static JsonObject? Obj(JsonObject args, string name)
    {
        if (!args.TryGetPropertyValue(name, out JsonNode? node) || node is null) { return null; }
        return node as JsonObject ?? throw new ToolException($"Argument \"{name}\" must be an object.");
    }

    public static JsonArray? Arr(JsonObject args, string name)
    {
        if (!args.TryGetPropertyValue(name, out JsonNode? node) || node is null) { return null; }
        return node as JsonArray ?? throw new ToolException($"Argument \"{name}\" must be an array.");
    }

    /// <summary>Text form of a JSON scalar, using the invariant culture the game's XML parsers expect.</summary>
    public static string ScalarToString(JsonValue value)
    {
        if (value.TryGetValue(out string? s)) { return s; }
        if (value.TryGetValue(out bool b)) { return b ? "true" : "false"; }
        if (value.TryGetValue(out double d)) { return d.ToString("R", CultureInfo.InvariantCulture); }
        return value.ToJsonString();
    }
}

public static class JsonUtil
{
    /// <summary>Compact output that keeps quotes and non-ASCII text readable instead of \u-escaping them.</summary>
    public static readonly JsonSerializerOptions Compact = new()
    {
        WriteIndented = false,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
    };

    /// <summary>Rounds for output: full float precision only adds noise to what an agent reads.</summary>
    public static double R(double value, int digits = 2)
        => double.IsFinite(value) ? Math.Round(value, digits) : 0;

    public static JsonObject Vec(Microsoft.Xna.Framework.Vector2 v) => new() { ["x"] = R(v.X, 1), ["y"] = R(v.Y, 1) };
}
