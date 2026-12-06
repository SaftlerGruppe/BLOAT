using Barotrauma;
using Barotrauma.Plugins;
using DeathSyncFix.Core;
using DeathSyncFix.Server;

namespace DeathSyncFix;

public partial class Plugin
{
    public partial void InitProjectSpecific()
    {
        Services.GameNetwork.RegisterHandler<NetHeader, HelloPacket>(NetHeader.Hello, HealthPushServer.HandleHello);

        Services.Hooks.RegisterHook<PluginOnPostUpdateDelegate>(HealthPushServer.OnPostUpdate);
        Services.Hooks.RegisterHook<PluginRoundEndedDelegate>(HealthPushServer.OnRoundEnded);
        Services.Hooks.RegisterHook<PluginClientDisconnectedDelegate>(HealthPushServer.OnClientDisconnected);
    }

    public partial void DisposeProjectSpecific()
    {
        Services.Hooks.DeregisterHook<PluginOnPostUpdateDelegate>(HealthPushServer.OnPostUpdate);
        Services.Hooks.DeregisterHook<PluginRoundEndedDelegate>(HealthPushServer.OnRoundEnded);
        Services.Hooks.DeregisterHook<PluginClientDisconnectedDelegate>(HealthPushServer.OnClientDisconnected);

        HealthPushServer.Clear();
        FastHealthUpdates.Clear();
    }
}
