using SuperTia.Merge.Exports;

namespace SuperTia.Merge.Diff;

public static class DataDefinitionDiff
{
    public static List<string> Describe(DataDefinition source, DataDefinition target, int maxLines = 200) =>
        DiffLimits.Apply(Classify(source, target).Select(c => c.Line).ToList(), maxLines);

    /// <summary>
    /// Every difference between two DBs or UDTs with its kind. Header attributes such as the memory layout,
    /// members that come or go and data types are structural; only start values are values.
    /// </summary>
    public static List<MemberChange> Classify(DataDefinition source, DataDefinition target)
    {
        var changes = new List<MemberChange>();
        foreach (var s in source.Header)
        {
            var current = target.Header.Where(h => h.Key == s.Key).Select(h => h.Value).FirstOrDefault();
            if (current == null || current != s.Value)
                changes.Add(new MemberChange(MemberChangeKind.Structure, "~ " + s.Key + ": " + (current ?? "(absent)") + " -> " + s.Value));
        }
        foreach (var t in target.Header)
            if (!source.Header.Any(h => h.Key == t.Key))
                changes.Add(new MemberChange(MemberChangeKind.Structure, "~ " + t.Key + ": " + t.Value + " -> (absent)"));
        changes.AddRange(MemberDiff.Classify(source.Members, target.Members));
        return changes;
    }

    /// <summary>True when the two definitions differ in anything but start values and comments.</summary>
    public static bool StructureDiffers(DataDefinition source, DataDefinition target) =>
        Classify(source, target).Any(c => c.Kind == MemberChangeKind.Structure);
}
