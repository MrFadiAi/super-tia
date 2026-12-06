using System.Text;
using System.Text.RegularExpressions;
using SuperTia.Merge.Config;
using SuperTia.Merge.Diff;
using SuperTia.Merge.Exports;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Tests;

/// <summary>
/// TIA Portal renumbers the statement ids (UId) and trims comments when a block is imported. Two exports are therefore compared without them.
/// </summary>
public class CanonicalHashTests
{
    private const string StatementIds = "UId=\"([0-9A-Fa-f]+)\"";

    [Fact]
    public void Ignores_statement_ids()
    {
        using var dir = new TempDir();
        var original = Fixtures.File("stl_a.xml");
        var renumbered = SnapshotBuilder.Copy(dir.Path, "renumbered.xml", original, text => Regex.Replace(text, StatementIds, "UId=\"9$1\""));

        Assert.NotEqual(Hashing.Sha256Hex(File.ReadAllBytes(original)), Hashing.Sha256Hex(File.ReadAllBytes(renumbered)));
        Assert.Equal(ExportCanonical.Hash(original), ExportCanonical.Hash(renumbered));
    }

    [Fact]
    public void Ignores_whitespace_around_texts_such_as_comments()
    {
        const string xml = "<Document><Engineering version=\"V18\" /><SW.Blocks.FC ID=\"0\"><AttributeList><Name>X</Name></AttributeList>" +
                          "<ObjectList><MultilingualText CompositionName=\"Comment\"><ObjectList><MultilingualTextItem CompositionName=\"Items\"><AttributeList>" +
                          "<Culture>en-US</Culture><Text> hello world </Text></AttributeList></MultilingualTextItem></ObjectList></MultilingualText></ObjectList></SW.Blocks.FC></Document>";
        using var dir = new TempDir();
        var padded = Path.Combine(dir.Path, "padded.xml");
        var trimmed = Path.Combine(dir.Path, "trimmed.xml");
        File.WriteAllText(padded, xml, new UTF8Encoding(true));
        File.WriteAllText(trimmed, xml.Replace(" hello world ", "hello world"), new UTF8Encoding(true));

        Assert.Equal(ExportCanonical.Hash(padded), ExportCanonical.Hash(trimmed));
    }

    [Fact]
    public void Sees_a_real_change()
    {
        using var dir = new TempDir();
        var original = Fixtures.File("stl_a.xml");
        var changed = SnapshotBuilder.Copy(dir.Path, "changed.xml", original, text => text.Replace("Component Name=\"MOTOR\"", "Component Name=\"MOTOR_2\""));

        Assert.NotEqual(ExportCanonical.Hash(original), ExportCanonical.Hash(changed));
    }

    [Fact]
    public void The_manifest_holds_the_canonical_hash_next_to_the_file_hash()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path, PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"))));

        var entry = Assert.Single(snapshot.Entries);
        Assert.Equal(Hashing.Sha256Hex(File.ReadAllBytes(Fixtures.File("stl_a.xml"))), entry.Hash);
        Assert.Equal(ExportCanonical.Hash(Fixtures.File("stl_a.xml")), entry.ContentHash);
        Assert.Equal(entry.ContentHash, entry.EqualityHash);
        // Without a logical hash (an object that could not be exported) the file hash decides.
        Assert.Equal(entry.Hash, new ManifestEntry { Hash = entry.Hash }.EqualityHash);
    }

    [Fact]
    public void A_snapshot_without_the_content_hash_column_is_refused_with_a_hint()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path, PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")));
        SnapshotBuilder.StripContentHashColumn(root);

        var error = Assert.Throws<InvalidDataException>(() => Snapshot.Load(root));
        Assert.Contains("older version", error.Message);
    }

    [Fact]
    public void Two_blocks_that_differ_only_in_statement_ids_are_the_same_object()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")));
        // PLF-02A-PLC got the block through an import: the file differs, the content does not.
        SnapshotBuilder.SetContent(root, "PLF-02A-PLC", "FC_TEST", SnapshotBuilder.Renumbered(root, Fixtures.File("stl_a.xml")));

        var diff = Differ.Compare("PLF-01A-PLC", "PLF-02A-PLC", Snapshot.Load(root), new FamilyConfig { Name = "platform", PlcNamePattern = "^PLF" });

        Assert.Equal(0, diff.CountOf(DiffCategory.Changed));
        Assert.Equal(1, diff.CountOf(DiffCategory.Same));
    }

    [Fact]
    public void The_family_matrix_counts_them_as_one_version()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")),
            PlcSpec.Create("PLF-03A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")));
        SnapshotBuilder.SetContent(root, "PLF-03A-PLC", "FC_TEST", SnapshotBuilder.Renumbered(root, Fixtures.File("stl_a.xml")));

        var matrix = Matrix.Compute(new FamilyConfig { Name = "platform", PlcNamePattern = "^PLF" }, Snapshot.Load(root));

        var o = Assert.Single(matrix.Objects);
        Assert.False(o.HasDrift);
        Assert.Equal(1, matrix.IdenticalObjects);
    }

    [Fact]
    public void Ignores_the_export_metadata_of_a_fresh_export()
    {
        using var dir = new TempDir();
        var original = Fixtures.File("stl_a.xml");
        // The V16 export wrapper plus the block's own Created/LastEdit lines, as a fresh export writes them.
        var padded = SnapshotBuilder.Copy(dir.Path, "padded.xml", original, text =>
        {
            var withInfo = text.Replace("<Engineering", "<DocumentInfo><Created>2026-12-06T17:24:52.0013893Z</Created><ExportSetting>x</ExportSetting>"
                + "<InstalledProducts><Product name=\"Portal\" version=\"V16\"/></InstalledProducts></DocumentInfo><Engineering");
            var i = withInfo.IndexOf("<AttributeList>", StringComparison.Ordinal);
            return withInfo.Insert(i + "<AttributeList>".Length, "<Created value=\"2026-12-06T17:00:00Z\" /><LastEdit>2026-12-06T16:00:00Z</LastEdit>");
        });
        var stripped = Path.Combine(dir.Path, "stripped.xml");
        File.Copy(padded, stripped);
        ExportCanonical.StripExportMetadata(stripped);

        Assert.NotEqual(Hashing.Sha256Hex(File.ReadAllBytes(original)), Hashing.Sha256Hex(File.ReadAllBytes(padded)));
        Assert.Equal(ExportCanonical.Hash(original), ExportCanonical.Hash(padded));
        Assert.DoesNotContain("<DocumentInfo>", File.ReadAllText(stripped));
        Assert.Equal(ExportCanonical.Hash(original), ExportCanonical.Hash(stripped));
    }

    [Fact]
    public void StripExportMetadata_leaves_a_non_xml_file_untouched()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "not-xml.xml");
        File.WriteAllText(path, "this is not xml at all");
        ExportCanonical.StripExportMetadata(path);

        Assert.Equal("this is not xml at all", File.ReadAllText(path));
    }

    [Fact]
    public void A_snapshot_of_another_tool_version_is_refused()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path, PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")));
        var infoFile = Path.Combine(root, Snapshot.InfoFileName);
        File.WriteAllText(infoFile, File.ReadAllText(infoFile).Replace(Tool.Version, "0.0.1"));
        var error = Assert.Throws<InvalidDataException>(() => Snapshot.Load(root));
        Assert.Contains("Take a new snapshot", error.Message);

        File.WriteAllText(infoFile, File.ReadAllText(infoFile).Replace("0.0.1", ""));
        Assert.Throws<InvalidDataException>(() => Snapshot.Load(root));
    }

    [Fact]
    public void Two_blocks_that_differ_only_in_export_metadata_are_the_same_object()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")));
        // PLF-02A-PLC's fresh V16 export: renumbered statement ids and the full export-metadata wrapper.
        var padded = SnapshotBuilder.Copy(dir.Path, "padded-02a.xml", Fixtures.File("stl_a.xml"), text =>
        {
            var withInfo = text.Replace("<Engineering", "<DocumentInfo><Created>2026-12-06T18:00:00.0000001Z</Created></DocumentInfo><Engineering");
            var i = withInfo.IndexOf("<AttributeList>", StringComparison.Ordinal);
            return withInfo.Insert(i + "<AttributeList>".Length, "<Created value=\"2026-12-06T18:00:00Z\" />");
        });
        SnapshotBuilder.SetContent(root, "PLF-02A-PLC", "FC_TEST", SnapshotBuilder.Renumbered(dir.Path, padded));

        var diff = Differ.Compare("PLF-01A-PLC", "PLF-02A-PLC", Snapshot.Load(root), new FamilyConfig { Name = "platform", PlcNamePattern = "^PLF" });

        Assert.Equal(0, diff.CountOf(DiffCategory.Changed));
        Assert.Equal(1, diff.CountOf(DiffCategory.Same));
    }
}
