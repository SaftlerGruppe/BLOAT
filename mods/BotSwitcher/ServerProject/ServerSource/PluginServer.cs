using BotSwitcher.Core;
using BotSwitcher.Server;

namespace BotSwitcher;

public partial class Plugin
{
    public partial void InitProjectSpecific()
    {
        Services.GameNetwork.RegisterHandler<NetHeader, SwitchRequestPacket>(
            NetHeader.SwitchRequest,
            BotSwitchServer.HandleSwitchRequest);

        Services.GameNetwork.RegisterHandler<NetHeader, StateSyncRequestPacket>(
            NetHeader.StateSyncRequest,
            BotSwitchServer.HandleStateSyncRequest);
    }

    public partial void DisposeProjectSpecific()
    {
        BotSwitchServer.RestoreAllSwappedClients(SwitchNoticeReason.None, broadcast: false);
        BotSwitchServer.ClearAllState();
    }
}
