using Barotrauma;
using Microsoft.Xna.Framework;

namespace SonarExpanded.Components;

public partial class SonarExpandedConsole
{
    // Same as vanilla's terminal UIs: rebuild the panel when the resolution changes.
    public override bool RecreateGUIOnResolutionChange => true;

    private GUITextBox? nameBox;

    // Our own content inside GuiFrame. The frame also holds the game's drag bar and settings button,
    // so only this element is replaced when the panel is rebuilt.
    private GUIFrame? content;

    partial void InitProjSpecific(ContentXElement element)
    {
        CreateGUI();
    }

    /// <summary>
    /// Builds the (still empty) listening panel: title, waterfall area, name box, Save and Set gain.
    /// The buttons do nothing yet; they only show the layout in game.
    /// </summary>
    // Public because the publicized reference assemblies expose the protected base member as public.
    public override void CreateGUI()
    {
        if (GuiFrame == null) { return; }
        if (content != null) { GuiFrame.RemoveChild(content); }

        var padded = content = new GUIFrame(new RectTransform(GuiFrame.Rect.Size - GUIStyle.ItemFrameMargin, GuiFrame.RectTransform, Anchor.Center)
        {
            AbsoluteOffset = GUIStyle.ItemFrameOffset
        }, style: null);

        var layout = new GUILayoutGroup(new RectTransform(Vector2.One, padded.RectTransform))
        {
            RelativeSpacing = 0.03f,
            Stretch = true
        };

        new GUITextBlock(new RectTransform(new Vector2(1.0f, 0.12f), layout.RectTransform),
            TextManager.Get("bloat_sonarexpanded_hydrophones"), font: GUIStyle.SubHeadingFont);

        // Placeholder for the waterfall display (M4).
        new GUIFrame(new RectTransform(new Vector2(1.0f, 0.68f), layout.RectTransform), style: "DigitalFrameDark");

        var bottomRow = new GUILayoutGroup(new RectTransform(new Vector2(1.0f, 0.16f), layout.RectTransform), isHorizontal: true)
        {
            RelativeSpacing = 0.02f,
            Stretch = true
        };
        nameBox = new GUITextBox(new RectTransform(new Vector2(0.56f, 1.0f), bottomRow.RectTransform))
        {
            MaxTextLength = 32
        };
        new GUIButton(new RectTransform(new Vector2(0.2f, 1.0f), bottomRow.RectTransform), TextManager.Get("bloat_sonarexpanded_save"))
        {
            Enabled = false
        };
        new GUIButton(new RectTransform(new Vector2(0.22f, 1.0f), bottomRow.RectTransform), TextManager.Get("bloat_sonarexpanded_setgain"))
        {
            Enabled = false
        };
    }
}
