using System.Globalization;
using System.Runtime.CompilerServices;
using Barotrauma;
using Barotrauma.Items.Components;
using Barotrauma.Sounds;
using EngineerExpanded.Core;
using EngineerExpanded.Simulation;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace EngineerExpanded.UI;

/// <summary>
/// Integrates EngineerExpanded directly into Barotrauma's native left-click Junction Box HUD:
/// 1. Expands the native <see cref="PowerTransfer"/> popup with skill-sensitive Multimeter displays and fuse lights
///    whenever the player carries a Multimeter in inventory.
/// 2. Attaches a matching <c>ItemUI</c>-styled Maintenance window beside <see cref="PowerTransfer.GuiFrame"/>
///    with Breaker switch, skill-scaled timed repair progress bar, looping tool sounds, and diagnostic rows.
/// </summary>
public static class JunctionBoxUi
{
    private const double MeterRefreshInterval = 0.25;
    private const float MaxWorkRange = 235.0f;

    private readonly record struct SymptomEntry(
        string Tag,
        SymptomIcons.Kind Icon,
        string Title,
        string Metric,
        float Severity01,
        Color AccentColor);

    private sealed class ActiveRepairWork
    {
        public required ushort ItemId { get; init; }
        public required RepairActionKind Action { get; init; }
        public required string Label { get; init; }
        public required string SoundTag { get; init; }
        public required float Duration { get; init; }
        public float Elapsed { get; set; }
        public SoundChannel? SoundChannel { get; set; }
    }

    private sealed class UiInstance
    {
        public required PowerTransfer PowerTransfer { get; init; }
        public required GUIFrame GuiFrame { get; init; }
        public required Point BaseSize { get; init; }
        public required int ExpandedHeight { get; init; }
        public required int RepairWidth { get; init; }

        // Extended Multimeter section inside PowerTransfer.GuiFrame
        public required GUIFrame MeterSection { get; init; }
        public required GUITickBox FuseOkLight { get; init; }
        public required GUITickBox FuseBlownLight { get; init; }
        public required GUITickBox FuseBypassLight { get; init; }
        public required GUITextBlock VoltDisplay { get; init; }
        public required GUITextBlock VoltLabel { get; init; }
        public required GUITextBlock ResDisplay { get; init; }
        public required GUITextBlock ResLabel { get; init; }
        public required GUITextBlock LeakDisplay { get; init; }
        public required GUITextBlock LeakLabel { get; init; }
        public required GUITextBlock TempDisplay { get; init; }
        public required GUITextBlock TempLabel { get; init; }
        public required GUITextBlock VoltUnit { get; init; }
        public required GUITextBlock ResUnit { get; init; }
        public required GUITextBlock LeakUnit { get; init; }
        public required GUITextBlock TempUnit { get; init; }

        // Side-by-side native ItemUI Repair Window
        public required GUIFrame RepairWindow { get; init; }
        public required GUITextBlock HeaderStatusText { get; init; }
        public required GUIButton BreakerSwitch { get; init; }
        public required GUITextBlock BreakerStateText { get; init; }
        public required GUIFrame CoverStatusFrame { get; init; }
        public required GUIButton SabotageButton { get; init; }
        public required GUITickBox CoverOpenLight { get; init; }
        public required GUIFrame CavityFrame { get; init; }
        public required GUILayoutGroup SealedCavityContent { get; init; }
        public required GUITextBlock SealedHeadlineText { get; init; }
        public required GUIListBox SymptomsList { get; init; }
        public required GUITextBlock FeedbackText { get; init; }
        public required GUIProgressBar WorkProgressBar { get; init; }
        public required GUITextBlock WorkProgressLabel { get; init; }

        public readonly List<(GUIFrame Card, string Tag)> ActiveCards = new();
        public string LastSymptomSignature = string.Empty;
        public bool? LastMultimeterVisible;
        public double LastMeterTime = double.NegativeInfinity;
        public double SelectedAtTime = double.NegativeInfinity;
        public double LastSeenHudTime = double.NegativeInfinity;
        public LanguageIdentifier PrevLanguage;
    }

    private static readonly ConditionalWeakTable<PowerTransfer, UiInstance> Instances = new();

    private static ActiveRepairWork? activeWork;
    private static string localHintMessage = string.Empty;
    private static Color localHintColor = GUIStyle.Orange;
    private static double localHintTime = double.NegativeInfinity;

    private static bool detached;

    public static void Clear()
    {
        StopActiveWork();
        localHintMessage = string.Empty;
        localHintTime = double.NegativeInfinity;
    }

    /// <summary>
    /// Gives every Junction Box its vanilla popup back when the plugin unloads: the frames belong to the game
    /// and would otherwise keep the mod's panels, whose callbacks point into the unloaded assembly.
    /// </summary>
    public static void DetachAll()
    {
        // The CreateGUI postfix may still be in place while the frames are rebuilt below.
        detached = true;
        Clear();

        foreach (KeyValuePair<PowerTransfer, UiInstance> pair in Instances.ToList())
        {
            PowerTransfer powerTransfer = pair.Key;
            if (powerTransfer.Item == null || powerTransfer.Item.Removed || powerTransfer.GuiFrame != pair.Value.GuiFrame)
            {
                continue;
            }

            powerTransfer.ReloadGuiFrame();
            powerTransfer.CreateGUI();
        }
        Instances.Clear();
    }

    public static void AttachToPowerTransfer(PowerTransfer? powerTransfer)
    {
        if (detached) { return; }
        if (powerTransfer?.GuiFrame == null || powerTransfer.guiContent == null) { return; }
        if (!ElectricalDeviceRegistry.IsManagedElectricalItem(powerTransfer.Item)) { return; }

        if (Instances.TryGetValue(powerTransfer, out UiInstance? existing) && existing.GuiFrame == powerTransfer.GuiFrame)
        {
            return;
        }

        GUIFrame guiFrame = powerTransfer.GuiFrame;
        Point margin = GUIStyle.ItemFrameMargin;
        Point frameOffset = GUIStyle.ItemFrameOffset;

        int baseW = Math.Max(guiFrame.Rect.Width, GUI.IntScale(450));
        int baseH = Math.Max(guiFrame.Rect.Height, GUI.IntScale(160));
        Point baseSize = new(baseW, baseH);

        int gap = GUI.IntScale(12);
        int expandedH = baseH + GUI.IntScale(230);
        int repairW = baseW;
        int innerW = Math.Max(100, baseW - margin.X);
        int topContentH = Math.Max(60, baseH - margin.Y);
        int ledRowH = Math.Max(GUI.IntScale(32), topContentH / 3);

        // Pin vanilla POWER / LOAD + indicator lights to top area so downward expansion leaves them untouched
        GUIComponent vanillaContent = powerTransfer.guiContent;
        vanillaContent.RectTransform.Anchor = Anchor.TopCenter;
        vanillaContent.RectTransform.Pivot = Pivot.TopCenter;
        vanillaContent.RectTransform.RelativeSize = Vector2.Zero;
        vanillaContent.RectTransform.NonScaledSize = new Point(innerW, topContentH);
        vanillaContent.RectTransform.MinSize = new Point(innerW, topContentH);
        vanillaContent.RectTransform.MaxSize = new Point(innerW, topContentH);
        vanillaContent.RectTransform.AbsoluteOffset = new Point(frameOffset.X, margin.Y / 2 + frameOffset.Y);

        // Center the paired left + right windows on screen when not manually dragged
        if (powerTransfer.GuiFrameOffset == Point.Zero && guiFrame.RectTransform.AbsoluteOffset == Point.Zero)
        {
            guiFrame.RectTransform.AbsoluteOffset = new Point(-(repairW + gap) / 2, 0);
        }

        guiFrame.RectTransform.RelativeSize = Vector2.Zero;
        guiFrame.RectTransform.NonScaledSize = baseSize;
        guiFrame.RectTransform.MinSize = baseSize;
        guiFrame.RectTransform.MaxSize = baseSize;

        // Build native Multimeter extension panel below vanilla content (shown ONLY when carrying a Multimeter)
        int meterTopY = (margin.Y / 2 + frameOffset.Y) + topContentH + GUI.IntScale(6);
        int meterH = Math.Max(80, expandedH - meterTopY - margin.Y / 2);

        var meterSection = new GUIFrame(
            new RectTransform(new Point(innerW, meterH), guiFrame.RectTransform, Anchor.TopCenter, Pivot.TopCenter)
            {
                AbsoluteOffset = new Point(frameOffset.X, meterTopY),
                MinSize = new Point(innerW, meterH),
                MaxSize = new Point(innerW, meterH),
            },
            style: null)
        {
            CanBeFocused = false,
            Visible = false,
        };

        var meterLayout = new GUILayoutGroup(new RectTransform(Vector2.One, meterSection.RectTransform))
        {
            Stretch = true,
            AbsoluteSpacing = GUI.IntScale(5),
        };

        new GUIFrame(new RectTransform(new Vector2(1.0f, 0.0f), meterLayout.RectTransform)
        {
            MinSize = new Point(0, 2),
            MaxSize = new Point(int.MaxValue, 2),
        }, style: "HorizontalLine")
        {
            CanBeFocused = false,
        };

        new GUITextBlock(new RectTransform(new Vector2(1.0f, 0.0f), meterLayout.RectTransform)
        {
            MinSize = new Point(0, GUI.IntScale(20)),
            MaxSize = new Point(int.MaxValue, GUI.IntScale(22)),
        }, Texts.Get("ui_multimeter"), textColor: GUIStyle.TextColorBright, font: GUIStyle.SubHeadingFont, textAlignment: Alignment.CenterLeft)
        {
            AutoScaleHorizontal = true,
            CanBeFocused = false,
        };

        // Mirror PowerTransfer.CreateDefaultPowerUI's exact 0.40f Left / 0.58f Right split
        var meterBody = new GUIFrame(new RectTransform(new Vector2(1.0f, 1.0f), meterLayout.RectTransform), style: null)
        {
            CanBeFocused = false,
        };

        // Exact same height/Anchor.CenterLeft/Stretch=true/0.33f layout as PowerTransfer.CreateDefaultPowerUI lightsArea
        var fuseLightsCol = new GUILayoutGroup(
            new RectTransform(new Vector2(0.40f, 0.0f), meterBody.RectTransform, Anchor.CenterLeft)
            {
                MinSize = new Point(0, topContentH),
                MaxSize = new Point(int.MaxValue, topContentH),
            })
        {
            Stretch = true,
        };

        var fuseOkLight = GUI.CreateIndicatorLight(
            new RectTransform(new Vector2(1.0f, 0.33f), fuseLightsCol.RectTransform),
            "IndicatorLightGreen", Texts.Get("ui_fuse_ok"), Texts.Get("ui_fuse_ok_tooltip"));
        var fuseBlownLight = GUI.CreateIndicatorLight(
            new RectTransform(new Vector2(1.0f, 0.33f), fuseLightsCol.RectTransform),
            "IndicatorLightRed", Texts.Get("ui_fuse_blown"), Texts.Get("ui_fuse_blown_tooltip"));
        var fuseBypassLight = GUI.CreateIndicatorLight(
            new RectTransform(new Vector2(1.0f, 0.33f), fuseLightsCol.RectTransform),
            "IndicatorLightYellow", Texts.Get("ui_fuse_bypassed"), Texts.Get("ui_fuse_bypassed_tooltip"));

        var lcdCol = new GUILayoutGroup(new RectTransform(new Vector2(0.58f, 1.0f), meterBody.RectTransform, Anchor.CenterRight))
        {
            Stretch = true,
            AbsoluteSpacing = GUI.IntScale(4),
        };

        GUITextBlock voltDisplay = GUI.CreateDigitalDisplay(
            new RectTransform(new Vector2(1.0f, 0.25f), lcdCol.RectTransform),
            out GUITextBlock voltLabel, out GUITextBlock voltUnit,
            Texts.Get("ui_volt"), "%", Texts.Get("ui_volt_tooltip"), GUIStyle.SubHeadingFont);

        GUITextBlock resDisplay = GUI.CreateDigitalDisplay(
            new RectTransform(new Vector2(1.0f, 0.25f), lcdCol.RectTransform),
            out GUITextBlock resLabel, out GUITextBlock resUnit,
            Texts.Get("ui_res"), Texts.Get("ui_res_unit"), Texts.Get("ui_res_tooltip"), GUIStyle.SubHeadingFont);

        GUITextBlock leakDisplay = GUI.CreateDigitalDisplay(
            new RectTransform(new Vector2(1.0f, 0.25f), lcdCol.RectTransform),
            out GUITextBlock leakLabel, out GUITextBlock leakUnit,
            Texts.Get("ui_leak"), "mA", Texts.Get("ui_leak_tooltip"), GUIStyle.SubHeadingFont);

        GUITextBlock tempDisplay = GUI.CreateDigitalDisplay(
            new RectTransform(new Vector2(1.0f, 0.25f), lcdCol.RectTransform),
            out GUITextBlock tempLabel, out GUITextBlock tempUnit,
            Texts.Get("ui_temp"), "°C", Texts.Get("ui_temp_tooltip"), GUIStyle.SubHeadingFont);

        int uniformUnitW = Math.Max(
            GUI.IntScale(36),
            new[] { voltUnit, resUnit, leakUnit, tempUnit }.Max(static u => u.RectTransform.MinSize.X));
        foreach (GUITextBlock unit in new[] { voltUnit, resUnit, leakUnit, tempUnit })
        {
            unit.RectTransform.RelativeSize = Vector2.Zero;
            unit.RectTransform.MinSize = new Point(uniformUnitW, 0);
            unit.RectTransform.MaxSize = new Point(uniformUnitW, int.MaxValue);
            unit.TextAlignment = Alignment.CenterLeft;
        }

        GUITextBlock.AutoScaleAndNormalize(voltLabel, resLabel, leakLabel, tempLabel);
        GUITextBlock.AutoScaleAndNormalize(true, true, voltDisplay, resDisplay, leakDisplay, tempDisplay);
        GUITextBlock.AutoScaleAndNormalize(voltUnit, resUnit, leakUnit, tempUnit);

        // Side-by-side Repair Window: Anchor.TopRight negates AbsoluteOffset.X in RectTransform, so use -gap
        var repairWindow = new GUIFrame(
            new RectTransform(new Point(repairW, expandedH), guiFrame.RectTransform, Anchor.TopRight, Pivot.TopLeft)
            {
                AbsoluteOffset = new Point(-gap, 0),
                MinSize = new Point(repairW, expandedH),
                MaxSize = new Point(repairW, expandedH),
            },
            style: "ItemUI")
        {
            CanBeFocused = true,
        };

        var repairContent = new GUILayoutGroup(
            new RectTransform(repairWindow.Rect.Size - margin, repairWindow.RectTransform, Anchor.Center)
            {
                AbsoluteOffset = frameOffset,
            })
        {
            Stretch = true,
            AbsoluteSpacing = GUI.IntScale(6),
            CanBeFocused = true,
        };

        // Repair Row 1: Header & Live/Wet Status
        var repairHeader = new GUILayoutGroup(new RectTransform(new Vector2(1.0f, 0.0f), repairContent.RectTransform)
        {
            MinSize = new Point(0, GUI.IntScale(24)),
            MaxSize = new Point(int.MaxValue, GUI.IntScale(24)),
        }, isHorizontal: true, childAnchor: Anchor.CenterLeft)
        {
            Stretch = true,
        };

        new GUITextBlock(new RectTransform(new Vector2(0.55f, 1.0f), repairHeader.RectTransform),
            Texts.Get("ui_maintenance"), textColor: GUIStyle.TextColorBright, font: GUIStyle.SubHeadingFont, textAlignment: Alignment.CenterLeft)
        {
            AutoScaleHorizontal = true,
            CanBeFocused = false,
        };

        var headerStatusText = new GUITextBlock(new RectTransform(new Vector2(0.45f, 1.0f), repairHeader.RectTransform),
            Texts.Get("ui_live"), textColor: GUIStyle.Orange, font: GUIStyle.SubHeadingFont, textAlignment: Alignment.CenterRight)
        {
            AutoScaleHorizontal = true,
            CanBeFocused = false,
        };

        new GUIFrame(new RectTransform(new Vector2(1.0f, 0.0f), repairContent.RectTransform)
        {
            MinSize = new Point(0, 2),
            MaxSize = new Point(int.MaxValue, 2),
        }, style: "HorizontalLine")
        {
            CanBeFocused = false,
        };

        // Repair Row 2: Breaker Toggle Switch + Cover Indicator Light
        int controlsH = ledRowH + GUI.IntScale(4);
        var controlsRow = new GUILayoutGroup(new RectTransform(new Vector2(1.0f, 0.0f), repairContent.RectTransform)
        {
            MinSize = new Point(0, controlsH),
            MaxSize = new Point(int.MaxValue, controlsH),
        }, isHorizontal: true, childAnchor: Anchor.CenterLeft)
        {
            Stretch = true,
            AbsoluteSpacing = GUI.IntScale(8),
        };

        var breakerGroup = new GUILayoutGroup(new RectTransform(new Vector2(0.47f, 1.0f), controlsRow.RectTransform),
            isHorizontal: true, childAnchor: Anchor.CenterLeft)
        {
            Stretch = true,
            AbsoluteSpacing = GUI.IntScale(8),
            ToolTip = Texts.Get("ui_breaker_tooltip"),
        };

        ushort targetItemId = powerTransfer.Item.ID;
        var breakerSwitch = new GUIButton(
            new RectTransform(new Point(GUI.IntScale(58), GUI.IntScale(32)), breakerGroup.RectTransform),
            style: "SwitchHorizontal")
        {
            ClickSound = GUISoundType.UISwitch,
            ToolTip = Texts.Get("ui_breaker_tooltip"),
            OnClicked = (_, _) =>
            {
                if (activeWork == null)
                {
                    Plugin.SendActionRequest(targetItemId, RepairActionKind.ToggleBreaker);
                }
                return true;
            },
        };

        var breakerStateText = new GUITextBlock(new RectTransform(new Vector2(0.60f, 1.0f), breakerGroup.RectTransform),
            Texts.Get("ui_breaker_on"), textColor: GUIStyle.Orange, font: GUIStyle.SubHeadingFont, textAlignment: Alignment.CenterLeft)
        {
            AutoScaleHorizontal = true,
            CanBeFocused = false,
        };

        new GUIFrame(new RectTransform(new Vector2(0.0f, 0.80f), controlsRow.RectTransform)
        {
            MinSize = new Point(2, 0),
            MaxSize = new Point(2, int.MaxValue),
        }, style: "VerticalLine")
        {
            CanBeFocused = false,
        };

        var coverStatusFrame = new GUIFrame(new RectTransform(new Vector2(0.50f, 1.0f), controlsRow.RectTransform), style: null)
        {
            CanBeFocused = true,
            ToolTip = Texts.Get("ui_cover_tooltip"),
        };
        var coverOpenLight = GUI.CreateIndicatorLight(
            new RectTransform(new Vector2(1.0f, 0.0f), coverStatusFrame.RectTransform, Anchor.CenterLeft)
            {
                MinSize = new Point(0, ledRowH),
                MaxSize = new Point(int.MaxValue, ledRowH),
            },
            "IndicatorLightYellow", Texts.Get("ui_cover_sealed"), Texts.Get("ui_cover_tooltip"));

        NormalizeAllIndicatorLights(powerTransfer, fuseOkLight, fuseBlownLight, fuseBypassLight, coverOpenLight);

        new GUIFrame(new RectTransform(new Vector2(1.0f, 0.0f), repairContent.RectTransform)
        {
            MinSize = new Point(0, 2),
            MaxSize = new Point(int.MaxValue, 2),
        }, style: "HorizontalLine")
        {
            CanBeFocused = false,
        };

        // Repair Row 3: Recessed InnerFrameDark Cavity (fills remaining space cleanly without overflow)
        var cavityFrame = new GUIFrame(new RectTransform(new Vector2(1.0f, 1.0f), repairContent.RectTransform), style: "InnerFrameDark")
        {
            CanBeFocused = true,
        };

        var sealedCavityContent = new GUILayoutGroup(
            new RectTransform(new Vector2(0.86f, 0.78f), cavityFrame.RectTransform, Anchor.Center),
            childAnchor: Anchor.Center)
        {
            Stretch = false,
            AbsoluteSpacing = GUI.IntScale(10),
            CanBeFocused = false,
        };

        Item targetItem = powerTransfer.Item;
        new GUICustomComponent(new RectTransform(new Point(GUI.IntScale(72), GUI.IntScale(72)), sealedCavityContent.RectTransform),
            (sb, comp) => DrawDevicePreviewSprite(sb, comp.Rect, targetItem), null)
        {
            CanBeFocused = false,
        };

        var sealedHeadlineText = new GUITextBlock(new RectTransform(new Vector2(1.0f, 0.0f), sealedCavityContent.RectTransform)
        {
            MinSize = new Point(0, GUI.IntScale(24)),
        }, Texts.Get("ui_housing_sealed"), textColor: GUIStyle.TextColorBright, font: GUIStyle.SubHeadingFont, textAlignment: Alignment.Center)
        {
            AutoScaleHorizontal = true,
            CanBeFocused = false,
        };

        var symptomsList = new GUIListBox(new RectTransform(new Vector2(0.95f, 0.92f), cavityFrame.RectTransform, Anchor.Center), style: null)
        {
            Spacing = GUI.IntScale(5),
            ScrollBarVisible = true,
            Visible = false,
        };

        // Traitors only, and only with the housing open. It takes the place of the game's own sabotage
        // button, which sits in the repair interface that is hidden on managed boxes.
        var sabotageButton = new GUIButton(
            new RectTransform(new Vector2(0.34f, 0.0f), cavityFrame.RectTransform, Anchor.BottomRight)
            {
                MinSize = new Point(0, GUI.IntScale(22)),
                AbsoluteOffset = new Point(GUI.IntScale(6), GUI.IntScale(6)),
            },
            Texts.Get("ui_sabotage"), style: "GUIButtonSmall")
        {
            ToolTip = Texts.Get("ui_sabotage_tooltip"),
            Visible = false,
            OnClicked = (_, _) =>
            {
                if (activeWork == null && Character.Controlled is Character saboteur
                    && ElectricalDeviceRegistry.TryGet(targetItem, out ElectricalDeviceState targetState))
                {
                    BeginAction(targetItem, targetState, saboteur, RepairActionKind.Sabotage);
                }
                return true;
            },
        };

        // Repair Row 4: Footer slot holding FeedbackText OR active timed DeviceProgressBar
        int footerH = GUI.IntScale(24);
        var footerSlot = new GUIFrame(new RectTransform(new Vector2(1.0f, 0.0f), repairContent.RectTransform)
        {
            MinSize = new Point(0, footerH),
            MaxSize = new Point(int.MaxValue, footerH),
        }, style: null)
        {
            CanBeFocused = false,
        };

        var feedbackText = new GUITextBlock(new RectTransform(Vector2.One, footerSlot.RectTransform),
            string.Empty, textColor: GUIStyle.TextColorNormal, font: GUIStyle.SmallFont, textAlignment: Alignment.CenterLeft)
        {
            AutoScaleHorizontal = true,
            CanBeFocused = false,
        };

        var workProgressBar = new GUIProgressBar(new RectTransform(Vector2.One, footerSlot.RectTransform),
            color: GUIStyle.Green, barSize: 0.0f, style: "DeviceProgressBar")
        {
            Visible = false,
            CanBeFocused = false,
        };
        var workProgressLabel = new GUITextBlock(new RectTransform(Vector2.One, workProgressBar.RectTransform),
            string.Empty, textColor: GUIStyle.TextColorBright, font: GUIStyle.SmallFont, textAlignment: Alignment.Center)
        {
            AutoScaleHorizontal = true,
            CanBeFocused = false,
            IgnoreLayoutGroups = true,
        };

        var instance = new UiInstance
        {
            PowerTransfer = powerTransfer,
            GuiFrame = guiFrame,
            BaseSize = baseSize,
            ExpandedHeight = expandedH,
            RepairWidth = repairW,
            MeterSection = meterSection,
            FuseOkLight = fuseOkLight,
            FuseBlownLight = fuseBlownLight,
            FuseBypassLight = fuseBypassLight,
            VoltDisplay = voltDisplay,
            VoltLabel = voltLabel,
            ResDisplay = resDisplay,
            ResLabel = resLabel,
            LeakDisplay = leakDisplay,
            LeakLabel = leakLabel,
            TempDisplay = tempDisplay,
            TempLabel = tempLabel,
            VoltUnit = voltUnit,
            ResUnit = resUnit,
            LeakUnit = leakUnit,
            TempUnit = tempUnit,
            RepairWindow = repairWindow,
            HeaderStatusText = headerStatusText,
            BreakerSwitch = breakerSwitch,
            SabotageButton = sabotageButton,
            BreakerStateText = breakerStateText,
            CoverStatusFrame = coverStatusFrame,
            CoverOpenLight = coverOpenLight,
            CavityFrame = cavityFrame,
            SealedCavityContent = sealedCavityContent,
            SealedHeadlineText = sealedHeadlineText,
            SymptomsList = symptomsList,
            FeedbackText = feedbackText,
            WorkProgressBar = workProgressBar,
            WorkProgressLabel = workProgressLabel,
            PrevLanguage = GameSettings.CurrentConfig.Language,
        };

        // Last non-focusable child renders subtle drag-and-drop border highlights over the cavity
        new GUICustomComponent(new RectTransform(Vector2.One, repairWindow.RectTransform),
            (sb, _) => DrawDragHighlights(sb, instance), null)
        {
            CanBeFocused = false,
            IgnoreLayoutGroups = true,
        };

        Instances.AddOrUpdate(powerTransfer, instance);
    }

    public static void UpdatePowerTransferHud(PowerTransfer? powerTransfer, Character? character, float deltaTime)
    {
        if (detached || powerTransfer?.GuiFrame == null || character == null) { return; }
        if (!ElectricalDeviceRegistry.TryGet(powerTransfer.Item, out ElectricalDeviceState state)) { return; }

        if (!Instances.TryGetValue(powerTransfer, out UiInstance? ui) || ui.GuiFrame != powerTransfer.GuiFrame)
        {
            AttachToPowerTransfer(powerTransfer);
            if (!Instances.TryGetValue(powerTransfer, out ui)) { return; }
        }

        double now = Timing.TotalTime;
        if ((now - ui.LastSeenHudTime) > 0.45)
        {
            ui.SelectedAtTime = now;
        }
        ui.LastSeenHudTime = now;

        UpdateActiveWork(ui, powerTransfer.Item, character, deltaTime);

        bool hasMultimeter = HasMultimeterInInventory(character);
        bool live = SafetyAndRepair.IsLive(powerTransfer.Item, state);
        float skill = character.GetSkillLevel(ItemIds.ElectricalSkill);
        float skill01 = Math.Clamp(skill / 100.0f, 0f, 1f);

        // Permanently auto-update Multimeter values while carried in inventory
        if (hasMultimeter && (now - ui.LastMeterTime) >= MeterRefreshInterval)
        {
            ui.LastMeterTime = now;
            float liveVoltage = live ? powerTransfer.Voltage : 0f;
            state.ComputeReadings(skill01, liveVoltage);
        }

        ApplyFrameExpansion(ui, hasMultimeter);
        RefreshMultimeterSection(ui, state, hasMultimeter, skill01, now);
        RefreshRepairWindow(ui, powerTransfer.Item, state, character, hasMultimeter, skill, live);
    }

    public static bool TryHandleItemDrop(Item selectedItem, Item draggedItem, Vector2 mousePos)
    {
        PowerTransfer? pt = selectedItem.GetComponent<PowerTransfer>();
        if (pt == null || !Instances.TryGetValue(pt, out UiInstance? ui) || ui.GuiFrame != pt.GuiFrame)
        {
            return false;
        }

        if (!ui.RepairWindow.Rect.Contains(mousePos) && !ui.GuiFrame.Rect.Contains(mousePos))
        {
            return false;
        }

        if (Character.Controlled is not Character character || !ElectricalDeviceRegistry.TryGet(selectedItem, out ElectricalDeviceState state))
        {
            return false;
        }

        if (activeWork != null)
        {
            SetLocalHint(Texts.Get("ui_busy"), GUIStyle.Orange);
            return true;
        }

        string? hoveredCardTag = FindHoveredSymptomTag(ui, mousePos);
        bool onCoverStrip = ui.CoverStatusFrame.Rect.Contains(mousePos);
        Identifier id = draggedItem.Prefab.Identifier;

        if (!state.HousingOpen)
        {
            if (IsScrewdriver(draggedItem))
            {
                BeginAction(selectedItem, state, character, RepairActionKind.OpenHousing);
            }
            else
            {
                SetLocalHint(Texts.Get("msg_cover_sealed"), GUIStyle.Orange);
            }
            return true;
        }

        if (id == ItemIds.Multimeter)
        {
            BeginAction(selectedItem, state, character, RepairActionKind.ProbeMultimeter);
        }
        else if (id == ItemIds.DryingSpray)
        {
            BeginAction(selectedItem, state, character, RepairActionKind.DryMoisture);
        }
        else if (id == ItemIds.SteelWool)
        {
            BeginAction(selectedItem, state, character, RepairActionKind.CleanCorrosion);
        }
        else if (id == ItemIds.Fuse)
        {
            BeginAction(selectedItem, state, character, RepairActionKind.ReplaceFuse);
        }
        else if (id == ItemIds.ElectricalTape)
        {
            BeginAction(selectedItem, state, character, RepairActionKind.TapeInsulation);
        }
        else if (id == ItemIds.Capacitor)
        {
            BeginAction(selectedItem, state, character, RepairActionKind.ReplaceCapacitor);
        }
        else if (id == ItemIds.Wire || id == ItemIds.Copper)
        {
            if (hoveredCardTag == "fuse")
            {
                BeginAction(selectedItem, state, character, RepairActionKind.BypassFuse);
            }
            else if (hoveredCardTag is "insulation" or "tape")
            {
                BeginAction(selectedItem, state, character, RepairActionKind.RewireInsulation);
            }
            else if (state.FuseBlown && state.InsulationDamage < 0.15f)
            {
                BeginAction(selectedItem, state, character, RepairActionKind.BypassFuse);
            }
            else if (state.InsulationDamage >= 0.15f)
            {
                BeginAction(selectedItem, state, character, RepairActionKind.RewireInsulation);
            }
            else if (state.FuseBlown)
            {
                BeginAction(selectedItem, state, character, RepairActionKind.BypassFuse);
            }
            else
            {
                SetLocalHint(Texts.Get("ui_no_wire_fault"), GUIStyle.Orange);
            }
        }
        else if (IsScrewdriver(draggedItem))
        {
            if (onCoverStrip)
            {
                BeginAction(selectedItem, state, character, RepairActionKind.CloseHousing);
            }
            else if (hoveredCardTag == "loose")
            {
                BeginAction(selectedItem, state, character, RepairActionKind.TightenTerminal);
            }
            else if (hoveredCardTag == "nominal" && state.IsHealthyForTuning)
            {
                BeginAction(selectedItem, state, character, RepairActionKind.FineTune);
            }
            else if (state.LooseTerminal >= 0.05f)
            {
                BeginAction(selectedItem, state, character, RepairActionKind.TightenTerminal);
            }
            else
            {
                BeginAction(selectedItem, state, character, RepairActionKind.CloseHousing);
            }
        }
        else if (id == ItemIds.SolderingIron)
        {
            BeginAction(selectedItem, state, character, RepairActionKind.ReflowSolder);
        }
        else
        {
            SetLocalHint(Texts.Get("ui_item_not_applicable", "[item]", draggedItem.Name), GUIStyle.Orange);
        }

        return true;
    }

    private static void BeginAction(Item item, ElectricalDeviceState state, Character character, RepairActionKind action)
    {
        if (!SafetyAndRepair.CanStartAction(item, character, action, out string reason))
        {
            SetLocalHint(Texts.Get(reason), GUIStyle.Orange);
            return;
        }

        float duration = SafetyAndRepair.GetActionDuration(action, character, item, state);
        if (duration <= 0.05f)
        {
            Plugin.SendActionRequest(item.ID, action);
            return;
        }

        string soundTag = action is RepairActionKind.ReplaceFuse
            or RepairActionKind.BypassFuse
            or RepairActionKind.TapeInsulation
            or RepairActionKind.ReflowSolder
            or RepairActionKind.ReplaceCapacitor
            or RepairActionKind.RewireInsulation
            ? "rewire"
            : "repair";

        activeWork = new ActiveRepairWork
        {
            ItemId = item.ID,
            Action = action,
            Label = FormatWorkLabel(action),
            SoundTag = soundTag,
            Duration = duration,
            Elapsed = 0f,
            SoundChannel = SoundPlayer.PlaySound(soundTag, item.WorldPosition, hullGuess: item.CurrentHull),
        };
    }

    private static void UpdateActiveWork(UiInstance ui, Item item, Character character, float deltaTime)
    {
        if (activeWork == null)
        {
            ui.WorkProgressBar.Visible = false;
            ui.FeedbackText.Visible = true;
            return;
        }

        bool valid = activeWork.ItemId == item.ID
            && !character.Removed
            && !character.IsDead
            && !character.IsIncapacitated
            && character.Stun <= 0.05f
            && character.SelectedItem == item
            && Vector2.DistanceSquared(character.WorldPosition, item.WorldPosition) <= MaxWorkRange * MaxWorkRange;

        if (!valid)
        {
            StopActiveWork();
            ui.WorkProgressBar.Visible = false;
            ui.FeedbackText.Visible = true;
            return;
        }

        if (activeWork.SoundChannel == null || !activeWork.SoundChannel.IsPlaying)
        {
            activeWork.SoundChannel = SoundPlayer.PlaySound(activeWork.SoundTag, item.WorldPosition, hullGuess: item.CurrentHull);
        }

        activeWork.Elapsed += Math.Max(0f, deltaTime);
        float progress = Math.Clamp(activeWork.Elapsed / Math.Max(0.1f, activeWork.Duration), 0f, 1f);

        ui.WorkProgressBar.Visible = true;
        ui.WorkProgressBar.BarSize = progress;
        ui.WorkProgressBar.Color = ToolBox.GradientLerp(progress, GUIStyle.Orange, GUIStyle.Green);
        ui.WorkProgressLabel.Text = activeWork.Label;
        ui.FeedbackText.Visible = false;

        if (activeWork.Elapsed >= activeWork.Duration)
        {
            ushort completedItemId = activeWork.ItemId;
            RepairActionKind completedAction = activeWork.Action;
            StopActiveWork();
            ui.WorkProgressBar.Visible = false;
            ui.FeedbackText.Visible = true;
            Plugin.SendActionRequest(completedItemId, completedAction);
        }
    }

    private static void StopActiveWork()
    {
        if (activeWork?.SoundChannel != null)
        {
            activeWork.SoundChannel.FadeOutAndDispose();
            activeWork.SoundChannel = null;
        }
        activeWork = null;
    }

    private static string FormatWorkLabel(RepairActionKind action)
    {
        string label = Texts.Get($"work_{action.ToString().ToLowerInvariant()}");
        return string.IsNullOrEmpty(label) ? Texts.Get("work_generic") : label;
    }

    private static void NormalizeAllIndicatorLights(
        PowerTransfer pt,
        GUITickBox fuseOk,
        GUITickBox fuseBlown,
        GUITickBox fuseBypass,
        GUITickBox coverOpen)
    {
        var blocks = new List<GUITextBlock>
        {
            fuseOk.TextBlock,
            fuseBlown.TextBlock,
            fuseBypass.TextBlock,
            coverOpen.TextBlock,
        };

        if (pt.powerIndicator?.TextBlock != null) { blocks.Add(pt.powerIndicator.TextBlock); }
        if (pt.highVoltageIndicator?.TextBlock != null) { blocks.Add(pt.highVoltageIndicator.TextBlock); }
        if (pt.lowVoltageIndicator?.TextBlock != null) { blocks.Add(pt.lowVoltageIndicator.TextBlock); }

        GUITextBlock.AutoScaleAndNormalize(blocks);
    }

    private static void ApplyFrameExpansion(UiInstance ui, bool hasMultimeter)
    {
        if (ui.LastMultimeterVisible == hasMultimeter) { return; }
        ui.LastMultimeterVisible = hasMultimeter;

        Point targetSize = hasMultimeter
            ? new Point(ui.BaseSize.X, ui.ExpandedHeight)
            : ui.BaseSize;

        ui.GuiFrame.RectTransform.RelativeSize = Vector2.Zero;
        ui.GuiFrame.RectTransform.NonScaledSize = targetSize;
        ui.GuiFrame.RectTransform.MinSize = targetSize;
        ui.GuiFrame.RectTransform.MaxSize = targetSize;
        ui.MeterSection.Visible = hasMultimeter;
        ui.GuiFrame.RectTransform.RecalculateChildren(true, true);
    }

    private static void RefreshMultimeterSection(UiInstance ui, ElectricalDeviceState state, bool hasMultimeter, float skill01, double now)
    {
        if (!hasMultimeter) { return; }

        bool blink = now % 0.5 < 0.25;
        ui.FuseOkLight.Selected = !state.FuseBlown && !state.FuseBypassed;
        ui.FuseBlownLight.Selected = state.FuseBlown && blink;
        ui.FuseBypassLight.Selected = state.FuseBypassed;

        if (state.LastReadings is not MultimeterReadings r)
        {
            ui.VoltDisplay.Text = "0";
            ui.ResDisplay.Text = "0.2";
            ui.LeakDisplay.Text = "0";
            ui.TempDisplay.Text = ((int)MathF.Round(state.TemperatureCelsius)).ToString(CultureInfo.InvariantCulture);
            return;
        }

        // Low-skill Multimeter settling delay & probe wobble when first opening the HUD
        float settleDuration = MathHelper.Lerp(1.8f, 0.25f, skill01);
        float elapsed = (float)(now - ui.SelectedAtTime);
        float settleFactor = elapsed < settleDuration ? Math.Clamp(1.0f - elapsed / settleDuration, 0f, 1f) : 0f;

        float displayVolt = r.VoltagePercent;
        float displayRes = r.ResistanceOhms;
        float displayLeak = r.LeakageMilliamps;
        float displayTemp = r.TemperatureCelsius;

        if (displayVolt > 1f && r.VoltageJitter > 4.0f)
        {
            displayVolt = Math.Max(0f, displayVolt + MathF.Sin((float)now * 14.0f) * r.VoltageJitter * 0.55f);
        }

        if (settleFactor > 0.01f)
        {
            float t = (float)now;
            displayVolt = Math.Max(0f, displayVolt + MathF.Sin(t * 21.0f) * 18.0f * settleFactor);
            displayRes = Math.Max(0.1f, displayRes + MathF.Cos(t * 17.0f) * Math.Max(1.5f, displayRes * 0.35f) * settleFactor);
            displayLeak = Math.Max(0f, displayLeak + MathF.Sin(t * 19.0f) * Math.Max(12f, displayLeak * 0.3f) * settleFactor);
            displayTemp = Math.Max(20f, displayTemp + MathF.Cos(t * 13.0f) * 7.0f * settleFactor);
        }

        ui.VoltDisplay.Text = Math.Clamp((int)MathF.Round(displayVolt), 0, 999).ToString(CultureInfo.InvariantCulture);
        ui.ResDisplay.Text = displayRes.ToString("0.0", CultureInfo.InvariantCulture);
        ui.LeakDisplay.Text = ((int)MathF.Round(displayLeak)).ToString(CultureInfo.InvariantCulture);
        ui.TempDisplay.Text = ((int)MathF.Round(displayTemp)).ToString(CultureInfo.InvariantCulture);

        ui.VoltLabel.TextColor = r.VoltageJitter > 5.0f ? GUIStyle.Orange : GUIStyle.TextColorBright;
        ui.ResLabel.TextColor = r.ResistanceOhms >= 15.0f ? GUIStyle.Orange : (r.ResistanceOhms >= 4.0f ? Color.Yellow : GUIStyle.TextColorBright);
        ui.LeakLabel.TextColor = r.LeakageMilliamps >= 150f ? GUIStyle.Red : (r.LeakageMilliamps >= 10f ? GUIStyle.Orange : GUIStyle.TextColorBright);
        ui.TempLabel.TextColor = r.TemperatureCelsius >= 95f ? GUIStyle.Red : (r.TemperatureCelsius >= 75f ? GUIStyle.Orange : GUIStyle.TextColorBright);

        if (ui.PrevLanguage != GameSettings.CurrentConfig.Language)
        {
            NormalizeAllIndicatorLights(ui.PowerTransfer, ui.FuseOkLight, ui.FuseBlownLight, ui.FuseBypassLight, ui.CoverOpenLight);
            GUITextBlock.AutoScaleAndNormalize(ui.VoltLabel, ui.ResLabel, ui.LeakLabel, ui.TempLabel);
            GUITextBlock.AutoScaleAndNormalize(ui.VoltUnit, ui.ResUnit, ui.LeakUnit, ui.TempUnit);
            ui.PrevLanguage = GameSettings.CurrentConfig.Language;
        }
    }

    private static void RefreshRepairWindow(
        UiInstance ui,
        Item item,
        ElectricalDeviceState state,
        Character character,
        bool hasMultimeter,
        float skill,
        bool live)
    {
        var tags = new List<string> { live ? Texts.Get("ui_live") : Texts.Get("ui_isolated") };
        if (item.InWater || character.InWater) { tags.Add(Texts.Get("ui_wet")); }
        if (state.FineTunedBonus > 0.10f) { tags.Add(Texts.Get("ui_tuned")); }
        ui.HeaderStatusText.Text = string.Join(" | ", tags);
        ui.HeaderStatusText.TextColor = live ? GUIStyle.Orange : GUIStyle.Green;

        ui.BreakerSwitch.Selected = !state.BreakerOff;
        ui.BreakerStateText.Text = state.BreakerOff ? Texts.Get("ui_breaker_off") : Texts.Get("ui_breaker_on");
        ui.BreakerStateText.TextColor = state.BreakerOff ? GUIStyle.Green : GUIStyle.Orange;

        ui.SabotageButton.Visible = state.HousingOpen && Character.Controlled is { IsTraitor: true };
        ui.SabotageButton.Enabled = activeWork == null;

        ui.CoverOpenLight.Selected = state.HousingOpen;
        ui.CoverOpenLight.Text = state.HousingOpen ? Texts.Get("ui_cover_open") : Texts.Get("ui_cover_sealed");
        ui.CoverOpenLight.TextBlock.OverrideTextColor(state.HousingOpen ? Color.Yellow : GUIStyle.TextColorNormal);

        if (!state.HousingOpen)
        {
            ui.SealedCavityContent.Visible = true;
            ui.SymptomsList.Visible = false;
            ui.ActiveCards.Clear();
            ui.LastSymptomSignature = string.Empty;

            if (state.TemperatureCelsius >= 85.0f)
            {
                ui.SealedHeadlineText.Text = Texts.Get("ui_overheating", "[temp]", state.TemperatureCelsius.ToString("0.#", CultureInfo.InvariantCulture));
                ui.SealedHeadlineText.TextColor = GUIStyle.Red;
            }
            else if (!state.IsOperational)
            {
                ui.SealedHeadlineText.Text = state.BreakerOff ? Texts.Get("ui_breaker_isolated") : Texts.Get("ui_offline_fault");
                ui.SealedHeadlineText.TextColor = GUIStyle.Orange;
            }
            else
            {
                ui.SealedHeadlineText.Text = Texts.Get("ui_housing_sealed");
                ui.SealedHeadlineText.TextColor = GUIStyle.TextColorBright;
            }
        }
        else
        {
            ui.SealedCavityContent.Visible = false;
            ui.SymptomsList.Visible = true;
            RefreshSymptomCards(ui, state, hasMultimeter, skill);
        }

        if (activeWork == null)
        {
            RefreshFeedbackLine(ui, item);
        }
    }

    private static void RefreshSymptomCards(UiInstance ui, ElectricalDeviceState state, bool hasMultimeter, float skill)
    {
        int skillBucket = (int)(skill / 5.0f);
        List<SymptomEntry> entries = BuildSymptoms(state, hasMultimeter, skill);
        string sig = $"{hasMultimeter}|{skillBucket}|"
            + string.Join(";", entries.Select(static e => $"{e.Tag}:{(int)MathF.Round(e.Severity01 * 20)}:{e.Metric}"));

        if (sig == ui.LastSymptomSignature) { return; }
        ui.LastSymptomSignature = sig;

        ui.SymptomsList.ClearChildren();
        ui.ActiveCards.Clear();

        foreach (SymptomEntry entry in entries)
        {
            var card = new GUIFrame(new RectTransform(new Vector2(1.0f, 0.0f), ui.SymptomsList.Content.RectTransform)
            {
                MinSize = new Point(0, GUI.IntScale(40)),
                MaxSize = new Point(int.MaxValue, GUI.IntScale(42)),
            }, style: "InnerFrame")
            {
                UserData = entry.Tag,
                CanBeFocused = true,
            };

            Color accent = entry.AccentColor;
            new GUICustomComponent(new RectTransform(new Point(GUI.IntScale(5), GUI.IntScale(30)), card.RectTransform, Anchor.CenterLeft)
            {
                AbsoluteOffset = new Point(GUI.IntScale(5), 0),
            }, (sb, comp) => DrawSeverityBar(sb, comp.Rect, accent, entry.Severity01), null)
            {
                CanBeFocused = false,
            };

            var row = new GUILayoutGroup(new RectTransform(new Vector2(0.92f, 0.80f), card.RectTransform, Anchor.CenterRight)
            {
                AbsoluteOffset = new Point(GUI.IntScale(6), 0),
            }, isHorizontal: true, childAnchor: Anchor.CenterLeft)
            {
                Stretch = true,
                AbsoluteSpacing = GUI.IntScale(8),
                CanBeFocused = false,
            };

            SymptomIcons.Kind iconKind = entry.Icon;
            new GUICustomComponent(new RectTransform(new Point(GUI.IntScale(30), GUI.IntScale(30)), row.RectTransform),
                (sb, comp) => DrawSymptomIcon(sb, comp.Rect, iconKind, accent), null)
            {
                CanBeFocused = false,
            };

            new GUITextBlock(new RectTransform(new Vector2(0.74f, 1.0f), row.RectTransform),
                entry.Title, textColor: accent, font: GUIStyle.SubHeadingFont, textAlignment: Alignment.CenterLeft)
            {
                AutoScaleHorizontal = true,
                CanBeFocused = false,
            };

            new GUITextBlock(new RectTransform(new Vector2(0.26f, 1.0f), row.RectTransform),
                entry.Metric, textColor: GUIStyle.TextColorNormal, font: GUIStyle.SmallFont, textAlignment: Alignment.CenterRight)
            {
                AutoScaleHorizontal = true,
                CanBeFocused = false,
            };

            ui.ActiveCards.Add((card, entry.Tag));
        }

        ui.SymptomsList.UpdateScrollBarSize();
    }

    private static List<SymptomEntry> BuildSymptoms(ElectricalDeviceState state, bool hasMultimeter, float skill)
    {
        var list = new List<SymptomEntry>();
        float skillFactor = Math.Clamp(skill / 80.0f, 0f, 1f);

        float corrosionThreshold = hasMultimeter ? MathHelper.Lerp(0.45f, 0.05f, skillFactor) : 0.45f;
        float looseThreshold = hasMultimeter ? MathHelper.Lerp(0.45f, 0.05f, skillFactor) : 0.45f;
        float capThreshold = hasMultimeter ? MathHelper.Lerp(0.55f, 0.05f, skillFactor) : 1.1f;
        float heatThreshold = hasMultimeter ? MathHelper.Lerp(90.0f, 70.0f, skillFactor) : 85.0f;

        if (state.Moisture >= 0.05f)
        {
            list.Add(new SymptomEntry("moisture", SymptomIcons.Kind.Moisture, Texts.Get("symptom_moisture"),
                $"{state.Moisture * 100:0}%", Math.Clamp(state.Moisture, 0.25f, 1f), Color.DeepSkyBlue));
        }

        if (state.FuseBlown)
        {
            list.Add(new SymptomEntry("fuse", SymptomIcons.Kind.BlownFuse, Texts.Get("symptom_fuse_blown"),
                Texts.Get("symptom_fuse_blown_metric"), 1.0f, GUIStyle.Red));
        }
        else if (state.FuseBypassed)
        {
            list.Add(new SymptomEntry("fuse", SymptomIcons.Kind.WireBypass, Texts.Get("symptom_fuse_bypassed"),
                Texts.Get("symptom_fuse_bypassed_metric"), 0.5f, Color.Yellow));
        }

        if (state.Corrosion >= corrosionThreshold)
        {
            list.Add(new SymptomEntry("corrosion", SymptomIcons.Kind.Corrosion, Texts.Get("symptom_corrosion"),
                hasMultimeter ? $"{0.2f + state.Corrosion * 58f:0.#} {Texts.Get("ui_res_unit")}" : string.Empty,
                Math.Clamp(state.Corrosion, 0.2f, 1f), state.Corrosion >= 0.45f ? GUIStyle.Orange : Color.Yellow));
        }

        if (state.LooseTerminal >= looseThreshold)
        {
            list.Add(new SymptomEntry("loose", SymptomIcons.Kind.LooseTerminal, Texts.Get("symptom_loose"),
                $"{state.LooseTerminal * 100:0}%", Math.Clamp(state.LooseTerminal, 0.2f, 1f),
                state.LooseTerminal >= 0.45f ? GUIStyle.Orange : Color.Yellow));
        }

        if (state.CapacitorDamage >= capThreshold)
        {
            list.Add(new SymptomEntry("capacitor", SymptomIcons.Kind.CapacitorRipple, Texts.Get("symptom_capacitor"),
                $"{state.CapacitorDamage * 100:0}%", Math.Clamp(state.CapacitorDamage, 0.25f, 1f), GUIStyle.Orange));
        }

        if (state.InsulationDamage >= 0.05f)
        {
            if (state.InsulationTaped)
            {
                list.Add(new SymptomEntry("tape", SymptomIcons.Kind.TapePatch, Texts.Get("symptom_tape"),
                    Texts.Get("symptom_tape_metric"), 0.45f, Color.Yellow));
            }
            else
            {
                list.Add(new SymptomEntry("insulation", SymptomIcons.Kind.ScorchedInsulation, Texts.Get("symptom_insulation"),
                    $"{state.InsulationDamage * 100:0}%", Math.Clamp(state.InsulationDamage, 0.35f, 1f), GUIStyle.Red));
            }
        }

        if (state.InsulationDamage < 0.05f && state.TemperatureCelsius >= heatThreshold)
        {
            list.Add(new SymptomEntry("heat", SymptomIcons.Kind.ScorchedInsulation, Texts.Get("symptom_heat"),
                $"{state.TemperatureCelsius:0.#} °C", Math.Clamp((state.TemperatureCelsius - 60f) / 60f, 0.25f, 1f), GUIStyle.Orange));
        }

        if (state.FineTunedBonus > 0.10f)
        {
            list.Add(new SymptomEntry("tuned", SymptomIcons.Kind.FineTuned, Texts.Get("symptom_tuned"),
                $"+{state.FineTunedBonus * 100:0}%", state.FineTunedBonus, Color.LightCyan));
        }

        if (list.Count == 0 && state.IsHealthyForTuning)
        {
            list.Add(new SymptomEntry("nominal", SymptomIcons.Kind.Nominal, Texts.Get("symptom_nominal"),
                string.Empty, 1.0f, GUIStyle.Green));
        }

        return list;
    }

    private static void RefreshFeedbackLine(UiInstance ui, Item item)
    {
        double now = Timing.TotalTime;
        if (localHintTime > Plugin.LastActionTime && (now - localHintTime) <= 3.0 && !string.IsNullOrEmpty(localHintMessage))
        {
            ui.FeedbackText.Text = localHintMessage;
            ui.FeedbackText.TextColor = localHintColor;
            return;
        }

        bool recent = Plugin.LastActionItemId == item.ID
            && !string.IsNullOrEmpty(Plugin.LastActionMessage)
            && (now - Plugin.LastActionTime) <= 4.0;

        if (recent)
        {
            ui.FeedbackText.Text = Texts.Get(Plugin.LastActionMessage);
            ui.FeedbackText.TextColor = Plugin.LastActionOutcome switch
            {
                ActionOutcome.Success => GUIStyle.Green,
                ActionOutcome.Shocked or ActionOutcome.ArcFlash or ActionOutcome.WetFuseReblew => GUIStyle.Red,
                _ => GUIStyle.Orange,
            };
            return;
        }

        ui.FeedbackText.Text = string.Empty;
    }

    private static void DrawDragHighlights(SpriteBatch sb, UiInstance ui)
    {
        if (activeWork != null) { return; }
        Item? dragged = Inventory.DraggingItems.FirstOrDefault();
        if (dragged == null || !ui.RepairWindow.Visible) { return; }
        if (!ElectricalDeviceRegistry.TryGet(ui.PowerTransfer.Item, out ElectricalDeviceState state)) { return; }

        bool validTool = IsJunctionBoxToolOrPart(dragged) && (state.HousingOpen || IsScrewdriver(dragged));
        Vector2 mouse = PlayerInput.MousePosition;
        bool overRepair = ui.RepairWindow.Rect.Contains(mouse);

        Color cavityColor = validTool
            ? (overRepair ? GUIStyle.Green : GUIStyle.Green * 0.55f)
            : GUIStyle.Orange * 0.55f;

        GUI.DrawRectangle(sb, ui.CavityFrame.Rect, cavityColor, isFilled: false, thickness: overRepair ? 3 : 2);

        if (state.HousingOpen && IsScrewdriver(dragged))
        {
            bool overCover = ui.CoverStatusFrame.Rect.Contains(mouse);
            GUI.DrawRectangle(sb, ui.CoverStatusFrame.Rect,
                overCover ? GUIStyle.Green : Color.Yellow * 0.65f, isFilled: false, thickness: 2);
        }

        if (state.HousingOpen && validTool)
        {
            foreach ((GUIFrame card, _) in ui.ActiveCards)
            {
                if (card.Rect.Contains(mouse))
                {
                    GUI.DrawRectangle(sb, card.Rect, GUIStyle.Green, isFilled: false, thickness: 2);
                    break;
                }
            }
        }
    }

    private static string? FindHoveredSymptomTag(UiInstance ui, Vector2 mousePos)
    {
        foreach ((GUIFrame card, string tag) in ui.ActiveCards)
        {
            if (card.Rect.Contains(mousePos))
            {
                return tag;
            }
        }
        return null;
    }

    private static void SetLocalHint(string message, Color color)
    {
        localHintMessage = message;
        localHintColor = color;
        localHintTime = Timing.TotalTime;
    }

    private static void DrawSeverityBar(SpriteBatch sb, Rectangle rect, Color accent, float severity01)
    {
        GUI.DrawRectangle(sb, rect, new Color(12, 16, 20, 255), isFilled: true);
        int fillH = Math.Max(4, (int)(rect.Height * Math.Clamp(severity01, 0.1f, 1.0f)));
        var fillRect = new Rectangle(rect.X, rect.Bottom - fillH, rect.Width, fillH);
        GUI.DrawRectangle(sb, fillRect, accent, isFilled: true);
    }

    private static void DrawSymptomIcon(SpriteBatch sb, Rectangle rect, SymptomIcons.Kind kind, Color fallbackColor)
    {
        Sprite? sprite = SymptomIcons.Get(kind);
        if (sprite != null)
        {
            float scale = Math.Min(rect.Width / (float)sprite.size.X, rect.Height / (float)sprite.size.Y);
            sprite.Draw(sb, rect.Center.ToVector2(), Color.White, sprite.Origin, 0f, scale);
        }
        else
        {
            GUI.DrawRectangle(sb, rect, fallbackColor * 0.35f, isFilled: true);
            GUI.DrawRectangle(sb, rect, fallbackColor, isFilled: false, thickness: 2);
        }
    }

    private static void DrawDevicePreviewSprite(SpriteBatch sb, Rectangle rect, Item item)
    {
        Sprite? sprite = item.Prefab.UpgradePreviewSprite ?? item.Sprite;
        if (sprite == null) { return; }
        float scale = Math.Min(rect.Width / Math.Max(1f, sprite.size.X), rect.Height / Math.Max(1f, sprite.size.Y));
        sprite.Draw(sb, rect.Center.ToVector2(), Color.White, sprite.Origin, 0f, scale);
    }

    private static bool HasMultimeterInInventory(Character character)
    {
        foreach (Item held in character.HeldItems)
        {
            if (held is { Removed: false, Condition: > 0f } && held.Prefab.Identifier == ItemIds.Multimeter) { return true; }
        }
        if (character.Inventory != null)
        {
            foreach (Item inv in character.Inventory.AllItems)
            {
                if (inv is { Removed: false, Condition: > 0f } && inv.Prefab.Identifier == ItemIds.Multimeter) { return true; }
            }
        }
        return false;
    }

    private static bool IsScrewdriver(Item item)
    {
        Identifier id = item.Prefab.Identifier;
        return id == ItemIds.Screwdriver || id == ItemIds.VdeScrewdriver || item.HasTag(ItemIds.ScrewdriverTag);
    }

    private static bool IsJunctionBoxToolOrPart(Item item)
    {
        Identifier id = item.Prefab.Identifier;
        return IsScrewdriver(item)
            || id == ItemIds.Multimeter
            || id == ItemIds.SolderingIron
            || id == ItemIds.SteelWool
            || id == ItemIds.DryingSpray
            || id == ItemIds.Fuse
            || id == ItemIds.Capacitor
            || id == ItemIds.ElectricalTape
            || id == ItemIds.Wire
            || id == ItemIds.Copper;
    }
}
