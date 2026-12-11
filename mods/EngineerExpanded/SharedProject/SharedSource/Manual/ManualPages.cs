using EngineerExpanded.Core;

namespace EngineerExpanded.Manual;

/// <summary>How the box at the foot of a page is drawn.</summary>
public enum ManualNoteKind
{
    None = 0,
    Tip = 1,
    Warning = 2,
}

/// <summary>
/// One page of the Engineer's Field Manual. Its texts are keys in <c>English.xml</c>, all starting with
/// <c>manual_&lt;Id&gt;_</c>: <c>title</c> and <c>body</c> on every page, and the optional parts below.
/// </summary>
/// <param name="Id">Part of the text keys, lower case.</param>
/// <param name="Chapter">The chapter the page belongs to, see <see cref="ManualPages.Chapters"/>.</param>
/// <param name="Icon">The name of a fault icon (<c>SymptomIcons.Kind</c> on the client) shown beside the title.</param>
/// <param name="HasChain">A row of steps with arrows between them (key <c>chain</c>, steps separated by <c>|</c>).</param>
/// <param name="HasNeeds">A line with the tools and parts a repair takes (key <c>needs</c>).</param>
/// <param name="Note">A boxed remark at the foot of the page (key <c>note</c>).</param>
public sealed record ManualPage(
    string Id,
    string Chapter,
    string? Icon = null,
    bool HasChain = false,
    bool HasNeeds = false,
    ManualNoteKind Note = ManualNoteKind.None)
{
    public string TitleKey => $"manual_{Id}_title";
    public string BodyKey => $"manual_{Id}_body";
    public string ChainKey => $"manual_{Id}_chain";
    public string NeedsKey => $"manual_{Id}_needs";
    public string NoteKey => $"manual_{Id}_note";

    /// <summary>Every text key this page needs.</summary>
    public IEnumerable<string> Keys
    {
        get
        {
            yield return TitleKey;
            yield return BodyKey;
            if (HasChain) { yield return ChainKey; }
            if (HasNeeds) { yield return NeedsKey; }
            if (Note != ManualNoteKind.None) { yield return NoteKey; }
        }
    }
}

/// <summary>
/// The contents of the Engineer's Field Manual: its chapters, its pages in reading order, and which page
/// explains which fault and which repair action. The reader on the client and the check that no fault or
/// action is left without a page (<see cref="ManualCheck"/>) both read this table.
/// </summary>
public static class ManualPages
{
    /// <summary>Chapters in reading order. Each has a title under the key <c>manual_chapter_&lt;id&gt;</c>.</summary>
    public static readonly string[] Chapters =
    {
        "box", "tools", "meter", "causes", "fixes", "workarounds", "cascades", "safety", "bots", "tuning",
    };

    public static readonly ManualPage[] Pages =
    {
        new("box_basics", "box", Icon: "HousingOpen", Note: ManualNoteKind.Tip),
        new("box_monitor", "box", Note: ManualNoteKind.Tip),
        new("box_workflow", "box", HasChain: true, Note: ManualNoteKind.Warning),

        new("tools", "tools", Note: ManualNoteKind.Tip),
        new("parts", "tools", Note: ManualNoteKind.Tip),
        new("supply", "tools"),

        new("meter_voltage", "meter", Note: ManualNoteKind.Tip),
        new("meter_values", "meter"),

        new("cause_flood", "causes", Icon: "Moisture", HasChain: true),
        new("cause_wear", "causes", Icon: "Corrosion", Note: ManualNoteKind.Tip),
        new("cause_surge", "causes", Icon: "BlownFuse", HasChain: true),
        new("cause_impact", "causes", Icon: "LooseTerminal"),
        new("cause_heat", "causes", Icon: "ScorchedInsulation", HasChain: true),
        new("cause_sabotage", "causes"),

        new("fix_moisture", "fixes", Icon: "Moisture", HasNeeds: true, Note: ManualNoteKind.Warning),
        new("fix_corrosion", "fixes", Icon: "Corrosion", HasNeeds: true, Note: ManualNoteKind.Warning),
        new("fix_fuse", "fixes", Icon: "BlownFuse", HasNeeds: true, Note: ManualNoteKind.Warning),
        new("fix_loose", "fixes", Icon: "LooseTerminal", HasNeeds: true, Note: ManualNoteKind.Warning),
        new("fix_capacitor", "fixes", Icon: "CapacitorRipple", HasNeeds: true, Note: ManualNoteKind.Warning),
        new("fix_insulation", "fixes", Icon: "ScorchedInsulation", HasNeeds: true, Note: ManualNoteKind.Tip),

        new("workaround_bypass", "workarounds", Icon: "WireBypass", HasNeeds: true, Note: ManualNoteKind.Warning),
        new("workaround_tape", "workarounds", Icon: "TapePatch", HasNeeds: true, Note: ManualNoteKind.Warning),
        new("workaround_tighten", "workarounds", Icon: "LooseTerminal", HasNeeds: true),

        new("cascade_flood", "cascades", HasChain: true, Note: ManualNoteKind.Tip),
        new("cascade_shortcut", "cascades", HasChain: true, Note: ManualNoteKind.Tip),

        new("safety_live", "safety", Note: ManualNoteKind.Warning),
        new("safety_open", "safety", Icon: "HousingOpen", Note: ManualNoteKind.Warning),
        new("safety_arc", "safety", Note: ManualNoteKind.Warning),

        new("bots", "bots", Note: ManualNoteKind.Tip),

        new("tuning", "tuning", Icon: "FineTuned", HasNeeds: true, Note: ManualNoteKind.Tip),
    };

    /// <summary>The page that tells how each fault is repaired.</summary>
    public static readonly Dictionary<FaultKind, string> FaultPages = new()
    {
        [FaultKind.Moisture] = "fix_moisture",
        [FaultKind.Corrosion] = "fix_corrosion",
        [FaultKind.BlownFuse] = "fix_fuse",
        [FaultKind.LooseTerminal] = "fix_loose",
        [FaultKind.FailedCapacitor] = "fix_capacitor",
        [FaultKind.ScorchedInsulation] = "fix_insulation",
    };

    /// <summary>The page that explains each action a player can take on a box.</summary>
    public static readonly Dictionary<RepairActionKind, string> ActionPages = new()
    {
        [RepairActionKind.ToggleBreaker] = "box_basics",
        [RepairActionKind.OpenHousing] = "box_workflow",
        [RepairActionKind.CloseHousing] = "box_workflow",
        [RepairActionKind.ProbeMultimeter] = "meter_voltage",
        [RepairActionKind.DryMoisture] = "fix_moisture",
        [RepairActionKind.CleanCorrosion] = "fix_corrosion",
        [RepairActionKind.ReplaceFuse] = "fix_fuse",
        [RepairActionKind.BypassFuse] = "workaround_bypass",
        [RepairActionKind.TightenTerminal] = "workaround_tighten",
        [RepairActionKind.ReflowSolder] = "fix_loose",
        [RepairActionKind.ReplaceCapacitor] = "fix_capacitor",
        [RepairActionKind.RewireInsulation] = "fix_insulation",
        [RepairActionKind.TapeInsulation] = "workaround_tape",
        [RepairActionKind.FineTune] = "tuning",
        [RepairActionKind.Sabotage] = "cause_sabotage",
    };

    // Control boards belong to device kinds the mod does not manage yet: a Junction Box has none, so the
    // fault cannot occur and the action is always refused. They get their pages with those devices.
    public static readonly HashSet<FaultKind> FaultsWithoutPage = new() { FaultKind.FriedControlBoard };
    public static readonly HashSet<RepairActionKind> ActionsWithoutPage = new() { RepairActionKind.ReplaceControlBoard };

    public static string ChapterKey(string chapter) => $"manual_chapter_{chapter}";

    /// <summary>The index in <see cref="Pages"/> of the first page of a chapter, or -1.</summary>
    public static int FirstPageOf(string chapter) => Array.FindIndex(Pages, page => page.Chapter == chapter);

    public static int IndexOf(string pageId) => Array.FindIndex(Pages, page => page.Id == pageId);
}
