using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SuperTia.Contracts;

/// <summary>
/// Deterministic, warn-only scanner for the project's UPPERCASE naming convention: STL/SCL
/// comments, tag names, block names and variable names must not contain lowercase letters.
/// Pure string scans over the submitted block XML — never mutates anything; the preview
/// shows exactly what would apply, the warning only informs.
/// </summary>
public static class NamingConvention
{
    private const int MaxExamples = 5;

    // Identifiers ride Name ATTRIBUTES (interface members, sections, formal parameters) and
    // the block's own <Name> ELEMENT. The lookbehind keeps attribute tails like
    // "CompositionName" from matching as a bare Name attribute.
    private static readonly Regex IdentifierPattern = new(
        "(?<![A-Za-z])Name\\s*=\\s*\"(?<value>[^\"]*)\"|<Name>(?<value>[^<]*)</Name>",
        RegexOptions.Compiled);

    // Comments ride <Text> elements (MultilingualTextItem cultures, LineComment) and the
    // legacy <Comment> free-text form.
    private static readonly Regex CommentPattern = new(
        "<Text>(?<value>[^<]*)</Text>|<Comment>(?<value>[^<]*)</Comment>",
        RegexOptions.Compiled);

    /// <summary>The distinct lowercase-containing identifier/comment values, in document order.</summary>
    public static IReadOnlyList<string> Findings(string xml)
    {
        var findings = new List<string>();
        if (string.IsNullOrEmpty(xml))
        {
            return findings;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        Collect(IdentifierPattern, xml, findings, seen);
        Collect(CommentPattern, xml, findings, seen);
        return findings;
    }

    /// <summary>The warning lines for a preview/apply result; empty when the convention holds.</summary>
    public static IReadOnlyList<string> Scan(string xml)
    {
        var findings = Findings(xml);
        if (findings.Count == 0)
        {
            return Array.Empty<string>();
        }

        var examples = findings.Take(MaxExamples).Select(value => "\"" + value + "\"");
        return new[]
        {
            findings.Count + " identifiers/comments are not UPPERCASE (project convention): " +
            "first examples: " + string.Join(", ", examples) +
            (findings.Count > MaxExamples ? " (and " + (findings.Count - MaxExamples) + " more)" : ""),
        };
    }

    private static void Collect(
        Regex pattern,
        string xml,
        List<string> findings,
        HashSet<string> seen)
    {
        foreach (Match match in pattern.Matches(xml))
        {
            var value = match.Groups["value"].Value;
            if (value.Length == 0 || !HasLowercase(value) || !seen.Add(value))
            {
                continue;
            }

            findings.Add(value);
        }
    }

    private static bool HasLowercase(string value) =>
        value.Any(char.IsLower);
}
