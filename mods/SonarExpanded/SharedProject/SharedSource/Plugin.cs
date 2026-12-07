using Barotrauma.Plugins;
using Microsoft.Xna.Framework;
using SonarExpanded.Components;
using SonarExpanded.Core;

namespace SonarExpanded;

public partial class Plugin : IBarotraumaPlugin
{
    public void Init()
    {
        // The component must be known before any nav terminal is created; ItemExtensions.xml attaches it to them.
        Services.ItemComponentRegistrar.RegisterItemComponent<SonarExpandedConsole>();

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

        Services.DebugConsole.NewMessage("[SonarExpanded] Plugin unloaded.", Color.Red);
    }
}
