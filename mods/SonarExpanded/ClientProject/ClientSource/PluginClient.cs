using Barotrauma.Plugins;
using SonarExpanded.Controls;
using SonarExpanded.Core;
using SonarExpanded.Display;
using SonarExpanded.Hearing;
using SonarExpanded.Pinging;
using SonarExpanded.Naming;

namespace SonarExpanded;

public partial class Plugin
{
    public partial void InitProjectSpecific()
    {
        // The settings and network services remove these when the plugin unloads; the game loads the saved key
        // settings after OnContentLoaded.
        KeySettings.Register();
        Services.GameNetwork.RegisterHandler<NetHeader, PingPacket>(NetHeader.PingNow, SinglePing.OnPingNow);
        Services.GameNetwork.RegisterHandler<NetHeader, FamiliarityBookPacket>(NetHeader.FamiliarityBook, Familiarity.OnBookReceived);

        // Local only: shows the true positions and levels of what the hydrophones hear, for testing (M3).
        // The console service removes the command when the plugin unloads.
        Services.DebugConsole.RegisterCommand("bloat_sonarexpanded_hearingdebug",
            "Toggles the Sonar Expanded hearing debug view on the nav terminal's sonar display.",
            CommandFlags.DoNotRelayToServer,
            _ =>
            {
                HearingOverlay.DebugEnabled = !HearingOverlay.DebugEnabled;
                Services.DebugConsole.NewMessage($"[SonarExpanded] Hearing debug view {(HearingOverlay.DebugEnabled ? "on" : "off")}.");
            });

        // Local only: where the calls of the last 30 seconds came from (D38).
        Services.DebugConsole.RegisterCommand(HearingCallsCommand.Name, HearingCallsCommand.Help,
            CommandFlags.DoNotRelayToServer, HearingCallsCommand.Run);
    }

    public partial void DisposeProjectSpecific()
    {
        // Harmony undoes the patches itself, but the zoom slider handlers we installed are delegates into this
        // plugin; put the vanilla ones back so nothing references the unloaded assembly.
        ExtendedZoom.RestoreAll();
        SonarPingPatches.Reset();
        PingSoundGlide.Clear();
        SoundEvents.Clear();
        HearingModel.ClearStatic();
        Fingerprints.Clear();
        Signatures.Clear();
        HearingOverlay.DebugEnabled = false;
        KeySettings.Clear();
        SonarControls.RemovePingButtons();
    }
}
