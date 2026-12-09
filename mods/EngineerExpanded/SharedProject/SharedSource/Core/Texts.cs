using Barotrauma;

namespace EngineerExpanded.Core;

/// <summary>
/// The mod's texts in <c>Content/Texts/English.xml</c>. Keys are written without the mod's prefix.
/// </summary>
public static class Texts
{
    private const string Prefix = "bloat_engineerexpanded_";

    public static string Get(string key)
    {
        return string.IsNullOrEmpty(key) ? string.Empty : TextManager.Get(Prefix + key).Value;
    }

    public static string Get(string key, string variable, string value)
    {
        return TextManager.GetWithVariable(Prefix + key, variable, value).Value;
    }
}
