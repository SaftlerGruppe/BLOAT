using Barotrauma;
using Barotrauma.Items.Components;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SonarExpanded.Components;
using SonarExpanded.Display;
using SonarExpanded.Pinging;

namespace SonarExpanded.Controls;

/// <summary>
/// M5 controls on the nav terminal's sonar display (PLAN 3.5). Vanilla, for comparison: the ring only exists while
/// the directional switch is on, and it only turns when its handle is grabbed.
/// <list type="bullet">
/// <item>The ring is always shown (dimmer while the next ping is circular) and always usable, so the bearing can be
/// set before switching to directional. It is the one bearing for the next directional ping and the waterfall.</item>
/// <item>Clicking anywhere on the ring jumps the bearing there; holding and dragging sweeps it.</item>
/// <item>Ctrl + click anywhere on the display points the bearing at that spot (e.g. at a smear). Right click is not
/// used: by default it leaves the terminal.</item>
/// <item>Keys: Ping, Toggle directional, Rotate left/right (faster with Shift).</item>
/// </list>
/// </summary>
internal static class SonarControls
{
    /// <summary>Degrees per second for the rotate keys; three times faster with Shift.</summary>
    private const float RotateSpeed = 45.0f;

    /// <summary>Keyboard part, from the console's HUD update (the terminal is open).</summary>
    public static void UpdateKeys(Sonar sonar, SonarExpandedConsole console, float deltaTime)
    {
        // No keys while typing (the name box, chat) or with the console open.
        if (GUI.KeyboardDispatcher.Subscriber != null || DebugConsole.IsOpen) { return; }

        if (KeySettings.PingHit) { SinglePing.Request(sonar, console); }
        if (KeySettings.ToggleDirectionalHit) { ToggleDirectional(sonar); }

        int turn = (KeySettings.RotateRightDown ? 1 : 0) - (KeySettings.RotateLeftDown ? 1 : 0);
        if (turn != 0)
        {
            float speed = MathHelper.ToRadians(RotateSpeed) * (PlayerInput.IsShiftDown() ? 3.0f : 1.0f);
            // Screen orientation (Y down): a larger angle turns clockwise on screen.
            float angle = MathF.Atan2(sonar.pingDirection.Y, sonar.pingDirection.X) + turn * speed * deltaTime;
            sonar.SetPingDirection(new Vector2(MathF.Cos(angle), MathF.Sin(angle)));
        }
    }

    /// <summary>Marks our PING button among the children of vanilla's sonar panel.</summary>
    private const string PingButtonTag = "bloat_sonarexpanded_pingbutton";

    /// <summary>
    /// The big round PING button (vanilla's docking-button style) just right of vanilla's sonar panel, vertically
    /// centred on it. Returns the existing button while it is still there, else builds a new one (vanilla rebuilds
    /// its panel on a resolution change).
    /// </summary>
    public static GUIButton? EnsurePingButton(Sonar sonar, SonarExpandedConsole console, GUIButton? current)
    {
        GUIComponent? panel = sonar.controlContainer;
        if (panel == null) { return current; }
        if (current != null && current.Parent == panel) { return current; }
        current?.Parent?.RemoveChild(current);

        var button = new GUIButton(new RectTransform(new Vector2(0.62f), panel.RectTransform, Anchor.CenterRight, Pivot.CenterLeft,
                scaleBasis: ScaleBasis.BothHeight)
            {
                AbsoluteOffset = new Point(GUI.IntScale(10), 0)
            },
            TextManager.Get("bloat_sonarexpanded_ping"), style: "PowerButton")
        {
            UserData = PingButtonTag,
            ToolTip = TextManager.Get("bloat_sonarexpanded_ping_tooltip"),
            OnClicked = (_, _) =>
            {
                SinglePing.Request(sonar, console);
                return true;
            }
        };
        // Same text setup as vanilla's docking button.
        button.Font = GUIStyle.SubHeadingFont;
        button.TextBlock.RectTransform.MaxSize = new Point((int)(button.Rect.Width * 0.7f), int.MaxValue);
        button.TextBlock.AutoScaleHorizontal = true;

        // The panel was (re)built, so its lever labels are vanilla's again.
        SetLeverLabels(sonar, modded: true);
        return button;
    }

    /// <summary>
    /// Names the lever after what it does now: Passive is "Manual" (pings come from the PING button), Active is
    /// "Auto" (vanilla's ping every 2 s). Only the nav terminal's panel; the texts are set on its two lamps, so
    /// the sonar monitor and the handheld sonar keep vanilla's words. <paramref name="modded"/> false puts vanilla's
    /// texts back.
    /// </summary>
    private static void SetLeverLabels(Sonar sonar, bool modded)
    {
        if (sonar.passiveTickBox == null || sonar.activeTickBox == null) { return; }
        sonar.passiveTickBox.Text = TextManager.Get(modded ? "bloat_sonarexpanded_lever_manual" : "SonarPassive");
        sonar.passiveTickBox.ToolTip = TextManager.Get(modded ? "bloat_sonarexpanded_lever_manual_tooltip" : "SonarTipPassive");
        sonar.activeTickBox.Text = TextManager.Get(modded ? "bloat_sonarexpanded_lever_auto" : "SonarActive");
        sonar.activeTickBox.ToolTip = TextManager.Get(modded ? "bloat_sonarexpanded_lever_auto_tooltip" : "SonarTipActive");
        // Vanilla scales the panel's labels to one common size; do it again for the new words.
        GUITextBlock.AutoScaleAndNormalize(sonar.textBlocksToScaleAndNormalize);
    }

    /// <summary>
    /// Takes our PING buttons out of vanilla's sonar panels when the plugin unloads (their click handlers point into
    /// this assembly), and gives the levers their vanilla labels back.
    /// </summary>
    public static void RemovePingButtons()
    {
        foreach (Sonar sonar in Sonar.SonarList)
        {
            GUIComponent? panel = sonar.controlContainer;
            if (panel == null) { continue; }
            List<GUIComponent> ours = panel.Children.Where(c => c.UserData is string tag && tag == PingButtonTag).ToList();
            foreach (GUIComponent child in ours) { panel.RemoveChild(child); }
            if (ours.Count > 0) { SetLeverLabels(sonar, modded: false); }
        }
    }

    /// <summary>Same as clicking vanilla's directional switch (its handler also tells the server).</summary>
    public static void ToggleDirectional(Sonar sonar)
    {
        GUIButton? toggle = sonar.directionalModeSwitch;
        if (toggle?.OnClicked == null) { return; }
        toggle.OnClicked(toggle, toggle.UserData);
        SoundPlayer.PlayUISound(GUISoundType.UISwitch);
    }

    /// <summary>Ring band of the display (same geometry as vanilla's <c>MouseInDirectionalPingRing</c>).</summary>
    private static bool TryGetRing(Sonar sonar, Rectangle rect, out float inner, out float outer)
    {
        inner = outer = 0.0f;
        if (sonar.directionalPingButton?[0] == null || sonar.screenBackground == null) { return false; }
        outer = rect.Width / 2.0f;
        inner = outer - sonar.directionalPingButton[0].size.X * rect.Width / sonar.screenBackground.size.X;
        return true;
    }

    /// <summary>Mouse part. Runs after vanilla's HUD update, so it can override the steering radius it set.</summary>
    [HarmonyPatch(typeof(Sonar), nameof(Sonar.UpdateHUDComponentSpecific))]
    private static class UpdateHudPatch
    {
        private static void Postfix(Sonar __instance)
        {
            SonarExpandedConsole? console = SonarDisplay.GetConsole(__instance);
            GUICustomComponent? view = __instance.sonarView;
            if (console == null || view == null || !TryGetRing(__instance, view.Rect, out float inner, out float outer)) { return; }

            Steering? steering = __instance.Item.GetComponent<Steering>();
            Vector2 centre = view.Rect.Center.ToVector2();
            Vector2 offset = PlayerInput.MousePosition - centre;
            float distance = offset.Length();
            // Same rule vanilla uses for the zoom wheel: the mouse is on the display, not on another panel over it.
            bool mouseOnDisplay = distance < outer &&
                (GUI.MouseOn == null || GUI.IsMouseOn(view) || GUI.MouseOn == steering?.GuiFrame ||
                 (steering?.GuiFrame?.IsParentOf(GUI.MouseOn) ?? false));
            bool onRing = mouseOnDisplay && distance >= inner;
            bool pointing = mouseOnDisplay && PlayerInput.IsCtrlDown();

            console.RingHover = onRing;
            if ((onRing || pointing) && PlayerInput.PrimaryMouseButtonDown()) { console.RingDragging = true; }
            if (!PlayerInput.PrimaryMouseButtonHeld()) { console.RingDragging = false; }

            if (console.RingDragging && distance > 1.0f)
            {
                Vector2 direction = offset / distance;
                if (Vector2.DistanceSquared(direction, __instance.pingDirection) > 1e-6f) { __instance.SetPingDirection(direction); }
            }

            // Don't steer the sub with this click: -1 is what vanilla uses while its ring handle is dragged. With Ctrl
            // held it is set before the click, so the click never reaches the steering.
            if (steering != null && (console.RingDragging || pointing)) { steering.SteerRadius = -1.0f; }
        }
    }

    /// <summary>
    /// Draws the ring while the directional switch is off (vanilla draws it while on), dimmed so the next ping's
    /// shape stays clear. Called from the display's draw patch.
    /// </summary>
    public static void DrawRing(SpriteBatch spriteBatch, Sonar sonar, SonarExpandedConsole console, Rectangle rect)
    {
        if (sonar.useDirectionalPing || sonar.directionalPingBackground == null || sonar.directionalPingButton == null) { return; }
        Vector2 centre = rect.Center.ToVector2();
        float scale = rect.Width / sonar.directionalPingBackground.size.X;
        sonar.directionalPingBackground.Draw(spriteBatch, centre, Color.White * 0.35f, 0.0f, scale);

        int index = console.RingDragging ? 2 : console.RingHover ? 1 : 0;
        Sprite? button = sonar.directionalPingButton[index] ?? sonar.directionalPingButton[0];
        button?.Draw(spriteBatch, centre, Color.White * 0.5f, MathUtils.VectorToAngle(sonar.pingDirection), scale);
    }
}
