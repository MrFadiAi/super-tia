using SuperTia.Merge.Diff;

namespace SuperTia.Merge.Tests;

public class TextLineDiffTests
{
    [Fact]
    public void Finds_an_inserted_line()
    {
        var changes = TextLineDiff.Diff(new[] { "a", "b", "c" }, new[] { "a", "c" });

        Assert.Equal(
            new[] { (LineChangeKind.Same, "a"), (LineChangeKind.Add, "b"), (LineChangeKind.Same, "c") },
            changes.Select(c => (c.Kind, c.Text)).ToArray());
        Assert.Equal(1, changes[1].Index);
    }

    [Fact]
    public void Finds_removed_and_changed_lines()
    {
        var changes = TextLineDiff.Diff(new[] { "a", "x2", "c" }, new[] { "a", "x1", "c", "d" });

        // A changed line is shown as the old line (target) followed by the new line (source).
        Assert.Equal(
            new[]
            {
                (LineChangeKind.Same, "a"), (LineChangeKind.Remove, "x1"), (LineChangeKind.Add, "x2"),
                (LineChangeKind.Same, "c"), (LineChangeKind.Remove, "d")
            },
            changes.Select(c => (c.Kind, c.Text)).ToArray());
        Assert.Equal(new[] { 0, 1, 1, 2, 3 }, changes.Select(c => c.Index).ToArray());
    }

    [Fact]
    public void Identical_texts_have_only_unchanged_lines()
    {
        var changes = TextLineDiff.Diff(new[] { "a", "b" }, new[] { "a", "b" });

        Assert.Equal(2, changes.Count);
        Assert.All(changes, c => Assert.Equal(LineChangeKind.Same, c.Kind));
    }

    [Fact]
    public void Formatter_keeps_context_and_marks_skipped_runs()
    {
        var source = new[] { "1", "2", "3", "NEW", "4", "5", "6", "7", "8", "9", "10" };
        var target = new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "10" };

        var lines = LineDiffFormatter.Format(TextLineDiff.Diff(source, target), 1, 100);

        Assert.Equal(new[] { "  3", "+ NEW", "  4", "..." }, lines);
    }
}
