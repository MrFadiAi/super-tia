using SuperTia.Merge.Exports;

namespace SuperTia.Merge.Diff;

/// <summary>
/// Statement-level diff of two STL exports, network by network.
/// Networks are aligned by content first (identical networks, then the most similar ones), so a network that was
/// inserted or deleted in the middle of a block does not make every later network look rewritten.
/// Inside a network the statements are aligned by their text (longest common subsequence); the UId is only
/// used to recognise an edited statement (same UId, other text), because a statement that was retyped or
/// pasted gets a new UId and would otherwise look removed and added.
/// </summary>
public static class StlDiff
{
    /// <summary>Networks with at least this share of statements with equal text are compared statement by statement instead of shown as removed and added.</summary>
    private const double SimilarEnough = 0.5;

    public static List<string> Describe(StlProgram source, StlProgram target, int maxLines = 200)
    {
        var pairs = new List<KeyValuePair<int, int>>();     // source network index, target network index
        var addedOnly = new List<int>();
        var removedOnly = new List<int>();

        // 1. Networks with the same title, comment and statement texts pair up, in order.
        var changes = TextLineDiff.Diff(source.Networks.Select(Signature).ToList(), target.Networks.Select(Signature).ToList());
        var position = 0;
        var targetPosition = 0;      // index of the target network that the next non-add change refers to
        while (position < changes.Count)
        {
            if (changes[position].Kind == LineChangeKind.Same)
            {
                pairs.Add(new KeyValuePair<int, int>(changes[position].Index, targetPosition));
                targetPosition++;
                position++;
                continue;
            }
            var added = new List<int>();
            var removed = new List<int>();
            while (position < changes.Count && changes[position].Kind != LineChangeKind.Same)
            {
                if (changes[position].Kind == LineChangeKind.Add) added.Add(changes[position].Index);
                else
                {
                    removed.Add(targetPosition);
                    targetPosition++;
                }
                position++;
            }

            // 2. Inside a run of changed networks, the most similar source and target network pair up, again and again.
            while (added.Count > 0 && removed.Count > 0)
            {
                var bestSource = -1;
                var bestTarget = -1;
                var bestScore = -1.0;
                foreach (var s in added)
                    foreach (var t in removed)
                    {
                        var score = Similarity(source.Networks[s], target.Networks[t]);
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestSource = s;
                            bestTarget = t;
                        }
                    }
                if (bestScore < SimilarEnough
                    && !(bestScore >= 0 && source.Networks[bestSource].Title.Length > 0
                         && source.Networks[bestSource].Title == target.Networks[bestTarget].Title))
                    break;
                pairs.Add(new KeyValuePair<int, int>(bestSource, bestTarget));
                added.Remove(bestSource);
                removed.Remove(bestTarget);
            }
            addedOnly.AddRange(added);
            removedOnly.AddRange(removed);
        }

        // 3. Report in source order; target networks that pair with nothing follow at the end.
        var lines = new List<string>();
        var sortedPairs = pairs.OrderBy(p => p.Key).ThenBy(p => p.Value).ToList();
        var pairIndex = 0;
        for (var s = 0; s < source.Networks.Count; s++)
        {
            while (pairIndex < sortedPairs.Count && sortedPairs[pairIndex].Key == s)
            {
                var pair = sortedPairs[pairIndex];
                lines.AddRange(DescribeNetwork(source.Networks[s], s + 1, target.Networks[pair.Value], pair.Value + 1));
                pairIndex++;
            }
            if (addedOnly.Contains(s))
                lines.Add("+ network " + (s + 1) + NetworkLabel(source.Networks[s])
                    + " (only in source, " + Count(source.Networks[s].Statements.Count) + ")");
        }
        foreach (var t in removedOnly.OrderBy(t => t))
            lines.Add("- network " + (t + 1) + NetworkLabel(target.Networks[t])
                + " (only in target, " + Count(target.Networks[t].Statements.Count) + ")");
        return DiffLimits.Apply(lines, maxLines);
    }

    /// <summary>Title, comment and statement texts of a network; equal signatures mean identical networks.</summary>
    private static string Signature(StlNetwork network) =>
        network.Title + "\u001F" + network.Comment + "\u001F" + string.Join("\u001E", network.Statements.Select(x => x.Text));

    /// <summary>Share of statements with equal text, between 0 and 1.</summary>
    private static double Similarity(StlNetwork a, StlNetwork b)
    {
        var largest = Math.Max(a.Statements.Count, b.Statements.Count);
        if (largest == 0) return 1;
        var equal = TextLineDiff.Diff(a.Statements.Select(x => x.Text).ToList(), b.Statements.Select(x => x.Text).ToList())
            .Count(c => c.Kind == LineChangeKind.Same);
        return (double)equal / largest;
    }

    private static string NetworkLabel(StlNetwork network) => network.Title.Length > 0 ? " \"" + network.Title + "\"" : "";

    private static string Count(int statements) => statements + (statements == 1 ? " statement" : " statements");

    private static IEnumerable<string> DescribeNetwork(StlNetwork s, int sourceNumber, StlNetwork t, int targetNumber)
    {
        var label = sourceNumber == targetNumber
            ? "network " + sourceNumber
            : "network " + sourceNumber + " (source) / " + targetNumber + " (target)";
        if (s.Title != t.Title) yield return "~ " + label + " title: " + MemberDiff.Quote(t.Title) + " -> " + MemberDiff.Quote(s.Title);
        if (s.Comment != t.Comment) yield return "~ " + label + " comment: " + MemberDiff.Quote(t.Comment) + " -> " + MemberDiff.Quote(s.Comment);

        var changes = TextLineDiff.Diff(
            s.Statements.Select(x => x.Text).ToList(),
            t.Statements.Select(x => x.Text).ToList());
        var networkLines = new List<string>();
        var position = 0;
        while (position < changes.Count)
        {
            if (changes[position].Kind == LineChangeKind.Same)
            {
                position++;
                continue;
            }
            var end = position;
            while (end < changes.Count && changes[end].Kind != LineChangeKind.Same) end++;
            networkLines.AddRange(DescribeHunk(s, t, changes, position, end));
            position = end;
        }
        if (networkLines.Count == 0) yield break;
        yield return label + NetworkLabel(s) + ":";
        foreach (var line in networkLines) yield return "  " + line;
    }

    /// <summary>
    /// One run of changed statements in source order: an edited statement (same UId as a removed one) with the
    /// statement it replaces, or an added statement. Removed statements without a successor follow.
    /// </summary>
    private static IEnumerable<string> DescribeHunk(StlNetwork s, StlNetwork t, List<LineChange> changes, int start, int end)
    {
        var adds = new List<int>();
        var removes = new List<int>();
        for (var i = start; i < end; i++)
        {
            if (changes[i].Kind == LineChangeKind.Add) adds.Add(changes[i].Index);
            else removes.Add(changes[i].Index);
        }
        var used = new bool[removes.Count];
        foreach (var a in adds)
        {
            var match = -1;
            for (var r = 0; r < removes.Count && match < 0; r++)
                if (!used[r] && s.Statements[a].UId == t.Statements[removes[r]].UId) match = r;
            // UIds stay in the pairing (TIA renumbers them, so they are structure, not content) but
            // stay out of the printed line: a renumbered UId is noise the reader cannot act on.
            if (match >= 0)
            {
                used[match] = true;
                yield return "~ " + s.Statements[a].Text + "    was: " + t.Statements[removes[match]].Text;
            }
            else
            {
                yield return "+ " + s.Statements[a].Text;
            }
        }
        for (var r = 0; r < removes.Count; r++)
            if (!used[r]) yield return "- " + t.Statements[removes[r]].Text;
    }
}
