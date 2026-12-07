using Barotrauma;
using Barotrauma.Items.Components;
using Microsoft.Xna.Framework;
using SonarExpanded.Display;

namespace SonarExpanded.Components;

public partial class SonarExpandedConsole
{
    // Same as vanilla's terminal UIs: rebuild the panel when the resolution changes.
    public override bool RecreateGUIOnResolutionChange => true;

    private GUITextBox? nameBox;

    /// <summary>Remembered wall outlines of this terminal's pings (M2), local to this client.</summary>
    internal WallMemory Memory { get; } = new();

    private Sonar? sonar;

    partial void UpdateProjSpecific(float deltaTime)
    {
        sonar ??= item.GetComponent<Sonar>();
        if (sonar == null) { return; }
        // The same origin the sonar display draws from (the sub, or the transducers if it uses them).
        Memory.TrackMotion(sonar.GetTransducerPos());
    }

    // Our own content inside GuiFrame. The frame also holds the game's drag bar and settings button,
    // so only this element is replaced when the panel is rebuilt.
    private GUIFrame? content;

    partial void InitProjSpecific(ContentXElement element)
    {
        CreateGUI();
    }

    /// <summary>
    /// Builds the (still empty) listening panel: the waterfall area on the left, and the title, name box,
    /// Save and Set gain on the right. The buttons do nothing yet; they only show the layout in game.
    /// </summary>
    /// <remarks>
    /// The panel is wide and low because its default spot is the strip under the sonar display
    /// (see ItemExtensions.xml), so the waterfall gets the full height and the controls sit beside it.
    /// </remarks>
    // Public because the publicized reference assemblies expose the protected base member as public.
    public override void CreateGUI()
    {
        if (GuiFrame == null) { return; }
        if (content != null) { GuiFrame.RemoveChild(content); }

        var padded = content = new GUIFrame(new RectTransform(GuiFrame.Rect.Size - GUIStyle.ItemFrameMargin, GuiFrame.RectTransform, Anchor.Center)
        {
            AbsoluteOffset = GUIStyle.ItemFrameOffset
        }, style: null);

        var columns = new GUILayoutGroup(new RectTransform(Vector2.One, padded.RectTransform), isHorizontal: true)
        {
            RelativeSpacing = 0.02f,
            Stretch = true
        };

        // Placeholder for the waterfall display (M4).
        new GUIFrame(new RectTransform(new Vector2(0.64f, 1.0f), columns.RectTransform), style: "DigitalFrameDark");

        var controls = new GUILayoutGroup(new RectTransform(new Vector2(0.34f, 1.0f), columns.RectTransform))
        {
            RelativeSpacing = 0.04f,
            Stretch = true
        };

        new GUITextBlock(new RectTransform(new Vector2(1.0f, 0.3f), controls.RectTransform),
            TextManager.Get("bloat_sonarexpanded_hydrophones"), font: GUIStyle.SubHeadingFont);

        nameBox = new GUITextBox(new RectTransform(new Vector2(1.0f, 0.32f), controls.RectTransform))
        {
            MaxTextLength = 32
        };

        var buttonRow = new GUILayoutGroup(new RectTransform(new Vector2(1.0f, 0.32f), controls.RectTransform), isHorizontal: true)
        {
            RelativeSpacing = 0.04f,
            Stretch = true
        };
        new GUIButton(new RectTransform(new Vector2(0.45f, 1.0f), buttonRow.RectTransform), TextManager.Get("bloat_sonarexpanded_save"))
        {
            Enabled = false
        };
        new GUIButton(new RectTransform(new Vector2(0.51f, 1.0f), buttonRow.RectTransform), TextManager.Get("bloat_sonarexpanded_setgain"))
        {
            Enabled = false
        };
    }
}
