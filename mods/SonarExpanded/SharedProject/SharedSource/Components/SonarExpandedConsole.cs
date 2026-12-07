using Barotrauma;
using Barotrauma.Items.Components;

namespace SonarExpanded.Components;

/// <summary>
/// The mod's part of a nav terminal: the hydrophone listening panel and, in later milestones,
/// the contact model, wall memory, captain ping and the mod's networking for this terminal.
/// </summary>
/// <remarks>
/// Attached to every item tagged "navterminal" by Content/Items/ItemExtensions.xml. The game creates it from
/// the XML element named after this class, so the class name must stay "SonarExpandedConsole".
/// </remarks>
public partial class SonarExpandedConsole : ItemComponent
{
    public SonarExpandedConsole(Item item, ContentXElement element) : base(item, element)
    {
        InitProjSpecific(element);
    }

    partial void InitProjSpecific(ContentXElement element);
}
