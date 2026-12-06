using SuperTia.Merge;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Tests;

public class ObjectRefTests
{
    [Fact]
    public void Refs_with_same_kind_group_and_name_are_equal()
    {
        var a = new ObjectRef(ObjectKind.Block, "COMM_LOGGING_CHR", "FC_X");
        var b = new ObjectRef(ObjectKind.Block, "COMM_LOGGING_CHR", "FC_X");
        var c = new ObjectRef(ObjectKind.Block, "", "FC_X");

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, c);
        Assert.Equal("Block|COMM_LOGGING_CHR|FC_X", a.Key);
        Assert.Equal("COMM_LOGGING_CHR/FC_X", a.DisplayName);
        Assert.Equal("FC_X", c.DisplayName);
    }

    [Fact]
    public void Entry_exposes_its_ref_and_whether_it_was_exported()
    {
        var entry = new ManifestEntry { Kind = ObjectKind.Type, GroupPath = "KRAT", Name = "UDT_KRAT", Status = ExportStatus.Ok, Hash = "abc" };

        Assert.Equal(new ObjectRef(ObjectKind.Type, "KRAT", "UDT_KRAT"), entry.Ref);
        Assert.True(entry.IsExported);
        entry.Status = ExportStatus.Inconsistent;
        Assert.False(entry.IsExported);
    }

    [Fact]
    public void Sha256Hex_is_the_lowercase_hex_of_the_digest()
    {
        var hash = Hashing.Sha256Hex(System.Text.Encoding.UTF8.GetBytes("abc"));

        Assert.Equal(64, hash.Length);
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", hash);
    }
}
