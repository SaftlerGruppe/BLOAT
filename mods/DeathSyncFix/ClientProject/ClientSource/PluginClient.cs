using Barotrauma;
using Barotrauma.Plugins;
using DeathSyncFix.Client;
using DeathSyncFix.Core;

namespace DeathSyncFix;

public partial class Plugin
{
    public partial void InitProjectSpecific()
    {
        Services.GameNetwork.RegisterHandler<NetHeader, HelloAckPacket>(NetHeader.HelloAck, HealthPushClient.HandleHelloAck);
        Services.GameNetwork.RegisterHandler<NetHeader, HealthPushPacket>(NetHeader.HealthPush, HealthPushClient.HandleHealthPush);

        Services.Hooks.RegisterHook<PluginMultiplayerRoundStartedDelegate>(HealthPushClient.OnRoundStarted);
        Services.Hooks.RegisterHook<PluginRoundEndedDelegate>(HealthPushClient.OnRoundEnded);
    }

    public partial void DisposeProjectSpecific()
    {
        Services.Hooks.DeregisterHook<PluginMultiplayerRoundStartedDelegate>(HealthPushClient.OnRoundStarted);
        Services.Hooks.DeregisterHook<PluginRoundEndedDelegate>(HealthPushClient.OnRoundEnded);

        HealthPushClient.Clear();
        StaleStatusGuard.Clear();
    }
}
