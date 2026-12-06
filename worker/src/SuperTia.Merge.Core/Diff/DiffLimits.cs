namespace SuperTia.Merge.Diff;

public static class DiffLimits
{
    /// <summary>Keeps the first maxLines lines and ends with a line that says how many were left out.</summary>
    public static List<string> Apply(List<string> lines, int maxLines)
    {
        if (lines.Count <= maxLines) return lines;
        var limited = lines.Take(maxLines).ToList();
        limited.Add("... (" + (lines.Count - maxLines) + " more lines)");
        return limited;
    }
}
