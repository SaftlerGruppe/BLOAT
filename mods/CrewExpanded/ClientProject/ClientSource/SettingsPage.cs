using Barotrauma;
using CrewExpanded.Core;
using CrewExpanded.Core.Settings;
using Microsoft.Xna.Framework;

namespace CrewExpanded;

/// <summary>
/// Lays out the mod's page in the game's mod settings menu: one heading per order with a line saying what it does,
/// its settings under it in the same order for every order, and advanced tuning hidden behind a tick box at the top.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Uses the game's <c>ISettingsService.OverrideUI</c>; each setting still draws its own controls
/// (<c>ISetting.AddUI</c>), so saving, resetting and multiplayer sync stay the game's.</item>
/// <item>The game shows a setting's tooltip only on its control (tick box, slider, text box). Here every part of a
/// setting, its label included, gets it.</item>
/// <item>Whether advanced settings are shown is part of the page, not a saved setting: it lasts until the game closes.</item>
/// </list>
/// </remarks>
public static class SettingsPage
{
    private static bool showAdvanced;
    /// <summary>The tick box of the page shown last, whose callback points into this assembly.</summary>
    private static GUITickBox? advancedTickBox;

    public static void Install()
    {
        Services.Settings.OverrideUI = Build;
    }

    /// <summary>
    /// Call from <c>Dispose()</c>: the game keeps the page open after the mod is disabled from it, and nothing it keeps
    /// may point into this assembly.
    /// </summary>
    public static void Uninstall()
    {
        Services.Settings.OverrideUI = null;
        if (advancedTickBox != null) { advancedTickBox.OnSelected = null; }
        advancedTickBox = null;
    }

    private static void Build(GUIFrame content)
    {
        content.ClearChildren();

        advancedTickBox = new GUITickBox(new RectTransform((1.0f, 0.07f), content.RectTransform), Text("advanced"))
        {
            Selected = showAdvanced,
            ToolTip = Text("advanced_tooltip"),
            OnSelected = tickBox =>
            {
                showAdvanced = tickBox.Selected;
                Build(content);
                return true;
            },
        };

        foreach (SettingGroup group in SettingGroup.All)
        {
            List<SettingEntry> entries = SettingsRegistry.Entries.Where(entry => entry.Group == group).ToList();
            List<SettingEntry> basic = entries.Where(static entry => !entry.Advanced).ToList();
            List<SettingEntry> advanced = entries.Where(static entry => entry.Advanced).ToList();
            if (basic.Count == 0 && (!showAdvanced || advanced.Count == 0)) { continue; }

            Spacer(content);
            new GUITextBlock(new RectTransform((1.0f, 0.06f), content.RectTransform), group.Heading, font: GUIStyle.SubHeadingFont)
            {
                ToolTip = group.Description,
            };
            new GUITextBlock(new RectTransform((1.0f, 0.06f), content.RectTransform), group.Description,
                textColor: GUIStyle.TextColorDim, font: GUIStyle.SmallFont, wrap: true);

            foreach (SettingEntry entry in basic) { AddSetting(content, entry); }

            if (showAdvanced && advanced.Count > 0)
            {
                new GUITextBlock(new RectTransform((1.0f, 0.05f), content.RectTransform), Text("advancedheading"),
                    textColor: GUIStyle.TextColorDim, font: GUIStyle.SmallFont)
                {
                    ToolTip = Text("advanced_tooltip"),
                };
                foreach (SettingEntry entry in advanced) { AddSetting(content, entry); }
            }
        }

        content.RectTransform.RecalculateChildren(true);
        if (content.Parent is GUIListBox list) { list.RecalculateChildren(); }
    }

    /// <summary>The setting's own controls, with its tooltip on every part of them (the label too).</summary>
    private static void AddSetting(GUIFrame content, SettingEntry entry)
    {
        entry.Setting.AddUI(content);
        if (content.Children.LastOrDefault() is not GUIComponent added) { return; }
        RichString toolTip = entry.ToolTip;
        foreach (GUIComponent component in added.GetAllChildren().Prepend(added))
        {
            if (string.IsNullOrEmpty(component.ToolTip?.SanitizedValue)) { component.ToolTip = toolTip; }
        }
    }

    private static void Spacer(GUIFrame content)
    {
        new GUIFrame(new RectTransform((1.0f, 0.02f), content.RectTransform), style: null) { CanBeFocused = false };
    }

    private static LocalizedString Text(string key) => TextManager.Get($"bloat_crewexpanded_settingspage_{key}");
}
