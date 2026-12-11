using Barotrauma;
using EngineerExpanded.Core;

namespace EngineerExpanded.Manual;

/// <summary>
/// Checks that the Field Manual is complete: every fault and every repair action has a page, every page has
/// its texts in <c>English.xml</c>, and every number in a text is one the simulation provides. Run by the
/// console command <c>ee_manualcheck</c> and the scenario <c>tests/field_manual_coverage.json</c>, so a new
/// fault or action cannot ship without its page.
/// </summary>
public static class ManualCheck
{
    /// <summary>Texts of the reader itself, apart from the pages.</summary>
    public static readonly string[] InterfaceKeys =
    {
        "manual_cover_title", "manual_cover_subtitle", "manual_cover_blurb", "manual_cover_hint",
        "manual_ui_contents", "manual_ui_previous", "manual_ui_next", "manual_ui_close", "manual_ui_needs",
    };

    private const string Prefix = "bloat_engineerexpanded_";

    /// <param name="textCount">How many texts were looked up.</param>
    /// <returns>What is wrong, one line each. Empty when the manual is complete.</returns>
    public static List<string> Run(out int textCount)
    {
        var problems = new List<string>();
        var usedFacts = new HashSet<string>();
        textCount = 0;

        foreach (FaultKind fault in Enum.GetValues<FaultKind>())
        {
            if (ManualPages.FaultsWithoutPage.Contains(fault)) { continue; }
            if (!ManualPages.FaultPages.TryGetValue(fault, out string? pageId))
            {
                problems.Add($"fault {fault} has no page");
            }
            else if (ManualPages.IndexOf(pageId) < 0)
            {
                problems.Add($"fault {fault} points to the page '{pageId}', which does not exist");
            }
        }

        foreach (RepairActionKind action in Enum.GetValues<RepairActionKind>())
        {
            if (ManualPages.ActionsWithoutPage.Contains(action)) { continue; }
            if (!ManualPages.ActionPages.TryGetValue(action, out string? pageId))
            {
                problems.Add($"repair action {action} has no page");
            }
            else if (ManualPages.IndexOf(pageId) < 0)
            {
                problems.Add($"repair action {action} points to the page '{pageId}', which does not exist");
            }
        }

        foreach (string key in InterfaceKeys)
        {
            CheckText(key, problems, usedFacts, ref textCount);
        }

        foreach (string chapter in ManualPages.Chapters)
        {
            CheckText(ManualPages.ChapterKey(chapter), problems, usedFacts, ref textCount);
            if (ManualPages.FirstPageOf(chapter) < 0) { problems.Add($"chapter '{chapter}' has no page"); }
        }

        var seenIds = new HashSet<string>();
        foreach (ManualPage page in ManualPages.Pages)
        {
            if (!seenIds.Add(page.Id)) { problems.Add($"page '{page.Id}' is listed twice"); }
            if (!ManualPages.Chapters.Contains(page.Chapter)) { problems.Add($"page '{page.Id}' is in the unknown chapter '{page.Chapter}'"); }
            foreach (string key in page.Keys)
            {
                CheckText(key, problems, usedFacts, ref textCount);
            }
        }

        // A number nothing quotes is a sign that a text lost it, and went back to a typed-in value.
        foreach (string fact in ManualFacts.All.Keys)
        {
            if (!usedFacts.Contains(fact)) { problems.Add($"number [{fact}] is not used by any text"); }
        }

        return problems;
    }

    private static void CheckText(string key, List<string> problems, HashSet<string> usedFacts, ref int textCount)
    {
        textCount++;
        if (!TextManager.ContainsTag(Prefix + key))
        {
            problems.Add($"text '{Prefix}{key}' is missing");
            return;
        }

        string raw = Texts.Get(key);
        if (string.IsNullOrWhiteSpace(raw))
        {
            problems.Add($"text '{Prefix}{key}' is empty");
            return;
        }

        var textProblems = new List<string>();
        ManualText.Resolve(raw, textProblems, usedFacts);
        problems.AddRange(textProblems.Select(problem => $"text '{Prefix}{key}': {problem}"));
    }
}
