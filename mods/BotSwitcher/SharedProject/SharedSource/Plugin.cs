using Barotrauma.Plugins;
using BotSwitcher.Core;
using Microsoft.Xna.Framework;

namespace BotSwitcher;

public partial class Plugin : IBarotraumaPlugin
{
    public void Init()
    {
        ModSettings.Register();
        Services.GameNetwork.RegisterNetworkHeaders<NetHeader>();

        InitProjectSpecific();

        Services.HarmonyProvider.PatchAll();

        Services.DebugConsole.NewMessage("[BotSwitcher] Plugin loaded.", Color.Lime);
    }

    public partial void InitProjectSpecific();

    public partial void DisposeProjectSpecific();

    public void OnContentLoaded()
    {
        // Settings finish loading right after OnContentLoaded, so avoid reading setting values here.
    }

    public void Dispose()
    {
        DisposeProjectSpecific();
        ModSettings.ReleaseGameReferences();

        Services.DebugConsole.NewMessage("[BotSwitcher] Plugin unloaded.", Color.Red);
    }
}
