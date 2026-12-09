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

    private const double DriftCheckInterval = 1.0;
    private static double nextDriftCheck;

    /// <summary>
    /// Sends the states that were marked dirty, and once a second those whose values have drifted from what
    /// the clients know. Corrosion, moisture and temperature creep without an event, and clients work out
    /// the extra load on their own grid and the Multimeter readouts from their copy.
    /// </summary>
    public static void BroadcastDirtyStates()
    {
        // A new round starts the simulated time over.
        double now = ElectricalSimulator.SimulatedTime;
        bool checkDrift = now >= nextDriftCheck || now < nextDriftCheck - DriftCheckInterval;
        if (checkDrift) { nextDriftCheck = now + DriftCheckInterval; }

        foreach (ElectricalDeviceState state in ElectricalDeviceRegistry.AllStates.Values)
        {
            if (!state.IsDirty && !checkDrift) { continue; }

            DeviceStatePacket packet = DeviceStatePacket.FromState(state);
            // The cutout time counts down on the client as well, and a tenth of a degree is no news.
            DeviceStatePacket comparable = packet with { CutoutTenths = 0, TemperatureCelsius = MathF.Round(packet.TemperatureCelsius) };
            if (!state.IsDirty && comparable == state.LastSyncedPacket) { continue; }

            state.IsDirty = false;
            state.LastSyncedPacket = comparable;
            state.SyncCount++;
            Services.GameNetwork.Broadcast(NetHeader.DeviceStateUpdate, packet);
        }
    }
}
