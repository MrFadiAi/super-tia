namespace SuperTia.Merge.Diff;

public static class SclDiff
{
    /// <summary>Line diff of two rendered SCL sources with two lines of context around each change.</summary>
    public static List<string> Describe(IReadOnlyList<string> source, IReadOnlyList<string> target, int maxLines = 200) =>
        LineDiffFormatter.Format(TextLineDiff.Diff(source, target), 2, maxLines);
}
