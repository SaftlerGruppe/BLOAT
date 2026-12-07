using SonarExpanded.Display;

namespace SonarExpanded;

public partial class Plugin
{
    public partial void InitProjectSpecific()
    {
    }

    public partial void DisposeProjectSpecific()
    {
        // Harmony undoes the patches itself, but the zoom slider handlers we installed are delegates into this
        // plugin; put the vanilla ones back so nothing references the unloaded assembly.
        ExtendedZoom.RestoreAll();
        SonarPingPatches.Reset();
    }
}
