using System.Text;
using System.Text.RegularExpressions;
using SuperTia.Merge.Exports;
using SuperTia.Merge.Model;
using Xunit;

namespace SuperTia.Merge.Tests;

/// <summary>
/// TIA Portal does not always write the lines "AutoNumber" and "MemoryLayout" of a block that was not changed. Seen in the
/// real project: the same OB1 came out of one reading with both lines and out of another without them. The reading completes
/// such an export with evidence, so that the block never looks different from itself.
/// </summary>
public class BlockExportCompletionTests
{
    private const string Project = "D:/p.ap18";

    // The same export as TIA Portal writes it without the two lines.
    private static string WithoutTheLines(string text) =>
        Regex.Replace(text, @"\r?\n\s*<AutoNumber>\w+</AutoNumber>|<MemoryLayout>\w+</MemoryLayout>\r?\n", "");

    private static string AnotherVersion(string text) => text.Replace("Component Name=\"MOTOR\"", "Component Name=\"MOTOR_2\"");

    [Fact]
    public void Two_exports_of_one_block_with_and_without_the_lines_have_the_same_core_hash_but_not_the_same_hash()
    {
        using var dir = new TempDir();
        var full = Fixtures.File("stl_a.xml");
        var bare = SnapshotBuilder.Copy(dir.Path, "bare.xml", full, WithoutTheLines);

        Assert.NotEqual(ExportCanonical.Hash(full), ExportCanonical.Hash(bare));
        Assert.Equal(ExportCanonical.CoreHash(full), ExportCanonical.CoreHash(bare));
        Assert.True(ExportCanonical.HasMemoryLayout(full));
        Assert.False(ExportCanonical.HasMemoryLayout(bare));
    }

    [Fact]
    public void The_core_hash_still_sees_a_real_change()
    {
        using var dir = new TempDir();
        var full = Fixtures.File("stl_a.xml");
        var changed = SnapshotBuilder.Copy(dir.Path, "changed.xml", full, AnotherVersion);

        Assert.NotEqual(ExportCanonical.CoreHash(full), ExportCanonical.CoreHash(changed));
    }

    [Fact]
    public void Instance_DBs_data_types_and_tag_tables_have_no_memory_layout_and_are_never_bare()
    {
        Assert.True(ExportCanonical.HasMemoryLayout(Fixtures.File("idb_test.xml")));
        Assert.True(ExportCanonical.HasMemoryLayout(Fixtures.File("udt_a.xml")));
        Assert.True(ExportCanonical.HasMemoryLayout(Fixtures.File("tags_a.xml")));
    }

    [Fact]
    public void A_block_without_its_lines_is_completed_with_the_same_block_on_another_PLC()
    {
        using var reading = new Reading();
        var complete = reading.Add("PLF-01A-PLC", "FC_TEST", "FC", Fixtures.File("stl_a.xml"));
        var bare = reading.Add("PLF-02A-PLC", "FC_TEST", "FC", Fixtures.File("stl_a.xml"), WithoutTheLines);
        Assert.NotEqual(complete.Hash, bare.Hash);

        var done = BlockExportCompletion.Complete(new[] { complete, bare }, new[] { bare }, reading.FileOf);

        Assert.Same(bare, Assert.Single(done));
        Assert.Equal((complete.Hash, complete.Bytes, complete.ContentHash), (bare.Hash, bare.Bytes, bare.ContentHash));
    }

    [Fact]
    public void A_block_without_its_lines_stays_as_it_is_when_the_other_PLC_has_another_version()
    {
        using var reading = new Reading();
        var otherVersion = reading.Add("PLF-01A-PLC", "FC_TEST", "FC", Fixtures.File("stl_a.xml"), AnotherVersion);
        var bare = reading.Add("PLF-02A-PLC", "FC_TEST", "FC", Fixtures.File("stl_a.xml"), WithoutTheLines);
        var before = (bare.Hash, bare.Bytes, bare.ContentHash);

        var done = BlockExportCompletion.Complete(new[] { otherVersion, bare }, new[] { bare }, reading.FileOf);

        Assert.Empty(done);
        Assert.Equal(before, (bare.Hash, bare.Bytes, bare.ContentHash));
    }

    [Fact]
    public void A_block_without_its_lines_is_completed_with_an_earlier_reading_when_that_export_can_be_brought_along()
    {
        using var reading = new Reading();
        var bare = reading.Add("PLF-01A-PLC", "FC_TEST", "FC", Fixtures.File("stl_a.xml"), WithoutTheLines);
        using var earlier = new Reading();
        var earlierRow = earlier.Add("PLF-01A-PLC", "FC_TEST", "FC", Fixtures.File("stl_a.xml"));
        var brought = new List<string>();

        var done = BlockExportCompletion.Complete(new[] { bare }, new[] { bare }, reading.FileOf, new[] { earlier.ToSnapshot() },
            (snapshot, hash) => { File.Copy(snapshot.ObjectPath(hash), reading.FileOf(hash)); brought.Add(hash); return true; });

        Assert.Same(bare, Assert.Single(done));
        Assert.Equal((earlierRow.Hash, earlierRow.ContentHash), (bare.Hash, bare.ContentHash));
        Assert.Equal(new[] { earlierRow.Hash }, brought);
        Assert.True(File.Exists(reading.FileOf(earlierRow.Hash)));
    }

    [Fact]
    public void The_earlier_reading_does_not_count_when_its_export_cannot_be_brought_along()
    {
        using var reading = new Reading();
        var bare = reading.Add("PLF-01A-PLC", "FC_TEST", "FC", Fixtures.File("stl_a.xml"), WithoutTheLines);
        using var earlier = new Reading();
        earlier.Add("PLF-01A-PLC", "FC_TEST", "FC", Fixtures.File("stl_a.xml"));

        var done = BlockExportCompletion.Complete(new[] { bare }, new[] { bare }, reading.FileOf, new[] { earlier.ToSnapshot() }, (snapshot, hash) => false);

        Assert.Empty(done);
    }

    [Fact]
    public void The_earlier_readings_are_loaded_one_by_one_until_one_shows_the_block_with_its_lines()
    {
        using var reading = new Reading();
        var bare = reading.Add("PLF-01A-PLC", "FC_TEST", "FC", Fixtures.File("stl_a.xml"), WithoutTheLines);
        using var unrelated = new Reading();
        unrelated.Add("PLF-01A-PLC", "FC_OTHER", "FC", Fixtures.File("stl_a.xml"));
        using var proof = new Reading();
        var proven = proof.Add("PLF-02A-PLC", "FC_TEST", "FC", Fixtures.File("stl_a.xml"));
        var taken = 0;
        IEnumerable<Snapshot> Readings()
        {
            taken++;
            yield return unrelated.ToSnapshot();
            taken++;
            yield return proof.ToSnapshot();
            taken++;
            throw new InvalidOperationException("a third reading is loaded although the block is completed");
        }

        var done = BlockExportCompletion.Complete(new[] { bare }, new[] { bare }, reading.FileOf, Readings(), (snapshot, hash) => true);

        Assert.Same(bare, Assert.Single(done));
        Assert.Equal(proven.Hash, bare.Hash);
        Assert.Equal(2, taken);
    }

    [Fact]
    public void When_the_block_comes_without_its_lines_on_every_PLC_an_earlier_reading_completes_them_all()
    {
        using var reading = new Reading();
        var first = reading.Add("PLF-01A-PLC", "FC_TEST", "FC", Fixtures.File("stl_a.xml"), WithoutTheLines);
        var second = reading.Add("PLF-02A-PLC", "FC_TEST", "FC", Fixtures.File("stl_a.xml"), WithoutTheLines);
        using var earlier = new Reading();
        var earlierRow = earlier.Add("PLF-02A-PLC", "FC_TEST", "FC", Fixtures.File("stl_a.xml"));
        var rows = new[] { first, second };

        var done = BlockExportCompletion.Complete(rows, rows, reading.FileOf, new[] { earlier.ToSnapshot() },
            (snapshot, hash) => { File.Copy(snapshot.ObjectPath(hash), reading.FileOf(hash)); return true; });

        Assert.Equal(rows, done);
        Assert.Equal(earlierRow.Hash, first.Hash);
        Assert.Equal(earlierRow.Hash, second.Hash);
    }

    [Fact]
    public void An_instance_DB_is_never_completed_and_no_earlier_reading_is_loaded_while_the_reading_itself_has_the_proof()
    {
        using var reading = new Reading();
        var complete = reading.Add("PLF-01A-PLC", "FC_TEST", "FC", Fixtures.File("stl_a.xml"));
        var bare1 = reading.Add("PLF-02A-PLC", "FC_TEST", "FC", Fixtures.File("stl_a.xml"), WithoutTheLines);
        var bare2 = reading.Add("PLF-03A-PLC", "FC_TEST", "FC", Fixtures.File("stl_a.xml"), WithoutTheLines);
        var instance = reading.Add("PLF-01A-PLC", "FC_TEST_DB", "InstanceDB", Fixtures.File("idb_test.xml"));

        var done = BlockExportCompletion.Complete(new[] { complete, bare1, bare2, instance }, new[] { bare1, bare2, instance }, reading.FileOf, Never());

        Assert.Equal(new[] { bare1, bare2 }, done);
        Assert.Equal(complete.Hash, bare1.Hash);
        Assert.Equal(complete.Hash, bare2.Hash);
    }

    [Fact]
    public void No_earlier_reading_is_loaded_when_nothing_is_bare()
    {
        using var reading = new Reading();
        var complete = reading.Add("PLF-01A-PLC", "FC_TEST", "FC", Fixtures.File("stl_a.xml"));

        var done = BlockExportCompletion.Complete(new[] { complete }, Array.Empty<ManifestEntry>(), reading.FileOf, Never());

        Assert.Empty(done);
    }

    /// <summary>Earlier readings that must not be loaded: taking the first one fails the test.</summary>
    private static IEnumerable<Snapshot> Never()
    {
        yield return NotToBeLoaded();
    }

    private static Snapshot NotToBeLoaded() => throw new InvalidOperationException("an earlier reading is loaded although nothing needs it");

    /// <summary>The exports of one reading, stored under the hash of their file as the reading stores them.</summary>
    private sealed class Reading : IDisposable
    {
        private readonly TempDir _dir = new();
        private readonly List<ManifestEntry> _rows = new();

        public Reading() => Directory.CreateDirectory(Folder);

        public string Folder => Path.Combine(_dir.Path, "objects");
        public string FileOf(string hash) => Path.Combine(Folder, hash + ".xml");

        public ManifestEntry Add(string plc, string name, string blockType, string source, Func<string, string>? change = null)
        {
            var text = change == null ? File.ReadAllText(source) : change(File.ReadAllText(source));
            var temp = Path.Combine(_dir.Path, "new.xml");
            File.WriteAllText(temp, text, new UTF8Encoding(true));
            var bytes = File.ReadAllBytes(temp);
            var hash = Hashing.Sha256Hex(bytes);
            // Two PLCs with the same export share one file, as in a real reading.
            if (File.Exists(FileOf(hash))) File.Delete(temp); else File.Move(temp, FileOf(hash));
            var row = new ManifestEntry
            {
                Plc = plc, Kind = ObjectKind.Block, BlockType = blockType, GroupPath = "", Name = name, Status = ExportStatus.Ok,
                Hash = hash, Bytes = bytes.Length, ContentHash = ExportCanonical.Hash(FileOf(hash))
            };
            _rows.Add(row);
            return row;
        }

        /// <summary>The reading as it is stored in the folder of readings: with snapshot.json and manifest.csv.</summary>
        public Snapshot ToSnapshot()
        {
            Snapshot.Write(_dir.Path, Project, new List<PlcInfo>(), _rows);
            return Snapshot.Load(_dir.Path);
        }

        public void Dispose() => _dir.Dispose();
    }
}
