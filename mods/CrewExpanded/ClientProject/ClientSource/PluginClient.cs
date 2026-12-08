using Barotrauma;
using Barotrauma.Plugins;

namespace CrewExpanded;

public partial class Plugin
{
    public partial void InitProjectSpecific()
    {
        SettingsPage.Install();
    }

    public partial void DisposeProjectSpecific()
    {
        SettingsPage.Uninstall();
    }
}