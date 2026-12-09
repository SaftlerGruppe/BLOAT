using EngineerExpanded.Bots;
using Barotrauma;
using Barotrauma.Plugins;
using EngineerExpanded.Core;
using EngineerExpanded.Simulation;
using Microsoft.Xna.Framework;

namespace EngineerExpanded;

public partial class Plugin : IBarotraumaPlugin
{
    public void Init()
    {
        ModSettings.Register();
        Services.GameNetwork.RegisterNetworkHeaders<NetHeader>();

        Services.Hooks.RegisterHook<PluginRoundStartedDelegate>(OnRoundStarted);
        Services.Hooks.RegisterHook<PluginRoundEndedDelegate>(OnRoundEnded);
        Services.Hooks.RegisterHook<PluginOnPostUpdateDelegate>(OnPostUpdate);
        Services.Hooks.RegisterHook<PluginCampaignSaveDelegate>(CampaignPersistence.OnCampaignSave);
        Services.Hooks.RegisterHook<PluginCampaignLoadDelegate>(CampaignPersistence.OnCampaignLoad);

        DebugCommands.RegisterAll();

        InitProjectSpecific();

        Services.HarmonyProvider.PatchAll();

        Services.DebugConsole.NewMessage("[EngineerExpanded] Plugin loaded.", Color.Lime);
    }

    public partial void InitProjectSpecific();

    public partial void DisposeProjectSpecific();

    public void OnContentLoaded()
    {
    }

    private static void OnRoundStarted(GameSession gameSession)
    {
        ElectricalSimulator.Reset();
        BotMaintenance.Reset();
        ElectricalDeviceRegistry.RefreshAll();
        CampaignPersistence.ApplyAfterRoundStart(gameSession);
        StarterKit.OnRoundStarted(gameSession);
#if SERVER
        BroadcastDirtyStates();
#endif
    }

    private static void OnPostUpdate(float deltaTime)
    {
        ElectricalSimulator.Update(deltaTime);
        BotMaintenance.Update(deltaTime);
    }

    private static void OnRoundEnded(GameSession gameSession)
    {
        // The game saves a campaign after this hook, when the registry below is already empty.
        CampaignPersistence.OnRoundEnded(gameSession);
        BotMaintenance.Reset();
        ElectricalSimulator.Reset();
        ElectricalDeviceRegistry.Clear();
    }

    public void Dispose()
    {
        DisposeProjectSpecific();
        BotMaintenance.RemoveObjectives();
        // A blown fuse or an open breaker must not stay a dead box once nothing can repair it any more.
        ElectricalSimulator.RestoreVanillaPower();
        ElectricalSimulator.Reset();
        ElectricalDeviceRegistry.Clear();
        CampaignPersistence.Clear();
        ModSettings.ReleaseGameReferences();

        Services.DebugConsole.NewMessage("[EngineerExpanded] Plugin unloaded.", Color.Red);
    }

    public static void EmitElectricalEffect(Item? item, Character? character, ElectricalEffectKind kind)
    {
#if SERVER
        if (GameMain.Server != null)
        {
            Services.GameNetwork.Broadcast(
                NetHeader.ElectricalEffect,
                new ElectricalEffectPacket(item?.ID ?? 0, character?.ID ?? 0, kind));
        }
#elif CLIENT
        if (!GameMain.IsMultiplayer)
        {
            UI.ElectricalVfx.Play(item?.ID ?? 0, character?.ID ?? 0, kind);
        }
#endif
    }
}
