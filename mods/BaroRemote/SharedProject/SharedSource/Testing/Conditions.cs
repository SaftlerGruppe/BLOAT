using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Barotrauma;
using BaroRemote.Core;
using BaroRemote.Tools;

namespace BaroRemote.Testing;

/// <summary>The outcome of checking one condition, with what was expected and what was found.</summary>
public sealed record ConditionResult(bool Passed, string Description, string Expected, string Actual)
{
    public JsonObject ToJson() => new()
    {
        ["passed"] = Passed,
        ["description"] = Description,
        ["expected"] = Expected,
        ["actual"] = Actual,
    };
}

/// <summary>
/// The small condition language shared by <c>wait_until</c> and scenario assertions.
/// See docs/SCENARIOS.md for the format.
/// </summary>
/// <param name="Refs">Names given to entities by a scenario (<c>"ref"</c>), mapped to entity ids.</param>
/// <param name="EventCursor">Events before this cursor are ignored by <c>event</c> conditions.</param>
/// <param name="LogCursor">Log entries before this cursor are ignored by <c>log</c> conditions.</param>
public sealed class ConditionContext(Dictionary<string, int> refs, long eventCursor, long logCursor)
{
    public Dictionary<string, int> Refs { get; } = refs;
    public long EventCursor { get; } = eventCursor;
    public long LogCursor { get; } = logCursor;

    public static ConditionContext Now() => new(new Dictionary<string, int>(), GameEvents.NextCursor, LogCapture.NextCursor);
}

public static class Conditions
{
    public const string SchemaDescription =
        "A condition object, one of: " +
        "{\"property\":NAME,\"of\":TARGET,\"component\":CLASS?,\"op\":\"eq|ne|lt|le|gt|ge|contains|matches\",\"value\":V,\"tolerance\":T?,\"match\":\"first|all|any\"?} " +
        "compares a property (names as in world_get; also computed ones like Vitality, IsDead, Hull, Order, Objective, " +
        "ObjectiveType, ObjectiveIsOrder, ActiveObjectiveType, ObjectiveTypes, OrderObjectiveTypes, Affliction.<id>, Skill.<id>, Container, " +
        "ContainedCount, WaterPercentage, PositionX); " +
        "{\"exists\":TARGET,\"min\":N?,\"max\":N?,\"count\":N?} counts matching entities (default: at least 1); " +
        "{\"event\":TYPE,\"where\":{FIELD:VALUE}?,\"min\":N?,\"max\":N?} counts recorded events; " +
        "{\"log\":TEXT,\"level\":\"info|warning|error\"?,\"min\":N?,\"max\":N?} counts console lines containing TEXT; " +
        "{\"mission\":PREFAB|\"*\",\"type\":T?,\"state\":N?,\"min\":N?,\"max\":N?,\"count\":N?} counts the round's missions (with state: those at that state); " +
        "{\"round_running\":true|false}; {\"all\":[...]}, {\"any\":[...]}, {\"not\":{...}} combine conditions. " +
        "TARGET is {\"id\":N}, or a filter like world_list ({\"kind\":\"character\",\"job\":\"mechanic\"}).";

    public static ConditionResult Evaluate(JsonNode? node, ConditionContext context)
    {
        if (node is not JsonObject rawCondition)
        {
            throw new ToolException("A condition must be a JSON object. " + SchemaDescription);
        }

        // "$name" anywhere in the condition stands for the entity id a scenario stored under that name.
        JsonObject condition = ResolveRefs(rawCondition, context);

        try
        {
            if (condition.ContainsKey("all")) { return Combine(condition, "all", context); }
            if (condition.ContainsKey("any")) { return Combine(condition, "any", context); }
            if (condition.ContainsKey("not"))
            {
                ConditionResult inner = Evaluate(condition["not"], context);
                return new ConditionResult(!inner.Passed, $"not ({inner.Description})", $"not ({inner.Expected})", inner.Actual);
            }
            if (condition.ContainsKey("property")) { return Property(condition, context); }
            if (condition.ContainsKey("exists")) { return Exists(condition, context); }
            if (condition.ContainsKey("event")) { return Event(condition, context); }
            if (condition.ContainsKey("log")) { return LogLine(condition, context); }
            if (condition.ContainsKey("mission")) { return MissionCount(condition); }
            if (condition.ContainsKey("round_running"))
            {
                bool expected = Args.Bool(condition, "round_running") ?? true;
                bool actual = GameState.RoundRunning;
                return new ConditionResult(actual == expected, "round running", Text(expected), Text(actual));
            }
        }
        catch (ToolException e)
        {
            // An entity that is gone or a property that does not exist fails the condition
            // instead of aborting: while waiting, the entity may simply not exist yet.
            return new ConditionResult(false, Describe(condition), "condition can be evaluated", e.Message);
        }

        throw new ToolException("Unknown condition: " + condition.ToJsonString(JsonUtil.Compact) + ". " + SchemaDescription);
    }

    private static ConditionResult Combine(JsonObject condition, string mode, ConditionContext context)
    {
        JsonArray parts = Args.Arr(condition, mode) ?? [];
        List<ConditionResult> results = parts.Select(p => Evaluate(p, context)).ToList();
        bool passed = mode == "all" ? results.All(r => r.Passed) : results.Any(r => r.Passed);

        IEnumerable<ConditionResult> shown = mode == "all" ? results.Where(r => !r.Passed) : results;
        string actual = passed
            ? "ok"
            : string.Join("; ", shown.Select(r => $"{r.Description}: expected {r.Expected}, was {r.Actual}"));
        return new ConditionResult(passed, $"{mode} of {results.Count} conditions", mode == "all" ? "all pass" : "at least one passes", actual);
    }

    /// <summary>Resolves a target: an id, a scenario reference, or a filter.</summary>
    public static List<Entity> Resolve(JsonNode? target, ConditionContext context)
    {
        switch (target)
        {
            case JsonValue value when value.TryGetValue(out int id):
                return [Entities.Require(id)];
            case JsonValue value when value.TryGetValue(out string? name):
                return [Entities.Require(ResolveRef(name, context))];
            case JsonObject filter:
                if (Args.Str(filter, "ref") is { } refName) { return [Entities.Require(ResolveRef(refName, context))]; }
                return Entities.Select(ResolveRefs(filter, context));
            default:
                throw new ToolException("A target must be {\"id\":N}, {\"ref\":NAME} or a filter with \"kind\".");
        }
    }

    public static int ResolveRef(string name, ConditionContext context)
    {
        string key = name.TrimStart('$');
        return context.Refs.TryGetValue(key, out int id)
            ? id
            : throw new ToolException($"Unknown reference \"{name}\". Known: {string.Join(", ", context.Refs.Keys)}.");
    }

    /// <summary>
    /// Fills in scenario references. A string that is exactly <c>"$name"</c> becomes the entity id as
    /// a number; <c>${name}</c> inside a longer string is replaced by the id as text, so a console
    /// command can contain an id.
    /// </summary>
    /// <exception cref="ToolException">
    /// A <c>${name}</c> that names no reference. A whole-value <c>"$name"</c> that is unknown is left
    /// alone: such a string may be a plain value (a regular expression ending in "$", a price).
    /// </exception>
    public static JsonObject ResolveRefs(JsonObject source, ConditionContext context)
        => (JsonObject)ResolveRefsNode(source.DeepClone(), context)!;

    private static JsonNode? ResolveRefsNode(JsonNode? node, ConditionContext context)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (string key in obj.Select(p => p.Key).ToArray())
                {
                    JsonNode? child = obj[key];
                    JsonNode? resolved = ResolveRefsNode(child, context);
                    if (!ReferenceEquals(child, resolved)) { obj[key] = resolved; }
                }
                return obj;
            case JsonArray array:
                for (int i = 0; i < array.Count; i++)
                {
                    JsonNode? child = array[i];
                    JsonNode? resolved = ResolveRefsNode(child, context);
                    if (!ReferenceEquals(child, resolved)) { array[i] = resolved; }
                }
                return array;
            case JsonValue value when value.TryGetValue(out string? text):
                if (text.Length > 1 && text[0] == '$' && context.Refs.TryGetValue(text[1..], out int id))
                {
                    return JsonValue.Create(id);
                }
                return text.Contains("${", StringComparison.Ordinal) ? JsonValue.Create(Interpolate(text, context)) : node;
            default:
                return node;
        }
    }

    private static readonly Regex Placeholder = new(@"\$\{([^{}]*)\}", RegexOptions.CultureInvariant);

    private static string Interpolate(string text, ConditionContext context)
        => Placeholder.Replace(text, match =>
        {
            string name = match.Groups[1].Value.Trim();
            if (context.Refs.TryGetValue(name, out int id)) { return id.ToString(CultureInfo.InvariantCulture); }

            string known = context.Refs.Count > 0 ? string.Join(", ", context.Refs.Keys) : "none (references exist only inside a scenario)";
            throw new ToolException($"Unknown reference ${{{name}}} in \"{text}\". Known: {known}.");
        });

    private static ConditionResult Property(JsonObject condition, ConditionContext context)
    {
        string property = Args.RequiredStr(condition, "property");
        string? component = Args.Str(condition, "component");
        string op = Args.Str(condition, "op")?.ToLowerInvariant() ?? "eq";
        JsonNode? expected = condition["value"];
        double tolerance = Args.Num(condition, "tolerance") ?? 0.001;
        string match = Args.Str(condition, "match")?.ToLowerInvariant() ?? "first";
        string description = Describe(condition);
        string expectedText = $"{op} {Text(expected)}" + (condition.ContainsKey("tolerance") ? $" (±{tolerance.ToString(CultureInfo.InvariantCulture)})" : "");

        List<Entity> targets = Resolve(condition["of"], context);
        if (targets.Count == 0)
        {
            return new ConditionResult(false, description, expectedText, "no entity matches the target");
        }
        if (match == "first") { targets = [targets[0]]; }

        var actuals = new List<string>();
        int passedCount = 0;
        foreach (Entity entity in targets)
        {
            JsonNode? actual = Entities.ReadValue(entity, component, property);
            if (Compare(actual, op, expected, tolerance)) { passedCount++; }
            if (actuals.Count < 5) { actuals.Add(targets.Count > 1 ? $"#{entity.ID}={Text(actual)}" : Text(actual)); }
        }

        bool passed = match == "any" ? passedCount > 0 : passedCount == targets.Count;
        string actualText = string.Join(", ", actuals) + (targets.Count > 5 ? $", ... ({targets.Count} entities, {passedCount} pass)" : "");
        return new ConditionResult(passed, description, expectedText, actualText);
    }

    private static ConditionResult Exists(JsonObject condition, ConditionContext context)
    {
        int count;
        try
        {
            count = Resolve(condition["exists"], context).Count;
        }
        catch (ToolException) when (condition["exists"] is JsonObject target && (target.ContainsKey("id") || target.ContainsKey("ref")))
        {
            count = 0;    // a specific entity that is gone simply does not exist
        }
        return CountResult(condition, count, "entities matching " + Text(condition["exists"]));
    }

    private static ConditionResult Event(JsonObject condition, ConditionContext context)
    {
        string type = Args.RequiredStr(condition, "event");
        JsonObject? where = Args.Obj(condition, "where") is { } w ? ResolveRefs(w, context) : null;

        int count = 0;
        foreach (GameEvent e in GameEvents.Since(context.EventCursor))
        {
            if (!e.Type.Equals(type, StringComparison.OrdinalIgnoreCase)) { continue; }
            if (where != null && !where.All(pair => Compare(e.Data[pair.Key], "eq", pair.Value, 0.001))) { continue; }
            count++;
        }
        return CountResult(condition, count, $"{type} events" + (where != null ? " where " + Text(where) : ""));
    }

    private static ConditionResult LogLine(JsonObject condition, ConditionContext context)
    {
        string text = Args.RequiredStr(condition, "log");
        LogLevel level = LogCapture.ParseLevel(Args.Str(condition, "level"));
        int count = LogCapture.Read(context.LogCursor, level, text, int.MaxValue, out _, out _).Count;
        return CountResult(condition, count, $"console lines containing \"{text}\"");
    }

    private static ConditionResult MissionCount(JsonObject condition)
    {
        string prefab = Args.RequiredStr(condition, "mission");
        string? type = Args.Str(condition, "type");
        int? state = Args.Has(condition, "state") ? Args.Int(condition, "state", 0) : null;

        int count = MissionInfo.Current.Count(m =>
            (prefab == "*" || m.Prefab.Identifier == prefab)
            && (type == null || m.Prefab.Type == type)
            && (state == null || m.State == state));
        string what = "missions" + (prefab == "*" ? "" : $" {prefab}") + (type != null ? $" of type {type}" : "") + (state != null ? $" at state {state}" : "");
        return CountResult(condition, count, what);
    }

    private static ConditionResult CountResult(JsonObject condition, int count, string what)
    {
        int min = 1, max = int.MaxValue;
        if (Args.Has(condition, "count")) { min = max = Args.Int(condition, "count", 0); }
        if (Args.Has(condition, "min")) { min = Args.Int(condition, "min", 1); }
        if (Args.Has(condition, "max"))
        {
            max = Args.Int(condition, "max", int.MaxValue);
            if (!Args.Has(condition, "min") && !Args.Has(condition, "count")) { min = 0; }
        }

        string expected = min == max ? $"exactly {min}" : max == int.MaxValue ? $"at least {min}" : $"{min} to {max}";
        return new ConditionResult(count >= min && count <= max, "number of " + what, expected, count.ToString(CultureInfo.InvariantCulture));
    }

    private static bool Compare(JsonNode? actual, string op, JsonNode? expected, double tolerance)
    {
        if (TryNumber(actual, out double a) && TryNumber(expected, out double b))
        {
            return op switch
            {
                "eq" => Math.Abs(a - b) <= tolerance,
                "ne" => Math.Abs(a - b) > tolerance,
                "lt" => a < b,
                "le" => a <= b + tolerance,
                "gt" => a > b,
                "ge" => a >= b - tolerance,
                _ => throw new ToolException($"Operator \"{op}\" does not apply to numbers. Use eq, ne, lt, le, gt or ge."),
            };
        }

        string actualText = Text(actual), expectedText = Text(expected);
        return op switch
        {
            "eq" => actualText.Equals(expectedText, StringComparison.OrdinalIgnoreCase),
            "ne" => !actualText.Equals(expectedText, StringComparison.OrdinalIgnoreCase),
            "contains" => actualText.Contains(expectedText, StringComparison.OrdinalIgnoreCase),
            "matches" => Regex.IsMatch(actualText, expectedText, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200)),
            _ => throw new ToolException($"Operator \"{op}\" needs numbers on both sides, but compared \"{actualText}\" with \"{expectedText}\"."),
        };
    }

    private static bool TryNumber(JsonNode? node, out double number)
    {
        number = 0;
        if (node is not JsonValue value) { return false; }
        if (value.TryGetValue(out bool _)) { return false; }
        if (value.TryGetValue(out double d)) { number = d; return true; }
        string text = value.TryGetValue(out string? s) ? s : value.ToJsonString();
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number);
    }

    private static string Text(JsonNode? node) => node switch
    {
        null => "null",
        JsonValue value => Args.ScalarToString(value),
        _ => node.ToJsonString(JsonUtil.Compact),
    };

    private static string Text(bool value) => value ? "true" : "false";

    private static string Describe(JsonObject condition)
    {
        if (Args.Str(condition, "description") is { } custom) { return custom; }
        if (condition.ContainsKey("property"))
        {
            string component = Args.Str(condition, "component") is { } c ? c + "." : "";
            return $"{component}{Args.Str(condition, "property")} of {Text(condition["of"])}";
        }
        return condition.ToJsonString(JsonUtil.Compact);
    }
}
