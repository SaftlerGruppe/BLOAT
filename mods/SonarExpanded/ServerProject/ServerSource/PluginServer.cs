using Barotrauma;
using SonarExpanded.Core;
using SonarExpanded.Pinging;
using SonarExpanded.Naming;

namespace SonarExpanded;

public partial class Plugin
{
    public partial void InitProjectSpecific()
    {
        // The network service removes its handlers when the plugin unloads.
        Services.GameNetwork.RegisterHandler<NetHeader, PingPacket>(NetHeader.PingRequest, SinglePing.OnRequest);
        // A client that joins (at the start or mid-round) gets what the crew knows about each species.
        Services.Hooks.RegisterHook<PluginClientJoinedRoundDelegate>(Familiarity.SendBook);
    }

    public partial void DisposeProjectSpecific()
    {
    }
}
