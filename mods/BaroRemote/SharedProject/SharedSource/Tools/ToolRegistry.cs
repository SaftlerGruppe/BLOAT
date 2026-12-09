using System.Text.Json.Nodes;
using BaroRemote.Core;

namespace BaroRemote.Tools;

/// <summary>
/// All tools the server offers. Filled once in <c>Plugin.Init()</c>, read-only afterwards,
/// so the HTTP threads may list the tools without going through the main thread.
/// </summary>
public static class ToolRegistry
{
    private static readonly Dictionary<string, ToolDef> ByName = new(StringComparer.Ordinal);
    private static readonly List<ToolDef> Ordered = [];

    public static IReadOnlyList<ToolDef> All => Ordered;

    public static void Register(params ToolDef[] tools)
    {
        foreach (ToolDef tool in tools)
        {
            ByName.Add(tool.Name, tool);
            Ordered.Add(tool);
        }
    }

    public static void Clear()
    {
        ByName.Clear();
        Ordered.Clear();
    }

    public static ToolDef? Find(string name) => ByName.GetValueOrDefault(name);

    /// <summary>
    /// Starts a tool call on the main thread: checks the mutation guard, logs mutating calls
    /// and returns the tool's steps.
    /// </summary>
    public static IEnumerator<ToolResult?> Begin(ToolDef tool, JsonObject args)
    {
        MainThread.Assert();
        tool.RejectUnknownArgs(args);

        if (tool.Mutating)
        {
            if (MutationBlockReason() is { } reason) { throw new ToolException(reason); }

            string argsText = args.ToJsonString(JsonUtil.Compact);
            if (argsText.Length > 300) { argsText = argsText[..300] + "..."; }
            Log.Info($"{tool.Name} {argsText}");
        }

        return tool.Run(args);
    }

    /// <summary>
    /// Mutating tools are for test instances. With real players around they stay off
    /// unless the host has switched them on in the settings file.
    /// </summary>
    public static string? MutationBlockReason()
    {
        if (RemoteSettings.AllowMutationsWithPlayers) { return null; }
#if CLIENT
        if (GameState.IsMultiplayer)
        {
            return "Mutating tools are disabled on a client that is connected to a multiplayer server. " +
                   "Run BaroRemote on the server, or let the host set bloat_baroremote_allow_mutations_with_players in BaroRemoteSettings.xml.";
        }
#else
        if (GameState.ConnectedPlayers > 0)
        {
            return $"Mutating tools are disabled while players are connected ({GameState.ConnectedPlayers} now). " +
                   "The host can allow them with bloat_baroremote_allow_mutations_with_players in BaroRemoteSettings.xml.";
        }
#endif
        return null;
    }
}
