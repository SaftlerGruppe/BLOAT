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
    public SonarExpandedConsole(Item item, ContentXElement element) : base(item, element)
    {
        // Updated every frame, also while nobody looks at the terminal, so the wall memory can follow the sub.
        IsActive = true;
        InitProjSpecific(element);
    }

    partial void InitProjSpecific(ContentXElement element);

    public override void Update(float deltaTime, Camera cam)
    {
        UpdateProjSpecific(deltaTime);
    }

    partial void UpdateProjSpecific(float deltaTime);
}
