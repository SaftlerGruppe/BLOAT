using System.Text.Json;
using System.Text.Json.Nodes;
using BaroRemote.Core;
using BaroRemote.Tools;

namespace BaroRemote.Http;

/// <summary>
/// The JSON-RPC 2.0 side of the server: the minimal subset of the Model Context Protocol
/// (lifecycle, ping, tools) written by hand on System.Text.Json.
/// </summary>
/// <remarks>
/// Runs on HTTP threads. It answers protocol methods itself and only hands <c>tools/call</c>
/// to the main thread. Tool failures are results with <c>isError</c>; JSON-RPC errors are
/// reserved for protocol problems.
/// </remarks>
public static class McpHandler
{
    /// <summary>Protocol revisions this server speaks, newest first.</summary>
    /// <summary>
    /// The stateless revision: no handshake, every request names its version in <c>_meta</c>,
    /// and <c>server/discover</c> replaces <c>initialize</c>.
    /// </summary>
    public const string ModernProtocolVersion = "2026-07-28";

    /// <summary>Handshake revisions (initialize) this server speaks, newest first.</summary>
    public static readonly string[] SupportedProtocolVersions = ["2025-11-25", "2025-06-18", "2025-03-26"];

    private const string MetaProtocolVersion = "io.modelcontextprotocol/protocolVersion";
    private const string MetaClientInfo = "io.modelcontextprotocol/clientInfo";
    private const string MetaClientCapabilities = "io.modelcontextprotocol/clientCapabilities";
    private const string MetaServerInfo = "io.modelcontextprotocol/serverInfo";

    /// <summary>The MCP headers of a Streamable HTTP request. Null values mean "not sent".</summary>
    public readonly record struct RequestHeaders(string? ProtocolVersion, string? Method, string? Name);

    /// <summary>What to send back: a body (null for an accepted notification) and the HTTP status.</summary>
    public readonly record struct Reply(JsonObject? Body, int Status, bool Modern);

    public const string ServerName = "baroremote";

    /// <summary>The last client that sent initialize and the protocol revision agreed on. Shown in /health.</summary>
    public static volatile string? LastClient;

    /// <summary>How long a call may wait for the main thread to pick it up before "game not ready" is reported.</summary>
    private const double StartTimeoutSeconds = 5.0;

    /// <summary>How long a call waits for a main thread that announced blocking work, e.g. loading a round.</summary>
    private const double BusyWaitSeconds = 45.0;

    /// <summary>Largest tool result sent back. Lists are paginated, this is the last line of defence.</summary>
    private const int MaxResultChars = 120_000;

    private const int ParseError = -32700;
    private const int InvalidRequest = -32600;
    private const int MethodNotFound = -32601;
    private const int InvalidParams = -32602;
    private const int HeaderMismatch = -32020;
    private const int UnsupportedProtocolVersion = -32022;

    /// <summary>
    /// Handles one request body.
    /// </summary>
    /// <param name="headers">
    /// The MCP headers of a request to <c>/mcp</c>, which revision 2026-07-28 requires and which are
    /// checked against the body. Null for <c>/rpc</c>, the plain endpoint for scripts: no header rules there.
    /// </param>
    /// <remarks>
    /// Both protocol eras are served on the same endpoint, as the specification allows. A request
    /// that carries the per-request protocol version (in <c>_meta</c>, or 2026-07-28 in the header)
    /// is handled by the stateless rules of 2026-07-28; anything else by the handshake rules.
    /// </remarks>
    public static async Task<Reply> HandleAsync(string body, RequestHeaders? headers)
    {
        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(body);
        }
        catch (JsonException e)
        {
            return new Reply(ErrorResponse(null, ParseError, "Parse error: " + e.Message), 400, false);
        }

        if (parsed is JsonArray)
        {
            return new Reply(ErrorResponse(null, InvalidRequest, "JSON-RPC batches are not supported. Send one request per POST."), 400, false);
        }
        if (parsed is not JsonObject request || request["method"] is not JsonValue methodValue || !methodValue.TryGetValue(out string? method))
        {
            return new Reply(ErrorResponse(null, InvalidRequest, "Invalid request: expected a JSON-RPC 2.0 object with a method."), 400, false);
        }

        bool isNotification = !request.ContainsKey("id");
        JsonNode? id = request["id"]?.DeepClone();
        JsonObject parameters = request["params"] as JsonObject ?? [];

        if (isNotification)
        {
            // notifications/initialized, notifications/cancelled and so on: nothing to do, the server is stateless.
            return new Reply(null, 202, false);
        }

        JsonObject? meta = parameters["_meta"] as JsonObject;
        bool modern = meta?.ContainsKey(MetaProtocolVersion) == true || headers?.ProtocolVersion == ModernProtocolVersion;

        try
        {
            return modern
                ? await HandleModernAsync(id, method, parameters, meta, headers)
                : new Reply(await HandleLegacyAsync(id, method, parameters), 200, false);
        }
        catch (Exception e)
        {
            return new Reply(ErrorResponse(id, -32603, "Internal error: " + e.Message), modern ? 500 : 200, modern);
        }
    }

    // --- Handshake revisions (2025-11-25 and earlier) -------------------------------------------

    private static async Task<JsonObject> HandleLegacyAsync(JsonNode? id, string method, JsonObject parameters)
    {
        switch (method)
        {
            case "initialize":
                return ResultResponse(id, Initialize(parameters));
            case "ping":
                return ResultResponse(id, []);
            case "tools/list":
                return ResultResponse(id, ListTools());
            case "tools/call":
                return await CallToolAsync(id, parameters);
            default:
                return ErrorResponse(id, MethodNotFound, $"Method not found: {method}");
        }
    }

    // --- Stateless revision (2026-07-28) --------------------------------------------------------

    private static async Task<Reply> HandleModernAsync(JsonNode? id, string method, JsonObject parameters, JsonObject? meta, RequestHeaders? headers)
    {
        static Reply Bad(JsonNode? id, int code, string message, JsonNode? data = null) => new(ErrorResponse(id, code, message, data), 400, true);

        if (meta?[MetaProtocolVersion] is not JsonValue versionValue || !versionValue.TryGetValue(out string? version))
        {
            return Bad(id, InvalidParams, $"Invalid params: params._meta[\"{MetaProtocolVersion}\"] is required.");
        }

        if (headers is { } h)
        {
            if (h.ProtocolVersion == null) { return Bad(id, HeaderMismatch, "Header mismatch: the MCP-Protocol-Version header is missing."); }
            if (h.ProtocolVersion != version)
            {
                return Bad(id, HeaderMismatch, $"Header mismatch: MCP-Protocol-Version header value '{h.ProtocolVersion}' does not match body value '{version}'");
            }
        }

        // Before the other checks: a client of another revision needs the list of versions, nothing else.
        if (version != ModernProtocolVersion)
        {
            var supported = new JsonArray(ModernProtocolVersion);
            foreach (string legacy in SupportedProtocolVersions) { supported.Add(legacy); }
            return Bad(id, UnsupportedProtocolVersion, "Unsupported protocol version", new JsonObject { ["supported"] = supported, ["requested"] = version });
        }

        if (headers is { } h2)
        {
            if (h2.Method == null) { return Bad(id, HeaderMismatch, "Header mismatch: the Mcp-Method header is missing."); }
            if (h2.Method != method)
            {
                return Bad(id, HeaderMismatch, $"Header mismatch: Mcp-Method header value '{h2.Method}' does not match body value '{method}'");
            }
            if (method == "tools/call")
            {
                string bodyName = parameters["name"] is JsonValue n && n.TryGetValue(out string? text) ? text : "";
                if (h2.Name == null) { return Bad(id, HeaderMismatch, "Header mismatch: the Mcp-Name header is missing."); }
                if (DecodeHeaderValue(h2.Name) != bodyName)
                {
                    return Bad(id, HeaderMismatch, $"Header mismatch: Mcp-Name header value '{h2.Name}' does not match body value '{bodyName}'");
                }
            }
        }

        if (meta[MetaClientCapabilities] is not JsonObject)
        {
            return Bad(id, InvalidParams, $"Invalid params: params._meta[\"{MetaClientCapabilities}\"] is required.");
        }

        if (meta[MetaClientInfo] is JsonObject client)
        {
            LastClient = $"{client["name"]} {client["version"]}, protocol {ModernProtocolVersion}";
        }

        JsonObject reply;
        switch (method)
        {
            case "server/discover":
                reply = ResultResponse(id, Discover());
                break;
            case "tools/list":
                JsonObject list = ListTools();
                // The tool list is the same for every caller and only changes when the plugin is reloaded.
                list["ttlMs"] = 60_000;
                list["cacheScope"] = "public";
                reply = ResultResponse(id, list);
                break;
            case "tools/call":
                reply = await CallToolAsync(id, parameters);
                break;
            default:
                // initialize and ping are not part of this revision.
                return new Reply(ErrorResponse(id, MethodNotFound, $"Method not found: {method}"), 400, true);
        }

        if (reply["result"] is JsonObject result)
        {
            result["resultType"] = "complete";
            (result["_meta"] as JsonObject ?? (JsonObject)(result["_meta"] = new JsonObject()))[MetaServerInfo] = ServerInfo();
            return new Reply(reply, 200, true);
        }
        return new Reply(reply, 400, true);
    }

    private static JsonObject Discover()
    {
        var supported = new JsonArray(ModernProtocolVersion);
        foreach (string legacy in SupportedProtocolVersions) { supported.Add(legacy); }
        return new JsonObject
        {
            ["supportedVersions"] = supported,
            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
            ["instructions"] = Instructions.Text,
            ["ttlMs"] = 60_000,
            ["cacheScope"] = "public",
        };
    }

    private static JsonObject ServerInfo() => new()
    {
        ["name"] = ServerName,
        ["title"] = "BaroRemote (Barotrauma)",
        ["version"] = Log.ModVersion,
    };

    /// <summary>Header values that are not plain ASCII arrive as <c>=?base64?...?=</c>.</summary>
    private static string DecodeHeaderValue(string value)
    {
        const string prefix = "=?base64?";
        const string suffix = "?=";
        if (!value.StartsWith(prefix, StringComparison.Ordinal) || !value.EndsWith(suffix, StringComparison.Ordinal) || value.Length < prefix.Length + suffix.Length)
        {
            return value;
        }
        try
        {
            return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(value[prefix.Length..^suffix.Length]));
        }
        catch (FormatException)
        {
            return value;
        }
    }

    private static JsonObject Initialize(JsonObject parameters)
    {
        string? requested = parameters["protocolVersion"] is JsonValue v && v.TryGetValue(out string? s) ? s : null;

        // Version negotiation: echo the client's version if we speak it, otherwise offer our newest.
        string version = requested != null && SupportedProtocolVersions.Contains(requested)
            ? requested
            : SupportedProtocolVersions[0];
        LastClient = $"{(parameters["clientInfo"] as JsonObject)?["name"]} {(parameters["clientInfo"] as JsonObject)?["version"]}, protocol {requested ?? "?"} -> {version}";

        return new JsonObject
        {
            ["protocolVersion"] = version,
            ["capabilities"] = new JsonObject
            {
                ["tools"] = new JsonObject { ["listChanged"] = false },
            },
            ["serverInfo"] = ServerInfo(),
            ["instructions"] = Instructions.Text,
        };
    }

    private static JsonObject ListTools()
    {
        var tools = new JsonArray();
        foreach (ToolDef tool in ToolRegistry.All)
        {
            tools.Add(new JsonObject
            {
                ["name"] = tool.Name,
                ["description"] = tool.Description,
                ["inputSchema"] = tool.InputSchema.DeepClone(),
                ["annotations"] = new JsonObject
                {
                    ["readOnlyHint"] = !tool.Mutating,
                    ["openWorldHint"] = false,
                },
            });
        }
        return new JsonObject { ["tools"] = tools };
    }

    private static async Task<JsonObject> CallToolAsync(JsonNode? id, JsonObject parameters)
    {
        if (parameters["name"] is not JsonValue nameValue || !nameValue.TryGetValue(out string? name))
        {
            return ErrorResponse(id, InvalidParams, "tools/call needs a tool name.");
        }
        if (ToolRegistry.Find(name) is not { } tool)
        {
            return ErrorResponse(id, InvalidParams, $"Unknown tool: {name}");
        }
        JsonObject args = parameters["arguments"]?.DeepClone() as JsonObject ?? [];

        ToolResult result = await RunOnMainThreadAsync(tool, args);
        return ResultResponse(id, ToCallResult(result));
    }

    /// <summary>Runs a tool on the game's main thread and waits for it without blocking that thread.</summary>
    public static async Task<ToolResult> RunOnMainThreadAsync(ToolDef tool, JsonObject args)
    {
        // game_state is the tool to call when nothing else works, so answer it from the snapshot
        // the main thread publishes whenever the main thread itself is not answering.
        var job = new MainThread.Job(tool, args);
        MainThread.Enqueue(job);

        Task finished = await Task.WhenAny(job.Completion.Task, Task.Delay(TimeSpan.FromSeconds(StartTimeoutSeconds)));

        // The main thread said it would be away for a while (a singleplayer round is loading): the call
        // stays queued. game_state is answered from the snapshot as before, so there is always a way to ask.
        double waited = StartTimeoutSeconds;
        while (finished != job.Completion.Task && !job.Started && MainThread.BusyWith != null
               && tool.Name != "game_state" && waited < BusyWaitSeconds)
        {
            finished = await Task.WhenAny(job.Completion.Task, Task.Delay(TimeSpan.FromSeconds(0.25)));
            waited += 0.25;
        }

        if (finished != job.Completion.Task && !job.Started)
        {
            job.Abandoned = true;
            return tool.Name == "game_state" ? SnapshotState() : ToolResult.Error("game not ready: " + DescribeStall());
        }

        finished = await Task.WhenAny(job.Completion.Task, Task.Delay(TimeSpan.FromSeconds(tool.MaxSeconds + 10)));
        if (finished != job.Completion.Task)
        {
            job.Abandoned = true;
            return ToolResult.Error($"{tool.Name} did not finish within {tool.MaxSeconds + 10:0} s and was abandoned. {DescribeStall()}");
        }
        return await job.Completion.Task;
    }

    /// <summary>The last state the main thread published, for when the main thread is busy.</summary>
    public static ToolResult SnapshotState()
    {
        JsonObject state;
        try
        {
            state = MainThread.StateSnapshot is { Length: > 0 } text ? JsonNode.Parse(text)!.AsObject() : [];
        }
        catch (JsonException)
        {
            state = [];
        }
        state["target"] ??= GameState.Target;
        state["ready"] = false;
        state["not_ready_reason"] = DescribeStall();
        return new ToolResult(state);
    }

    public static string DescribeStall()
    {
        if (!MainThread.HasTicked)
        {
            return "the game loop has not started yet (still loading content, or blocked by a prompt such as the code-mod approval dialog)";
        }
        double seconds = MainThread.SecondsSinceLastUpdate;
        if (MainThread.BusyWith is { } busy)
        {
            return $"{busy} (the game loop has not updated for {seconds:0.0} s); call again in a few seconds";
        }
        return seconds > 1.0
            ? $"the game loop has not updated for {seconds:0.0} s (loading a round, generating a level, or frozen)"
            : "the main thread is busy";
    }

    private static JsonObject ToCallResult(ToolResult result)
    {
        string text = result.Data.ToJsonString(JsonUtil.Compact);
        if (text.Length > MaxResultChars)
        {
            var tooLarge = new JsonObject
            {
                ["error"] = $"The result is too large ({text.Length} characters, limit {MaxResultChars}). Narrow the filters or lower the limit.",
            };
            return new JsonObject
            {
                ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = tooLarge.ToJsonString(JsonUtil.Compact) }),
                ["structuredContent"] = tooLarge,
                ["isError"] = true,
            };
        }

        return new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
            ["structuredContent"] = result.Data.DeepClone(),
            ["isError"] = result.IsError,
        };
    }

    private static JsonObject ResultResponse(JsonNode? id, JsonObject result)
        => new() { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };

    public static JsonObject ErrorResponse(JsonNode? id, int code, string message, JsonNode? data = null)
    {
        var error = new JsonObject { ["code"] = code, ["message"] = message };
        if (data != null) { error["data"] = data; }
        return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = error };
    }
}
