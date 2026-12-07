using Barotrauma;
using Barotrauma.Items.Components;
using Microsoft.Xna.Framework;
using SonarExpanded.Controls;
using SonarExpanded.Display;
using SonarExpanded.Hearing;
using SonarExpanded.Naming;
using SonarExpanded.Pinging;

namespace SonarExpanded.Components;

public partial class SonarExpandedConsole
{
    // Same as vanilla's terminal UIs: rebuild the panel when the resolution changes.
    public override bool RecreateGUIOnResolutionChange => true;

    private static readonly Identifier HydrophoneUpgrade = "bloat_sonarexpanded_hydrophones".ToIdentifier();
    private const float HydrophoneUpgradeStep = 0.1f;

    /// <summary>A call heard this long ago or less still lets the contact be recognised (M6, D8).</summary>
    private const double RecentCallSeconds = 120.0;

    private GUITextBlock? beamText;
    private GUIButton? pingButton;

    /// <summary>The mouse is over the sonar's ring, and the ring is being dragged (M5, <see cref="SonarControls"/>).</summary>
    internal bool RingHover;
    internal bool RingDragging;

    /// <summary>When this client last asked for a single ping, so a slow server reply cannot be asked twice.</summary>
    internal double LastRequestTime = double.NegativeInfinity;

    /// <summary>Remembered wall outlines of this terminal's pings (M2), local to this client.</summary>
    internal WallMemory Memory { get; } = new();

    /// <summary>What this terminal's hydrophones hear (M3), local to this client.</summary>
    internal HearingModel Hearing { get; } = new();

    /// <summary>The listening waterfall (M4).</summary>
    internal Waterfall Waterfall { get; } = new();

    /// <summary>Reused blips for drawing the contact smears.</summary>
    internal List<SonarBlip> ContactBlipPool { get; } = new();

    private Sonar? sonar;

    partial void UpdateProjSpecific(float deltaTime)
    {
        sonar ??= item.GetComponent<Sonar>();
        if (sonar == null) { return; }
        // The same origin the sonar display draws from (the sub, or the transducers if it uses them).
        Memory.TrackMotion(sonar.GetTransducerPos());
    }

    /// <summary>
    /// Runs while this terminal's panel is open. Hearing only runs then: it costs nothing while nobody listens,
    /// and the waterfall simply continues when the terminal is opened again.
    /// </summary>
    public override void UpdateHUDComponentSpecific(Character character, float deltaTime, Camera cam)
    {
        sonar ??= item.GetComponent<Sonar>();
        if (sonar == null) { return; }

        Hearing.HelmSkill = character == null ? 0.0f : character.GetSkillLevel(Tags.HelmSkill) / 100.0f;
        // M7 (D12): +10% hearing range per level of our upgrade on this terminal.
        Hearing.RangeMultiplier = 1.0f + HydrophoneUpgradeStep * (item.GetUpgrade(HydrophoneUpgrade)?.Level ?? 0);
        Hearing.Update(sonar, deltaTime);
        Waterfall.Update(Hearing, sonar, deltaTime);
        UpdateBeamText();

        if (character == Character.Controlled) { SonarControls.UpdateKeys(sonar, this, deltaTime); }
        // Re-added whenever vanilla rebuilds its sonar panel (resolution change).
        pingButton = SonarControls.EnsurePingButton(sonar, this, pingButton);
        if (pingButton != null) { pingButton.Enabled = SinglePing.CanRequest(sonar, this); }
    }

    /// <summary>
    /// D5: the listening bearing, and the class and range guess of the contact under it, in the waterfall's corner.
    /// The bearing is in degrees from straight up on the display, clockwise, so the crew can call it out (M5).
    /// </summary>
    private void UpdateBeamText()
    {
        if (beamText == null || sonar == null) { return; }
        // pingDirection is in screen orientation (Y down); 000 is up.
        float degrees = MathHelper.ToDegrees(MathF.Atan2(sonar.pingDirection.X, -sonar.pingDirection.Y));
        int bearing = ((int)MathF.Round(degrees) % 360 + 360) % 360;
        string bearingText = $"{bearing:000}°";

        Contact? contact = Waterfall.BeamContact;
        if (contact == null)
        {
            beamText.Text = bearingText;
            return;
        }

        // Class hint only: no range number (user, 2026-12-07). A number here would take away the passive mode's
        // drawback; the range is read from the smear on the display, and pinged to make it sharp (D29).
        // M6 (D5, D8, D37): a species the crew knows well enough replaces the class hint, only once its call was heard.
        if (RecognisedName(contact) is string name)
        {
            beamText.Text = $"{bearingText}  {name}";
            return;
        }
        string kind = contact.IsMachine ? "machine" : contact.Mass < 30.0f ? "small" : contact.Mass < 250.0f ? "medium" : "large";
        string text = TextManager.Get($"bloat_sonarexpanded_contact_{kind}").Value;
        beamText.Text = $"{bearingText}  {text}";
    }

    /// <summary>
    /// M6 (D37): what the crew recognises the contact as. Every species heard making the contact's recent calls is a
    /// candidate (creatures that share a call are confused, like in reality), the contact's own species included.
    /// Those the crew knows at least halfway are suggested with a "?"; a single species known fully is named outright.
    /// Null if the contact has not called recently (D8) or nothing fitting is known.
    /// </summary>
    private string? RecognisedName(Contact contact)
    {
        if (contact.Source is not Character character) { return null; }
        List<string> calls = contact.RecentCallFiles(Timing.TotalTime, RecentCallSeconds);
        if (calls.Count == 0) { return null; }

        HashSet<Identifier> candidates = HearingModel.SpeciesForCalls(calls);
        candidates.Add(character.SpeciesName);
        var known = candidates
            .Select(species => (Species: species, Progress: Familiarity.Progress(species, Hearing.HelmSkill)))
            .Where(c => c.Progress >= Familiarity.SuggestShare)
            .OrderByDescending(c => c.Progress)
            .ToList();
        if (known.Count == 0) { return null; }
        if (known.Count == 1 && known[0].Progress >= 1.0f) { return Familiarity.DisplayName(known[0].Species); }
        return string.Join(" / ", known.Select(c => Familiarity.DisplayName(c.Species))) + "?";
    }

    partial void RemoveProjSpecific()
    {
        pingButton?.Parent?.RemoveChild(pingButton);
        pingButton = null;
        Waterfall.Dispose();
    }

    // Our own content inside GuiFrame. The frame also holds the game's drag bar and settings button,
    // so only this element is replaced when the panel is rebuilt.
    private GUIFrame? content;

    partial void InitProjSpecific(ContentXElement element)
    {
        CreateGUI();
    }

    /// <summary>The big view is shown instead of the default spot (the size button).</summary>
    private bool enlarged;

    /// <summary>Where the small panel was (possibly dragged by the player) while the big view is shown.</summary>
    private (Vector2 Size, Anchor Anchor, Pivot Pivot, Vector2 RelativeOffset, Point AbsoluteOffset, Point ScreenOffset)? smallLayout;

    /// <summary>The frame the layout state belongs to; the game makes a new one on a resolution change.</summary>
    private GUIFrame? layoutFrame;

    /// <summary>
    /// Switches between the default spot (ItemExtensions.xml: under the status monitor, left of the interactions
    /// panel, covering neither) and a big tall view on the left for a closer look, which covers both.
    /// </summary>
    private void ToggleSize()
    {
        if (GuiFrame == null) { return; }
        RectTransform rt = GuiFrame.RectTransform;
        if (!enlarged)
        {
            smallLayout = (rt.RelativeSize, rt.Anchor, rt.Pivot, rt.RelativeOffset, rt.AbsoluteOffset, rt.ScreenSpaceOffset);
            // x 0.07-0.37, y 0.19-0.81 of the screen: over the status monitor and the interactions panel, up to the
            // nav terminal's left edge (0.365).
            rt.RelativeSize = new Vector2(0.3f, 0.62f);
            rt.Anchor = Anchor.CenterLeft;
            rt.Pivot = Pivot.CenterLeft;
            rt.RelativeOffset = new Vector2(0.07f, 0.0f);
            rt.AbsoluteOffset = Point.Zero;
            rt.ScreenSpaceOffset = Point.Zero;
            enlarged = true;
        }
        else
        {
            if (smallLayout is { } t)
            {
                rt.RelativeSize = t.Size;
                rt.Anchor = t.Anchor;
                rt.Pivot = t.Pivot;
                rt.RelativeOffset = t.RelativeOffset;
                rt.AbsoluteOffset = t.AbsoluteOffset;
                rt.ScreenSpaceOffset = t.ScreenOffset;
            }
            enlarged = false;
        }
        CreateGUI();
    }

    /// <summary>
    /// Builds the listening panel: the waterfall on top, filling all but one row, and a row of controls underneath
    /// (the size button; the big view also shows the title). Creatures are recognised automatically (M6, D37).
    /// The PING button sits beside vanilla's sonar panel (<see cref="SonarControls.EnsurePingButton"/>).
    /// </summary>
    // Public because the publicized reference assemblies expose the protected base member as public.
    public override void CreateGUI()
    {
        if (GuiFrame == null) { return; }
        if (content != null) { GuiFrame.RemoveChild(content); }
        if (GuiFrame != layoutFrame)
        {
            // A fresh frame from the item XML: the default spot again.
            layoutFrame = GuiFrame;
            enlarged = false;
            smallLayout = null;
        }

        var padded = content = new GUIFrame(new RectTransform(GuiFrame.Rect.Size - GUIStyle.ItemFrameMargin, GuiFrame.RectTransform, Anchor.Center)
        {
            AbsoluteOffset = GUIStyle.ItemFrameOffset
        }, style: null);

        var layout = new GUILayoutGroup(new RectTransform(Vector2.One, padded.RectTransform))
        {
            RelativeSpacing = 0.02f,
            Stretch = true
        };

        // One row of controls at a fixed height, so it stays usable in the small panel; the waterfall gets the rest.
        float rowHeight = Math.Min(0.3f, GUI.IntScale(30) / (float)Math.Max(padded.Rect.Height, 1));
        var waterfallFrame = new GUIFrame(new RectTransform(new Vector2(1.0f, 1.0f - rowHeight - 0.02f), layout.RectTransform),
            style: "DigitalFrameDark");
        new GUICustomComponent(new RectTransform(new Vector2(0.97f, 0.94f), waterfallFrame.RectTransform, Anchor.Center),
            (spriteBatch, component) => Waterfall.Draw(spriteBatch, component.Rect), null)
        {
            CanBeFocused = false
        };
        beamText = new GUITextBlock(new RectTransform(new Vector2(0.97f, 0.2f), waterfallFrame.RectTransform, Anchor.TopRight),
            string.Empty, font: GUIStyle.SmallFont, textAlignment: Alignment.TopRight)
        {
            CanBeFocused = false
        };

        var controls = new GUILayoutGroup(new RectTransform(new Vector2(1.0f, rowHeight), layout.RectTransform), isHorizontal: true)
        {
            RelativeSpacing = 0.02f,
            Stretch = true
        };

        // The small panel has no room for the title; its place on the screen says what it is.
        if (enlarged)
        {
            new GUITextBlock(new RectTransform(new Vector2(0.25f, 1.0f), controls.RectTransform),
                TextManager.Get("bloat_sonarexpanded_hydrophones"), font: GUIStyle.SubHeadingFont);
        }

        // Fills the row up to the size button.
        new GUIFrame(new RectTransform(new Vector2(enlarged ? 0.47f : 0.72f, 1.0f), controls.RectTransform), style: null)
        {
            CanBeFocused = false
        };
        new GUIButton(new RectTransform(new Vector2(0.26f, 1.0f), controls.RectTransform),
            TextManager.Get(enlarged ? "bloat_sonarexpanded_shrink" : "bloat_sonarexpanded_enlarge"))
        {
            OnClicked = (_, _) =>
            {
                ToggleSize();
                return true;
            }
        };
    }
}
