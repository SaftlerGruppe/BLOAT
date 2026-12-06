using Barotrauma.Plugins;
using DeathSyncFix.Core;
using Microsoft.Xna.Framework;

namespace DeathSyncFix;

public partial class Plugin : IBarotraumaPlugin
{
    public void Init()
    {
        Services.GameNetwork.RegisterNetworkHeaders<NetHeader>();

        InitProjectSpecific();

        Services.HarmonyProvider.PatchAll();

        Services.DebugConsole.NewMessage("[DeathSyncFix] Plugin loaded.", Color.Lime);
    }

    public partial void InitProjectSpecific();

    public partial void DisposeProjectSpecific();

    public void OnContentLoaded()
    {
    }

    public void Dispose()
    {
        // Harmony patches are removed by the game's IHarmonyProvider when the plugin unloads.
        DisposeProjectSpecific();

        Services.DebugConsole.NewMessage("[DeathSyncFix] Plugin unloaded.", Color.Red);
    }
}
