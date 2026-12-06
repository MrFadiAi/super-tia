namespace SuperTia.Merge.Diff;

public enum LineChangeKind
{
    Same,
    /// <summary>The line exists only in the source.</summary>
    Add,
    /// <summary>The line exists only in the target.</summary>
    Remove
}

public sealed class LineChange
{
    public LineChange(LineChangeKind kind, string text, int index)
    {
        Kind = kind;
        Text = text;
        Index = index;
    }

    public LineChangeKind Kind { get; }
    public string Text { get; }

    /// <summary>Position of the line: in the source for Same and Add, in the target for Remove.</summary>
    public int Index { get; }
}

/// <summary>Line diff by longest common subsequence. Unchanged heads and tails are skipped before the table is built.</summary>
public static class TextLineDiff
{
    private const long MaxTableCells = 4000000;

    public static List<LineChange> Diff(IReadOnlyList<string> source, IReadOnlyList<string> target)
    {
        var start = 0;
        while (start < source.Count && start < target.Count && source[start] == target[start]) start++;
        var endSource = source.Count;
        var endTarget = target.Count;
        while (endSource > start && endTarget > start && source[endSource - 1] == target[endTarget - 1])
        {
            endSource--;
            endTarget--;
        }

        var result = new List<LineChange>();
        for (var i = 0; i < start; i++) result.Add(new LineChange(LineChangeKind.Same, source[i], i));

        var n = endSource - start;
        var m = endTarget - start;
        if ((long)n * m > MaxTableCells)
        {
            for (var i = start; i < endSource; i++) result.Add(new LineChange(LineChangeKind.Add, source[i], i));
            for (var i = start; i < endTarget; i++) result.Add(new LineChange(LineChangeKind.Remove, target[i], i));
        }
        else
        {
            var table = new int[n + 1, m + 1];
            for (var i = 1; i <= n; i++)
                for (var j = 1; j <= m; j++)
                    table[i, j] = source[start + i - 1] == target[start + j - 1]
                        ? table[i - 1, j - 1] + 1
                        : Math.Max(table[i - 1, j], table[i, j - 1]);

            // Walk back through the table. Going up (a--) means the source line takes no part in the
            // common subsequence: it exists only in the source. Going left (b--) means the same for a target line.
            var collected = new List<LineChange>();
            int a = n, b = m;
            while (a > 0 || b > 0)
            {
                if (a > 0 && b > 0 && source[start + a - 1] == target[start + b - 1])
                {
                    collected.Add(new LineChange(LineChangeKind.Same, source[start + a - 1], start + a - 1));
                    a--;
                    b--;
                }
                else if (a > 0 && (b == 0 || table[a - 1, b] >= table[a, b - 1]))
                {
                    collected.Add(new LineChange(LineChangeKind.Add, source[start + a - 1], start + a - 1));
                    a--;
                }
                else
                {
                    collected.Add(new LineChange(LineChangeKind.Remove, target[start + b - 1], start + b - 1));
                    b--;
                }
            }
            collected.Reverse();
            result.AddRange(collected);
        }

        for (var i = endSource; i < source.Count; i++) result.Add(new LineChange(LineChangeKind.Same, source[i], i));
        return result;
    }
}
