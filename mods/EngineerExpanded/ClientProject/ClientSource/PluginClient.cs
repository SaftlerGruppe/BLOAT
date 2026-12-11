using Barotrauma;
using Barotrauma.Plugins;
using EngineerExpanded.Core;
using EngineerExpanded.Simulation;
using EngineerExpanded.UI;

namespace EngineerExpanded;

public partial class Plugin
{
    public static ushort LastActionItemId { get; private set; }
    public static string LastActionMessage { get; private set; } = string.Empty;
    public static ActionOutcome LastActionOutcome { get; private set; }
    public static double LastActionTime { get; private set; }

    public partial void InitProjectSpecific()
    {
        Services.GameNetwork.RegisterHandler<NetHeader, DeviceStatePacket>(
            NetHeader.DeviceStateUpdate, OnDeviceStateUpdate);
        Services.GameNetwork.RegisterHandler<NetHeader, ActionResultPacket>(
            NetHeader.ActionResult, OnActionResult);
        Services.GameNetwork.RegisterHandler<NetHeader, ElectricalEffectPacket>(
            NetHeader.ElectricalEffect, static packet => ElectricalVfx.Play(packet.ItemId, packet.CharacterId, packet.Kind));

        Services.Hooks.RegisterHook<PluginOnPostUpdateDelegate>(OnClientPostUpdate);
        Services.Hooks.RegisterHook<PluginRoundEndedDelegate>(OnClientRoundEnded);
        Services.Hooks.RegisterHook<PluginGameModeAddToGUIUpdateListDelegate>(FieldManualReader.AddToGuiUpdateList);
        Services.Hooks.RegisterHook<PluginHandleEscapeKeyDelegate>(FieldManualReader.HandleEscapeKey);
    }

    public partial void DisposeProjectSpecific()
    {
        JunctionBoxUi.DetachAll();
        FieldManualReader.Dispose();
        ElectricalVfx.Dispose();
        SymptomIcons.Dispose();
        OpenHousingRenderer.Dispose();
        DiegeticCues.Reset();
        LastActionMessage = string.Empty;
    }

    private static void OnClientPostUpdate(float deltaTime)
    {
        DiegeticCues.Update(deltaTime);
    }

    private static void OnClientRoundEnded(GameSession gameSession)
    {
        JunctionBoxUi.Clear();
        FieldManualReader.Dispose();
        DiegeticCues.Reset();
    }

    public static void SendActionRequest(ushort itemId, RepairActionKind action)
    {
        if (GameMain.IsMultiplayer && GameMain.Client != null)
        {
            Services.GameNetwork.Send(NetHeader.ActionRequest, new ActionRequestPacket(itemId, action));
            return;
        }

        if (Entity.FindEntityByID(itemId) is not Item item || Character.Controlled is not Character character)
        {
            return;
        }

        RepairActionResult result = SafetyAndRepair.TryExecuteAction(item, character, action);
        LastActionItemId = itemId;
        LastActionMessage = result.Detail;
        LastActionOutcome = result.Outcome;
        LastActionTime = Timing.TotalTime;
    }

    private static void OnDeviceStateUpdate(DeviceStatePacket packet)
    {
        if (ElectricalDeviceRegistry.TryGetById(packet.ItemId, out ElectricalDeviceState state))
        {
            packet.ApplyTo(state);
        }
        else if (Entity.FindEntityByID(packet.ItemId) is Item item && ElectricalDeviceRegistry.IsManagedElectricalItem(item))
        {
            packet.ApplyTo(ElectricalDeviceRegistry.GetOrRegister(item));
        }
    }

    private static void OnActionResult(ActionResultPacket packet)
    {
        LastActionItemId = packet.ItemId;
        LastActionMessage = packet.Detail;
        LastActionOutcome = packet.Outcome;
        LastActionTime = Timing.TotalTime;

        if (packet.ToReadings() is MultimeterReadings readings
            && ElectricalDeviceRegistry.TryGetById(packet.ItemId, out ElectricalDeviceState state))
        {
            state.LastReadings = readings;
        }
    }
}
