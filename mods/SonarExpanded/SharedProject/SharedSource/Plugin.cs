using Barotrauma;
using Barotrauma.Plugins;
using Microsoft.Xna.Framework;
using SonarExpanded.Components;
using SonarExpanded.Core;
using SonarExpanded.Naming;

namespace SonarExpanded;

public partial class Plugin : IBarotraumaPlugin
{
    public void Init()
    {
        // The component must be known before any nav terminal is created; ItemExtensions.xml attaches it to them.
        Services.ItemComponentRegistrar.RegisterItemComponent<SonarExpandedConsole>();

        // Before any handler is registered (InitProjectSpecific).
        Services.GameNetwork.RegisterNetworkHeaders<NetHeader>();

        // M6: what the crew knows about each species is saved with the campaign (singleplayer here, multiplayer on the
        // server). The hook service removes the hooks when the plugin unloads.
        Services.Hooks.RegisterHook<PluginCampaignSaveDelegate>(Familiarity.OnCampaignSave);
        Services.Hooks.RegisterHook<PluginCampaignLoadDelegate>(Familiarity.OnCampaignLoad);

        InitProjectSpecific();

        Services.HarmonyProvider.PatchAll();

        Services.DebugConsole.NewMessage("[SonarExpanded] Plugin loaded.", Color.Lime);
    }

    public partial void InitProjectSpecific();

    public partial void DisposeProjectSpecific();

    public void OnContentLoaded()
    {
    }

    public void Dispose()
    {
        // Harmony patches and registered item components are removed by the game's services when the plugin unloads.
        DisposeProjectSpecific();
        Familiarity.Clear();

        Services.DebugConsole.NewMessage("[SonarExpanded] Plugin unloaded.", Color.Red);
    }
}
