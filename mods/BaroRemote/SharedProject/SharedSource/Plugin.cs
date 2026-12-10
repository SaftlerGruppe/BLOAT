using System.Net;
using Barotrauma;
using Barotrauma.Plugins;
using BaroRemote.Core;
using BaroRemote.Http;
using BaroRemote.Testing;
using BaroRemote.Tools;
using Microsoft.Xna.Framework;

namespace BaroRemote;

public partial class Plugin : IBarotraumaPlugin
{
    private HttpServer? server;

    // Kept in a field: deregistering a hook needs the same delegate instance that was registered.
    private readonly PluginOnPreUpdateDelegate onPreUpdate = OnPreUpdate;

    private static void OnPreUpdate(float deltaTime)
    {
        TimeScale.BeforeUpdate();
        ModTools.RunDeferred();
#if SERVER
        RoundTools.KeepEmptyRoundAlive();
#endif
        MainThread.Pump(deltaTime);
    }

    public void Init()
    {
        RemoteSettings.Load();

        ToolRegistry.Clear();
        LogCapture.Start();
        GameEvents.Start();
        Services.HarmonyProvider.PatchAll();

        ToolRegistry.Register(StateTools.Create());
        ToolRegistry.Register(WorldTools.Create());
        ToolRegistry.Register(LoadoutTools.Create());
        ToolRegistry.Register(ConsoleTools.Create());
        ToolRegistry.Register(RoundTools.Create());
        ToolRegistry.Register(TimeTools.Create());
        ToolRegistry.Register(LogTools.Create());
        ToolRegistry.Register(ModTools.Create());
        ToolRegistry.Register(ModSettingsTools.Create());
        ToolRegistry.Register(EventTools.Create());
        ToolRegistry.Register(LevelTools.Create());
        ToolRegistry.Register(ScenarioRunner.Create());
        ModTools.AnnounceAutoApprove();
        InitProjectSpecific();

        Services.Hooks.RegisterHook(onPreUpdate);

        try
        {
            server = new HttpServer(RemoteSettings.Port, RemoteSettings.Token);
        }
        catch (Exception e) when (e is HttpListenerException or System.Net.Sockets.SocketException)
        {
            // Most likely another game instance with BaroRemote already owns the port.
            Log.Error($"Could not listen on 127.0.0.1:{RemoteSettings.Port} ({e.Message}). " +
                      "BaroRemote is inactive in this instance. Change bloat_baroremote_port in " +
                      $"{RemoteSettings.SettingsFolder}/BaroRemoteSettings.xml or close the other instance.");
            return;
        }

        Log.Info($"MCP server listening ({GameState.Target}). MCP: {server.McpUrl}  JSON-RPC: {server.RpcUrl}  health: {server.HealthUrl}", Color.Lime);
        Log.Info($"Connect an agent: claude mcp add --transport http barotrauma {server.McpUrl}", Color.Lime);
        if (RemoteSettings.Token.Length > 0)
        {
            Log.Info("A bearer token is set: clients must send the header \"Authorization: Bearer <token>\".", Color.Lime);
        }
    }

    public partial void InitProjectSpecific();

    public partial void DisposeProjectSpecific();

    public void OnContentLoaded()
    {
    }

    public void Dispose()
    {
        // Free the port first, so a reloaded plugin can bind it again right away.
        server?.Dispose();
        server = null;

        Services.Hooks.DeregisterHook(onPreUpdate);
        DisposeProjectSpecific();
        TimeScale.Set(1);
        RoundTools.ReleaseSubLock();
        ModSettingsTools.Restore(0);
        GameEvents.Stop();
        LogCapture.Stop();
        MainThread.Shutdown();
        ToolRegistry.Clear();

        Log.Info("Plugin unloaded, port released.");
    }
}
