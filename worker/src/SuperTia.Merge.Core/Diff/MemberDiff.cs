using SuperTia.Merge.Exports;

namespace SuperTia.Merge.Diff;

/// <summary>
/// What kind of difference a member line is. Start values are the per-PLC settings; everything else changes
/// the structure of the data, which matters for protected objects.
/// </summary>
public enum MemberChangeKind
{
    Structure,
    Value,
    Comment
}

public sealed class MemberChange
{
    internal MemberChange(MemberChangeKind kind, string line)
    {
        Kind = kind;
        Line = line;
    }

    public MemberChangeKind Kind { get; }

    /// <summary>The line as MemberDiff.Describe reports it.</summary>
    public string Line { get; }
}

/// <summary>Compares two flattened member lists. Changes read "current (target) -> after the sync (source)".</summary>
public static class MemberDiff
{
    public static List<string> Describe(IReadOnlyList<MemberInfo> source, IReadOnlyList<MemberInfo> target) =>
        Classify(source, target).Select(c => c.Line).ToList();

    /// <summary>Every difference with its kind, in the order of the report.</summary>
    public static List<MemberChange> Classify(IReadOnlyList<MemberInfo> source, IReadOnlyList<MemberInfo> target)
    {
        var changes = new List<MemberChange>();
        void Add(MemberChangeKind kind, string line) => changes.Add(new MemberChange(kind, line));

        var targetByKey = target.GroupBy(m => m.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var sourceKeys = new HashSet<string>(source.Select(m => m.Key), StringComparer.OrdinalIgnoreCase);
        foreach (var s in source)
        {
            if (!targetByKey.TryGetValue(s.Key, out var t))
            {
                Add(MemberChangeKind.Structure, "+ member " + s.Key + Declaration(s));
                continue;
            }
            if (s.DataType != t.DataType) Add(MemberChangeKind.Structure, "~ " + s.Key + " : data type " + t.DataType + " -> " + s.DataType);
            if (s.HasStartValue != t.HasStartValue || (s.HasStartValue && s.StartValue != t.StartValue))
                Add(MemberChangeKind.Value, "~ " + s.Key + " : start value " + Value(t) + " -> " + Value(s));
            if (s.Remanence != t.Remanence)
                Add(MemberChangeKind.Structure, "~ " + s.Key + " : remanence " + Word(t.Remanence) + " -> " + Word(s.Remanence));
            if (s.Comment != t.Comment)
                Add(MemberChangeKind.Comment, "~ " + s.Key + " : comment " + Quote(t.Comment) + " -> " + Quote(s.Comment));
            foreach (var a in s.Attributes)
            {
                var current = t.Attributes.Where(x => x.Key == a.Key).Select(x => x.Value).FirstOrDefault();
                if (current != a.Value) Add(MemberChangeKind.Structure, "~ " + s.Key + " : " + a.Key + " " + (current ?? "(absent)") + " -> " + a.Value);
            }
            foreach (var a in t.Attributes)
                if (!s.Attributes.Any(x => x.Key == a.Key))
                    Add(MemberChangeKind.Structure, "~ " + s.Key + " : " + a.Key + " " + a.Value + " -> (absent)");
        }
        foreach (var t in target)
            if (!sourceKeys.Contains(t.Key)) Add(MemberChangeKind.Structure, "- member " + t.Key + Declaration(t));
        return changes;
    }

    /// <summary>" : Int := 5" for a member; array elements have no own data type, so only " := 5" is printed.</summary>
    private static string Declaration(MemberInfo m) =>
        (m.DataType.Length > 0 ? " : " + m.DataType : "") + (m.HasStartValue ? " := " + m.StartValue : "");

    internal static string Quote(string value) =>
        "\"" + value.Replace("\r", " ").Replace("\n", " ").Trim() + "\"";

    private static string Value(MemberInfo m) => m.HasStartValue ? m.StartValue : "(not set)";
    private static string Word(string value) => value.Length > 0 ? value : "(none)";
}
