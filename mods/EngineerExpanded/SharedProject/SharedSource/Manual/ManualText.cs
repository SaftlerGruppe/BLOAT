using System.Text.RegularExpressions;
using EngineerExpanded.Core;

namespace EngineerExpanded.Manual;

/// <summary>
/// Turns a page text of <c>English.xml</c> into what the reader shows: <c>[name]</c> becomes the number of
/// that name (<see cref="ManualFacts"/>), and the short marks below become the game's rich-text colours.
/// The marks keep the palette in one place and the texts readable for translators:
/// <c>{t}</c> a tool or part, <c>{f}</c> a fault, <c>{k}</c> a key term, <c>{w}</c> a warning, and
/// <c>{g} {y} {o} {r}</c> the four Status Monitor colours. Each closes with its own <c>{/x}</c>.
/// </summary>
public static partial class ManualText
{
    // Ink colours for a paper page: darker than the interface colours, which are made for dark panels.
    private static readonly Dictionary<string, string> MarkColors = new()
    {
        ["t"] = "28,78,128",
        ["f"] = "150,52,28",
        ["k"] = "98,46,104",
        ["w"] = "170,30,24",
        ["g"] = "44,120,58",
        ["y"] = "158,122,8",
        ["o"] = "190,96,14",
        ["r"] = "176,34,30",
    };

    [GeneratedRegex(@"\{(/?)([a-z])\}")]
    private static partial Regex MarkPattern();

    [GeneratedRegex(@"\[([a-z0-9_]+)\]")]
    private static partial Regex FactPattern();

    /// <summary>The text of a key, ready for a rich-text block.</summary>
    public static string Get(string key) => Resolve(Texts.Get(key), null);

    /// <summary>The text of a key without any colour marks, for places that draw plain text.</summary>
    public static string GetPlain(string key) => MarkPattern().Replace(ReplaceFacts(Texts.Get(key), null), string.Empty);

    /// <param name="problems">Collects what is wrong with the text: an unknown number, an unknown or unclosed mark.</param>
    public static string Resolve(string raw, List<string>? problems, ISet<string>? usedFacts = null)
    {
        string text = ReplaceFacts(raw, problems, usedFacts);

        string? open = null;
        text = MarkPattern().Replace(text, match =>
        {
            bool closing = match.Groups[1].Length > 0;
            string mark = match.Groups[2].Value;
            if (!MarkColors.TryGetValue(mark, out string? color))
            {
                problems?.Add($"unknown mark {match.Value}");
                return string.Empty;
            }

            // The game's rich text cannot nest, so neither can the marks.
            if (closing != (open == mark) || (!closing && open != null))
            {
                problems?.Add($"mark {match.Value} does not pair up");
            }
            open = closing ? null : mark;
            return closing ? "‖color:end‖" : $"‖color:{color}‖";
        });

        if (open != null) { problems?.Add($"mark {{{open}}} is never closed"); }
        return text;
    }

    private static string ReplaceFacts(string raw, List<string>? problems, ISet<string>? usedFacts = null)
    {
        return FactPattern().Replace(raw, match =>
        {
            string name = match.Groups[1].Value;
            if (ManualFacts.All.TryGetValue(name, out string? value))
            {
                usedFacts?.Add(name);
                return value;
            }
            problems?.Add($"unknown number [{name}]");
            return match.Value;
        });
    }
}
