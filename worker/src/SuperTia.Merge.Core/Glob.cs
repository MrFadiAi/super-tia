using System.Text.RegularExpressions;

namespace SuperTia.Merge;

/// <summary>Shell-style matching with * and ?, case-insensitive. Every other character is literal, also ( ) | [ ] . and so on.</summary>
public static class Glob
{
    public static bool Matches(string pattern, string value)
    {
        if (string.IsNullOrEmpty(pattern)) return false;
        var regex = "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
        return Regex.IsMatch(value ?? "", regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
