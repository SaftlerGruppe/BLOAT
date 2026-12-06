using Barotrauma;
using Barotrauma.Plugins;
using Microsoft.Xna.Framework;

namespace CrewExpanded;

public partial class Plugin : IBarotraumaPlugin
{
    public static readonly IDebugConsole DebugConsole = PluginServiceProvider.GetService<IDebugConsole>();

    public void Init()
    {
        DebugConsole.NewMessage("[CrewExpanded] Plugin loaded.", Color.Lime);

        InitProjectSpecific();
    }

    public partial void InitProjectSpecific();

    public void Dispose()
    {
        DebugConsole.NewMessage("[CrewExpanded] Plugin unloaded.", Color.Red);
    }

    public void OnContentLoaded()
    {
    }
}