using Barotrauma;
using Barotrauma.Items.Components;

namespace SonarExpanded.Components;

/// <summary>
/// The mod's part of a nav terminal: the hydrophone listening panel, the wall memory and, in later milestones,
/// the contact model, captain ping and the mod's networking for this terminal.
/// </summary>
/// <remarks>
/// Attached to every item tagged "navterminal" by Content/Items/ItemExtensions.xml. The game creates it from
/// the XML element named after this class, so the class name must stay "SonarExpandedConsole".
/// </remarks>
public partial class SonarExpandedConsole : ItemComponent
{
    /// <summary>A single ping waiting to run on this terminal's sonar (M5, see <see cref="Pinging.SinglePing"/>).</summary>
    internal Pinging.PendingPing? PendingPing;

    /// <summary>When the last single ping was queued here (Timing.TotalTime), for the cooldown.</summary>
    internal double LastPingTime = double.NegativeInfinity;

    public SonarExpandedConsole(Item item, ContentXElement element) : base(item, element)
    {
        // Updated every frame, also while nobody looks at the terminal, so the wall memory can follow the sub.
        IsActive = true;
        Naming.Familiarity.Register(this);
        InitProjSpecific(element);
    }

    partial void InitProjSpecific(ContentXElement element);

    public override void Update(float deltaTime, Camera cam)
    {
        // M6: counts how long creatures stay in sonar range and which ones the crew kills (once a second, server or
        // singleplayer only).
        Naming.Familiarity.Update();
        UpdateProjSpecific(deltaTime);
    }

    partial void UpdateProjSpecific(float deltaTime);

    // Public because the publicized reference assemblies expose the protected base member as public.
    public override void RemoveComponentSpecific()
    {
        base.RemoveComponentSpecific();
        Naming.Familiarity.Unregister(this);
        RemoveProjSpecific();
    }

    partial void RemoveProjSpecific();
}
