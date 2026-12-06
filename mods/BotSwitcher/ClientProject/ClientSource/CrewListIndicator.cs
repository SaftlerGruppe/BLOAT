using Barotrauma;
using BotSwitcher.Core;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace BotSwitcher.Client;

/// <summary>
/// Renders subtle status badges and tooltip hints in Barotrauma's multiplayer crew list
/// so players can immediately see their own original character and which player controls which bot.
/// </summary>
public static class CrewListIndicator
{
    private const string BadgeUserDataTag = "bloat_botswitcher_badge";
    private const int MaxControllerNameLength = 12;

    private static readonly AccessTools.FieldRef<CrewManager, GUIListBox> CrewListRef =
        AccessTools.FieldRefAccess<CrewManager, GUIListBox>("crewList");

    private static readonly Action<GUIComponent> BaseSetCharacterComponentTooltip =
        AccessTools.MethodDelegate<Action<GUIComponent>>(
            AccessTools.Method(typeof(CrewManager), "SetCharacterComponentTooltip"));

    private static readonly Color OwnOriginalColor = new(110, 220, 255);
    private static readonly Color ControlledByYouColor = new(120, 240, 140);
    private static readonly Color ControlledByOtherColor = new(255, 190, 90);
    private static readonly Color ParkedOtherColor = new(165, 165, 165);

    private static int lastAppliedVersion = -1;
    private static ushort lastControlledId;
    private static bool lastEnabledSetting;
    private static bool isDisposing;

    public static GUIListBox? GetCrewList(CrewManager crewManager)
    {
        return CrewListRef(crewManager);
    }

    /// <summary>
    /// Refreshes badges and tooltips across all crew list rows whenever swap state,
    /// controlled character, or host settings have changed.
    /// </summary>
    public static void RefreshIfDirty(CrewManager crewManager)
    {
        if (!GameMain.IsMultiplayer) { return; }

        int currentVersion = BotSwitchClient.StateVersion;
        ushort currentControlledId = Character.Controlled?.ID ?? 0;
        bool currentEnabled = ModSettings.Enabled;

        if (currentVersion == lastAppliedVersion &&
            currentControlledId == lastControlledId &&
            currentEnabled == lastEnabledSetting)
        {
            return;
        }

        lastAppliedVersion = currentVersion;
        lastControlledId = currentControlledId;
        lastEnabledSetting = currentEnabled;

        GUIListBox? crewList = GetCrewList(crewManager);
        if (crewList?.Content == null) { return; }

        foreach (GUIComponent entry in crewList.Content.Children)
        {
            if (entry.UserData is not Character) { continue; }
            UpdateEntryVisuals(entry, refreshTooltip: true);
        }
    }

    /// <summary>
    /// Updates the badge (and optionally tooltip) for a single crew list row component.
    /// </summary>
    public static void UpdateEntryVisuals(GUIComponent? entry, bool refreshTooltip)
    {
        if (entry == null || !GameMain.IsMultiplayer || entry.UserData is not Character character) { return; }

        GUITextBlock? badge = FindBadge(entry);

        if (TryGetBadgeStyle(character, out string badgeText, out Color badgeColor))
        {
            badge ??= CreateBadge(entry);
            badge.Text = badgeText;
            badge.TextColor = badgeColor;
            badge.Visible = true;
        }
        else if (badge != null)
        {
            badge.Visible = false;
        }

        if (refreshTooltip)
        {
            // Calling vanilla SetCharacterComponentTooltip triggers our Postfix to append our hint cleanly.
            BaseSetCharacterComponentTooltip(entry);
        }
    }

    /// <summary>
    /// Appends a localized BotSwitcher status/action line to a crew list entry's existing tooltip.
    /// </summary>
    public static void AppendTooltipHint(GUIComponent? entry)
    {
        if (isDisposing || entry == null || !GameMain.IsMultiplayer || entry.UserData is not Character character) { return; }

        LocalizedString hint = GetTooltipHint(character);
        if (string.IsNullOrEmpty(hint.Value)) { return; }

        if (entry.ToolTip == null || string.IsNullOrEmpty(entry.ToolTip.SanitizedValue))
        {
            entry.ToolTip = hint;
        }
        else
        {
            entry.ToolTip = RichString.Rich($"{entry.ToolTip}\n{hint}");
        }
    }

    /// <summary>
    /// Removes all plugin-created badge components from the active crew list on plugin unload.
    /// </summary>
    public static void CleanupAllBadges()
    {
        isDisposing = true;
        lastAppliedVersion = -1;
        lastControlledId = 0;

        CrewManager? crewManager = GameMain.GameSession?.CrewManager;
        GUIListBox? crewList = crewManager != null ? GetCrewList(crewManager) : null;
        if (crewList?.Content == null) { return; }

        foreach (GUIComponent entry in crewList.Content.Children)
        {
            GUITextBlock? badge = FindBadge(entry);
            if (badge != null)
            {
                entry.RemoveChild(badge);
            }

            if (entry.UserData is Character)
            {
                BaseSetCharacterComponentTooltip(entry);
            }
        }
    }

    private static bool TryGetBadgeStyle(Character character, out string text, out Color color)
    {
        if (BotSwitchClient.IsMyOriginalCharacter(character.ID))
        {
            text = $"[{TextManager.Get("bloat_botswitcher_badge_you").Value}]";
            color = OwnOriginalColor;
            return true;
        }

        if (BotSwitchClient.IsMyControlledBot(character.ID))
        {
            text = $"[{TextManager.Get("bloat_botswitcher_badge_controlling").Value}]";
            color = ControlledByYouColor;
            return true;
        }

        if (BotSwitchClient.TryGetBotController(character.ID, out ActiveSwapEntry botSwap))
        {
            string controller = TruncateName(botSwap.ClientName);
            text = $"[{controller}]";
            color = ControlledByOtherColor;
            return true;
        }

        if (BotSwitchClient.TryGetParkedOwner(character.ID, out _))
        {
            text = $"[{TextManager.Get("bloat_botswitcher_badge_parked").Value}]";
            color = ParkedOtherColor;
            return true;
        }

        text = string.Empty;
        color = Color.White;
        return false;
    }

    private static LocalizedString GetTooltipHint(Character character)
    {
        if (BotSwitchClient.IsMyOriginalCharacter(character.ID))
        {
            return TextManager.Get("bloat_botswitcher_tooltip_return");
        }

        if (BotSwitchClient.IsMyControlledBot(character.ID))
        {
            return TextManager.Get("bloat_botswitcher_tooltip_controlling");
        }

        if (BotSwitchClient.TryGetBotController(character.ID, out ActiveSwapEntry botSwap))
        {
            return TextManager.GetWithVariable("bloat_botswitcher_tooltip_controlled_by", "[player]", botSwap.ClientName);
        }

        if (BotSwitchClient.TryGetParkedOwner(character.ID, out ActiveSwapEntry parkedSwap))
        {
            return TextManager.GetWithVariable("bloat_botswitcher_tooltip_parked_owner", "[player]", parkedSwap.ClientName);
        }

        // Free crew bot hint when switching is enabled.
        if (ModSettings.Enabled && !character.IsPlayer && !character.IsDead && !character.IsUnconscious)
        {
            return TextManager.Get("bloat_botswitcher_tooltip_click_to_control");
        }

        return LocalizedString.EmptyString;
    }

    private static GUITextBlock? FindBadge(GUIComponent entry)
    {
        foreach (GUIComponent child in entry.Children)
        {
            if (child is GUITextBlock textBlock && Equals(child.UserData, BadgeUserDataTag))
            {
                return textBlock;
            }
        }
        return null;
    }

    private static GUITextBlock CreateBadge(GUIComponent entry)
    {
        var rect = new RectTransform(new Vector2(0.55f, 0.35f), entry.RectTransform, Anchor.TopRight)
        {
            AbsoluteOffset = new Point(4, 1)
        };

        var badge = new GUITextBlock(
            rect,
            text: string.Empty,
            textColor: Color.White,
            font: GUIStyle.SmallFont,
            textAlignment: Alignment.TopRight)
        {
            UserData = BadgeUserDataTag,
            CanBeFocused = false,
            IgnoreLayoutGroups = true,
            AutoScaleHorizontal = true
        };

        return badge;
    }

    private static string TruncateName(string name)
    {
        if (string.IsNullOrEmpty(name)) { return "?"; }
        return name.Length <= MaxControllerNameLength
            ? name
            : $"{name[..(MaxControllerNameLength - 1)]}…";
    }
}
