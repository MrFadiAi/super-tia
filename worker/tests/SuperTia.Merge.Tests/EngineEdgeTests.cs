using SuperTia.Merge;
using SuperTia.Merge.Diff;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Tests;

/// <summary>Edge cases of the mechanical parts that the review found untested.</summary>
public class EngineEdgeTests
{
    [Fact]
    public void Csv_round_trips_embedded_quotes_and_empty_fields()
    {
        var fields = new[] { "say \"hi\"", "a,\"b\",c", "", "\"", "x\"", "PLF-01A-PLC" };

        Assert.Equal(fields, Csv.ParseLine(Csv.FormatLine(fields)));
    }

    [Fact]
    public void Manifest_rejects_a_wrong_header_and_a_wrong_field_count()
    {
        using var dir = new TempDir();
        var snapshotDir = System.IO.Path.Combine(dir.Path, "snap");
        Snapshot.Write(snapshotDir, "p", new[] { new PlcInfo { Plc = "A", Family = "f" } }, new[] { new ManifestEntry { Plc = "A", Name = "X" } });
        var manifest = System.IO.Path.Combine(snapshotDir, Snapshot.ManifestFileName);
        var good = File.ReadAllText(manifest);

        File.WriteAllText(manifest, good.Replace("blockType", "blocktype", StringComparison.Ordinal));
        Assert.Throws<InvalidDataException>(() => Snapshot.Load(snapshotDir));
        File.WriteAllText(manifest, good.TrimEnd() + ",extra\n");
        Assert.Throws<InvalidDataException>(() => Snapshot.Load(snapshotDir));
    }

    [Fact]
    public void Repeated_lines_still_align_minimally()
    {
        var source = new[] { "a", "b", "a", "b", "c" };
        var target = new[] { "b", "a", "b", "c" };

        var changes = TextLineDiff.Diff(source, target);

        Assert.Equal(4, changes.Count(c => c.Kind == LineChangeKind.Same));
        Assert.Equal(source, changes.Where(c => c.Kind != LineChangeKind.Remove).Select(c => c.Text).ToArray());
        Assert.Equal(target, changes.Where(c => c.Kind != LineChangeKind.Add).Select(c => c.Text).ToArray());
    }

    [Fact]
    public void Above_the_table_limit_every_line_is_reported()
    {
        // 2001 x 2001 is more than the 4,000,000 cells of the table: the diff falls back to all added, all removed.
        var source = Enumerable.Range(0, 2001).Select(i => "s" + i).ToList();
        var target = Enumerable.Range(0, 2001).Select(i => "t" + i).ToList();

        var changes = TextLineDiff.Diff(source, target);

        Assert.Equal(2001, changes.Count(c => c.Kind == LineChangeKind.Add));
        Assert.Equal(2001, changes.Count(c => c.Kind == LineChangeKind.Remove));
        Assert.DoesNotContain(changes, c => c.Kind == LineChangeKind.Same);
    }

    [Fact]
    public void Every_diff_reproduces_both_sides()
    {
        var random = new Random(12345);
        const string alphabet = "abcdef";
        string[] Lines(int count) => Enumerable.Range(0, count).Select(_ => alphabet[random.Next(alphabet.Length)].ToString()).ToArray();

        for (var round = 0; round < 300; round++)
        {
            var source = Lines(random.Next(0, 41));
            var target = Lines(random.Next(0, 41));

            var changes = TextLineDiff.Diff(source, target);

            Assert.Equal(source, changes.Where(c => c.Kind != LineChangeKind.Remove).Select(c => c.Text).ToArray());
            Assert.Equal(target, changes.Where(c => c.Kind != LineChangeKind.Add).Select(c => c.Text).ToArray());
            // Same lines are a common subsequence: they appear in order in both sides.
            var same = changes.Where(c => c.Kind == LineChangeKind.Same).Select(c => c.Text).ToList();
            var position = -1;
            foreach (var line in same) position = Array.IndexOf(source, line, position + 1);
            Assert.True(same.Count == 0 || position >= 0);
        }
    }

    [Fact]
    public void The_formatter_truncates_with_a_count()
    {
        var changes = Enumerable.Range(0, 5).Select(i => new LineChange(LineChangeKind.Add, i.ToString(), i))
            .Concat(new[] { new LineChange(LineChangeKind.Same, "same", 5) }).ToList();

        var lines = LineDiffFormatter.Format(changes, 2, 3);

        Assert.Equal(new[] { "+ 0", "+ 1", "+ 2", "... (3 more lines)" }, lines);
    }
}
