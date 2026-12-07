using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using BaroRemote.Core;
using BaroRemote.Tools;

namespace BaroRemote.Http;

/// <summary>
/// The one HTTP listener of the plugin. It binds to the loopback interface only.
/// </summary>
/// <remarks>
/// Routes: <c>POST /mcp</c> (MCP Streamable HTTP, JSON responses, no SSE), <c>POST /rpc</c>
/// (the same JSON-RPC handlers for scripts) and <c>GET /health</c> (readiness for launch scripts).
/// Nothing in here touches game objects: requests are parsed on thread-pool threads and tool
/// calls are queued for the main thread.
/// </remarks>
public sealed class HttpServer : IDisposable
{
    private const int MaxBodyBytes = 4 * 1024 * 1024;

    private readonly HttpListener listener = new();
    private readonly Thread acceptThread;
    private readonly string token;
    private volatile bool stopping;

    public int Port { get; }

    public string McpUrl => $"http://127.0.0.1:{Port}/mcp";
    public string RpcUrl => $"http://127.0.0.1:{Port}/rpc";
    public string HealthUrl => $"http://127.0.0.1:{Port}/health";

    /// <exception cref="HttpListenerException">The port is taken.</exception>
    public HttpServer(int port, string token)
    {
        Port = port;
        this.token = token;

        // Loopback names only. Never a wildcard host: the server must not be reachable from the network.
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Prefixes.Add($"http://localhost:{port}/");
        listener.Start();

        acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "BaroRemote HTTP" };
        acceptThread.Start();
    }

    private void AcceptLoop()
    {
        while (!stopping)
        {
            HttpListenerContext context;
            try
            {
                context = listener.GetContext();
            }
            catch (Exception) when (stopping)
            {
                return;
            }
            catch (HttpListenerException)
            {
                continue;
            }
            catch (Exception)
            {
                return;
            }

            // One task per request, so a long wait_until does not hold up /health.
            _ = Task.Run(() => HandleAsync(context));
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        HttpListenerRequest request = context.Request;
        HttpListenerResponse response = context.Response;
        try
        {
            // A browser page on another site could otherwise reach the server through DNS rebinding.
            if (request.Headers["Origin"] is { Length: > 0 } origin && !IsLocalOrigin(origin))
            {
                await WriteTextAsync(response, 403, "Forbidden: requests from this Origin are not accepted.");
                return;
            }

            string path = request.Url?.AbsolutePath.TrimEnd('/') ?? "";
            switch (path)
            {
                case "/health":
                    if (request.HttpMethod != "GET") { await WriteMethodNotAllowedAsync(response, "GET"); return; }
                    await WriteJsonAsync(response, 200, Health());
                    return;

                case "/mcp":
                case "/rpc":
                    if (request.HttpMethod != "POST")
                    {
                        // GET would open an SSE stream, which this server does not offer.
                        await WriteMethodNotAllowedAsync(response, "POST");
                        return;
                    }
                    if (!IsAuthorized(request))
                    {
                        response.AddHeader("WWW-Authenticate", "Bearer");
                        await WriteTextAsync(response, 401, "Unauthorized: this server requires the bearer token from BaroRemoteSettings.xml.");
                        return;
                    }
                    await HandleRpcAsync(request, response, isMcpEndpoint: path == "/mcp");
                    return;

                default:
                    await WriteTextAsync(response, 404, "Not found. Endpoints: POST /mcp, POST /rpc, GET /health.");
                    return;
            }
        }
        catch (Exception)
        {
            // The client went away or the listener is shutting down. Nothing useful to do.
        }
        finally
        {
            try { response.Close(); } catch (Exception) { /* already closed */ }
        }
    }

    private static async Task HandleRpcAsync(HttpListenerRequest request, HttpListenerResponse response, bool isMcpEndpoint)
    {
        if (request.ContentLength64 > MaxBodyBytes)
        {
            await WriteTextAsync(response, 413, "Request body too large.");
            return;
        }

        string body;
        using (var reader = new StreamReader(request.InputStream, Encoding.UTF8))
        {
            char[] buffer = new char[MaxBodyBytes + 1];
            int read = await reader.ReadBlockAsync(buffer, 0, buffer.Length);
            if (read > MaxBodyBytes)
            {
                await WriteTextAsync(response, 413, "Request body too large.");
                return;
            }
            body = new string(buffer, 0, read);
        }

        // /mcp follows the Streamable HTTP rules, including the MCP request headers of revision
        // 2026-07-28. /rpc is the plain endpoint for scripts and has no header rules.
        McpHandler.RequestHeaders? headers = isMcpEndpoint
            ? new McpHandler.RequestHeaders(
                NullIfEmpty(request.Headers["MCP-Protocol-Version"]),
                NullIfEmpty(request.Headers["Mcp-Method"]),
                NullIfEmpty(request.Headers["Mcp-Name"]))
            : null;

        McpHandler.Reply reply = await McpHandler.HandleAsync(body, headers);

        // The server keeps no session. A client of a handshake revision that sends a session id
        // gets it back; revision 2026-07-28 has no sessions and the header is ignored.
        if (!reply.Modern && request.Headers["Mcp-Session-Id"] is { Length: > 0 } sessionId)
        {
            response.AddHeader("Mcp-Session-Id", sessionId);
        }

        if (reply.Body == null)
        {
            // A notification: accepted, nothing to return.
            response.StatusCode = reply.Status;
            response.ContentLength64 = 0;
            return;
        }
        await WriteJsonAsync(response, reply.Status, reply.Body);
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// Readiness for launch scripts. Answered without the main thread, so it also responds
    /// while the game is loading.
    /// </summary>
    private static JsonObject Health()
    {
        bool ready = MainThread.HasTicked && MainThread.SecondsSinceLastUpdate < 2.0;

        JsonObject health = McpHandler.SnapshotState().Data;
        health["ready"] = ready;
        if (McpHandler.LastClient is { } client) { health["last_mcp_client"] = client; }
        if (ready) { health.Remove("not_ready_reason"); }
        health["server"] = McpHandler.ServerName;
        health["tools"] = ToolRegistry.All.Count;
        return health;
    }

    private bool IsAuthorized(HttpListenerRequest request)
    {
        if (token.Length == 0) { return true; }

        const string scheme = "Bearer ";
        string header = request.Headers["Authorization"] ?? "";
        if (!header.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) { return false; }

        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(header[scheme.Length..].Trim()),
            Encoding.UTF8.GetBytes(token));
    }

    private static bool IsLocalOrigin(string origin)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out Uri? uri)) { return false; }
        return uri.Host is "localhost" or "127.0.0.1" or "[::1]" or "::1";
    }

    private static Task WriteMethodNotAllowedAsync(HttpListenerResponse response, string allowed)
    {
        response.AddHeader("Allow", allowed);
        return WriteTextAsync(response, 405, $"Method not allowed. Use {allowed}.");
    }

    private static Task WriteJsonAsync(HttpListenerResponse response, int status, JsonObject json)
        => WriteAsync(response, status, "application/json", json.ToJsonString(JsonUtil.Compact));

    private static Task WriteTextAsync(HttpListenerResponse response, int status, string text)
        => WriteAsync(response, status, "text/plain; charset=utf-8", text);

    private static async Task WriteAsync(HttpListenerResponse response, int status, string contentType, string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        response.StatusCode = status;
        response.ContentType = contentType;
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes);
    }

    /// <summary>
    /// Stops accepting requests and frees the port. The accept thread is joined so that no
    /// thread of this assembly outlives the plugin, which would keep it from unloading.
    /// </summary>
    public void Dispose()
    {
        stopping = true;
        try { listener.Stop(); } catch (Exception) { /* not started */ }
        try { listener.Close(); } catch (Exception) { /* already closed */ }
        if (acceptThread.IsAlive && Thread.CurrentThread != acceptThread)
        {
            acceptThread.Join(TimeSpan.FromSeconds(2));
        }
    }
}
