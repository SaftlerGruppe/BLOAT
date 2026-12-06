using BotSwitcher.Client;
using BotSwitcher.Core;

namespace BotSwitcher;

public partial class Plugin
{
    public partial void InitProjectSpecific()
    {
        Services.GameNetwork.RegisterHandler<NetHeader, SwapStateSnapshotPacket>(
            NetHeader.SwapStateSnapshot,
            BotSwitchClient.HandleSwapStateSnapshot);

        Services.GameNetwork.RegisterHandler<NetHeader, SwitchNoticePacket>(
            NetHeader.SwitchNotice,
            BotSwitchClient.HandleSwitchNotice);
    }

    public partial void DisposeProjectSpecific()
    {
        CrewListIndicator.CleanupAllBadges();
        BotSwitchClient.ClearState();
    }
}
