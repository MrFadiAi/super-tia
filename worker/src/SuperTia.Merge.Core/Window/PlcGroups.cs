using System.Text;
using System.Text.RegularExpressions;

namespace SuperTia.Merge.Window;

/// <summary>A group of PLCs as their names propose it.</summary>
public sealed class ProposedGroup
{
    public string Name { get; set; } = "";
    public List<string> Plcs { get; } = new();
}

/// <summary>What the PLC names of a project propose: the groups, and the PLCs that belong to none of them.</summary>
public sealed class GroupProposal
{
    public List<ProposedGroup> Groups { get; } = new();
    public List<string> Ungrouped { get; } = new();
}

/// <summary>
/// Proposes which PLCs belong together from their names, and makes the pattern of a group for the settings file.
/// The pattern is never shown: it must match the PLCs of the group and no other PLC of the project.
/// </summary>
public static class PlcGroups
{
    /// <summary>A cell code in a PLC name: one to four digits followed by one letter (01A, 12B, 08b), as PlcNameResolver knows it.</summary>
    private static readonly Regex CellCode = new(@"(?<!\d)(0*\d{1,4})([A-Za-z])(?![A-Za-z])", RegexOptions.Compiled);

    /// <summary>Any run of digits: what varies in a name without a cell code.</summary>
    private static readonly Regex DigitRun = new(@"\d+", RegexOptions.Compiled);

    /// <summary>Stands in the shape of a name for the part that differs per PLC.</summary>
    private const char Placeholder = '\u0001';

    /// <summary>Separators around the parts of a name; they do not belong in the name of a group.</summary>
    private const string Separators = " _-.:";

    /// <summary>
    /// Proposes the groups: PLCs whose names are the same except for the first cell code form one group; without
    /// a cell code, PLCs whose names are the same except for digits. A PLC that is alone in its shape, and a name
    /// without a cell code or digits, belongs to no group.
    /// </summary>
    public static GroupProposal Propose(IReadOnlyList<string> plcNames)
    {
        var names = plcNames.Where(n => (n ?? "").Trim().Length > 0).Select(n => n!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        var byShape = new Dictionary<string, List<NameShape>>(StringComparer.OrdinalIgnoreCase);
        var alone = new List<string>();
        foreach (var name in names)
        {
            var shape = ShapeOf(name);
            if (shape == null)
            {
                alone.Add(name);
                continue;
            }
            if (!byShape.TryGetValue(shape.Key, out var list)) byShape[shape.Key] = list = new List<NameShape>();
            list.Add(shape);
        }
        var groups = byShape.Values.Where(l => l.Count > 1).OrderBy(l => l[0].Name, StringComparer.OrdinalIgnoreCase).ToList();
        alone.AddRange(byShape.Values.Where(l => l.Count == 1).Select(l => l[0].Name));

        var proposal = new GroupProposal();
        var wanted = groups.Select(l => After(l[0])).ToList();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < groups.Count; i++)
        {
            // Two shapes that give the same name are told apart by what comes before the cell code.
            var name = wanted.Count(w => string.Equals(w, wanted[i], StringComparison.OrdinalIgnoreCase)) == 1 ? wanted[i] : Before(groups[i][0]);
            if (name.Length == 0) name = "group";
            var free = name;
            var number = 2;
            while (!used.Add(free)) free = name + " " + number++;
            var group = new ProposedGroup { Name = free };
            group.Plcs.AddRange(groups[i].Select(s => s.Name));
            proposal.Groups.Add(group);
        }
        proposal.Ungrouped.AddRange(alone.OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
        return proposal;
    }
    /// <summary>A PLC name in parts, around the part that makes it differ from the other PLCs of its group.</summary>
    private sealed class NameShape
    {
        public string Name = "";

        /// <summary>What comes before the cell code; without one, the whole name with a placeholder for every run of digits.</summary>
        public string Before = "";

        /// <summary>The digits of the cell code, leading zeros included; empty without a cell code.</summary>
        public string Digits = "";

        public char Letter;

        /// <summary>What follows the cell code; empty without one.</summary>
        public string After = "";

        public bool HasCellCode;

        /// <summary>The same for every PLC of one shape.</summary>
        public string Key => Before.ToUpperInvariant() + Placeholder + After.ToUpperInvariant() + (HasCellCode ? "!" : "");
    }

    /// <summary>The shape of a PLC name; null when nothing in it can differ per PLC (no cell code and no digits).</summary>
    private static NameShape? ShapeOf(string name)
    {
        var code = CellCode.Match(name);
        if (code.Success)
        {
            // The digits are the whole run, leading zeros included: "08" has two.
            var digits = code.Length - code.Groups[2].Length;
            return new NameShape
            {
                Name = name,
                Before = name.Substring(0, code.Index),
                Digits = name.Substring(code.Index, digits),
                Letter = char.ToUpperInvariant(code.Groups[2].Value[0]),
                After = name.Substring(code.Index + code.Length),
                HasCellCode = true
            };
        }
        if (!DigitRun.IsMatch(name)) return null;
        return new NameShape { Name = name, Before = DigitRun.Replace(name, Placeholder.ToString()) };
    }

    /// <summary>
    /// What a group is named after: what follows the cell code, else what comes before it; without a cell code,
    /// the name without its digits.
    /// </summary>
    private static string After(NameShape shape)
    {
        var after = Trimmed(shape.After);
        return after.Length > 0 ? after : Before(shape);
    }

    /// <summary>What a group is named after when another group has that name: what comes before the cell code.</summary>
    private static string Before(NameShape shape) => Trimmed(shape.Before.Replace(Placeholder.ToString(), ""));

    private static string Trimmed(string text) => text.Trim(Separators.ToCharArray());

    // ---- the pattern of a group -------------------------------------------------------------------------------------

    /// <summary>A cell code may have this many digits and this many different letters for the general pattern of a group.</summary>
    private const int MostDigits = 2;
    private const int MostLetters = 2;

    /// <summary>Characters that mean something in a pattern; a backslash too, because it is the escape character.</summary>
    private const string Special = @".^$|?*+()[]{}\";

    /// <summary>
    /// The pattern of a group for the settings file. It matches the PLCs of the group and no other PLC of the
    /// project. A group of one name shape that has every PLC of that shape gets the general pattern
    /// (^PLF-\d{2}[AB]-PLC$), so that a PLC with another cell code belongs to it later; every other group gets a
    /// list of its PLCs.
    /// </summary>
    public static string Pattern(IReadOnlyList<string> members, IReadOnlyList<string> allPlcs)
    {
        var group = members.Where(m => (m ?? "").Trim().Length > 0).Select(m => m!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return General(group, allPlcs) ?? List(group);
    }

    /// <summary>A list of the PLCs of the group: the pattern that always matches exactly them.</summary>
    public static string List(IReadOnlyList<string> members) => "^(?:" + string.Join("|", members.Select(Literal)) + ")$";

    /// <summary>The general pattern when it is safe and matches exactly the group; else null.</summary>
    private static string? General(List<string> members, IReadOnlyList<string> allPlcs)
    {
        if (members.Count == 0) return null;
        var shapes = members.Select(ShapeOf).ToList();
        if (shapes.Any(s => s == null || !s!.HasCellCode)) return null;
        var first = shapes[0]!;
        if (shapes.Any(s => !string.Equals(s!.Before, first.Before, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(s.After, first.After, StringComparison.OrdinalIgnoreCase))) return null;
        var letters = shapes.Select(s => s!.Letter).Distinct().OrderBy(c => c).ToList();
        var mostDigits = shapes.Max(s => s!.Digits.Length);
        if (letters.Count > MostLetters || mostDigits > MostDigits) return null;
        // Every PLC of the project with this shape must be in the group.
        if (allPlcs.Any(plc => !members.Contains(plc, StringComparer.OrdinalIgnoreCase) && SameShape(ShapeOf(plc), first))) return null;
        var digits = shapes.All(s => s!.Digits.Length == first.Digits.Length) ? @"\d{" + first.Digits.Length + "}" : @"\d{1," + mostDigits + "}";
        var pattern = "^" + Literal(first.Before) + digits + "[" + new string(letters.ToArray()) + "]" + Literal(first.After) + "$";
        return MatchesExactly(pattern, members, allPlcs) ? pattern : null;
    }

    private static bool SameShape(NameShape? shape, NameShape other) => shape != null && shape.Key == other.Key;

    /// <summary>Whether the pattern matches the given PLCs of the project and no others.</summary>
    private static bool MatchesExactly(string pattern, IReadOnlyList<string> members, IReadOnlyList<string> allPlcs)
    {
        var regex = new Regex(pattern, RegexOptions.IgnoreCase);
        var matched = new HashSet<string>(allPlcs.Where(plc => regex.IsMatch(plc ?? "")), StringComparer.OrdinalIgnoreCase);
        return matched.SetEquals(new HashSet<string>(members, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>The text as a pattern that means exactly this text.</summary>
    private static string Literal(string text)
    {
        var builder = new StringBuilder(text.Length + 4);
        foreach (var c in text)
        {
            if (Special.IndexOf(c) >= 0) builder.Append('\\');
            builder.Append(c);
        }
        return builder.ToString();
    }
}
