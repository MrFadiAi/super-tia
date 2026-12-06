namespace SuperTia.Merge.Diff;

/// <summary>Renders a line diff: changed lines with a marker, unchanged lines only as context.</summary>
public static class LineDiffFormatter
{
    public static List<string> Format(IReadOnlyList<LineChange> changes, int context, int maxLines)
    {
        var lines = new List<string>();
        var lastEmitted = -2;
        for (var i = 0; i < changes.Count; i++)
        {
            var change = changes[i];
            if (change.Kind == LineChangeKind.Add) { lines.Add("+ " + change.Text); lastEmitted = i; continue; }
            if (change.Kind == LineChangeKind.Remove) { lines.Add("- " + change.Text); lastEmitted = i; continue; }

            var near = false;
            for (var k = 1; k <= context && !near; k++)
                near = (i - k >= 0 && changes[i - k].Kind != LineChangeKind.Same)
                    || (i + k < changes.Count && changes[i + k].Kind != LineChangeKind.Same);
            if (near) { lines.Add("  " + change.Text); lastEmitted = i; continue; }
            if (i - lastEmitted > 1 && lines.Count > 0 && lines[lines.Count - 1] != "...") lines.Add("...");
        }
        return DiffLimits.Apply(lines, maxLines);
    }
}
