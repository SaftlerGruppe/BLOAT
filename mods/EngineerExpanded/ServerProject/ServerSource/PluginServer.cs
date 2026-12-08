using Barotrauma;
using Barotrauma.Networking;
using Barotrauma.Plugins;
using EngineerExpanded.Core;
using EngineerExpanded.Simulation;

namespace EngineerExpanded;

public partial class Plugin
{
    public partial void InitProjectSpecific()
    {
        Services.GameNetwork.RegisterHandler<NetHeader, ActionRequestPacket>(
            NetHeader.ActionRequest, OnActionRequest);
        Services.Hooks.RegisterHook<PluginClientJoinedRoundDelegate>(OnClientJoinedRound);
    }

    public partial void DisposeProjectSpecific()
    {
    }

    private static void OnActionRequest(ActionRequestPacket packet, Client sender)
    {
        if (sender.Character is not Character character) { return; }
        if (Entity.FindEntityByID(packet.ItemId) is not Item item) { return; }

        RepairActionResult result = SafetyAndRepair.TryExecuteAction(item, character, packet.Action);
        Services.GameNetwork.SendToClient(
            sender,
            NetHeader.ActionResult,
            ActionResultPacket.FromResult(packet.ItemId, packet.Action, result));

        BroadcastDirtyStates();
    }

    private static void OnClientJoinedRound(Client client)
    {
        foreach (ElectricalDeviceState state in ElectricalDeviceRegistry.AllStates.Values)
        {
            if (state.IsDefaultState) { continue; }
            Services.GameNetwork.SendToClient(client, NetHeader.DeviceStateUpdate, DeviceStatePacket.FromState(state));
        }
    }

    public static void BroadcastDirtyStates()
    {
        foreach (ElectricalDeviceState state in ElectricalDeviceRegistry.AllStates.Values)
        {
            if (!state.IsDirty) { continue; }
            state.IsDirty = false;
            Services.GameNetwork.Broadcast(NetHeader.DeviceStateUpdate, DeviceStatePacket.FromState(state));
        }
    }
}
