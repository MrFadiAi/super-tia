using SuperTia.Merge.Diff;
using SuperTia.Merge.Exports;

namespace SuperTia.Merge.Tests;

public class TagSetTests
{
    [Fact]
    public void Reads_tags_and_constants_by_name()
    {
        var set = TagSet.Read(new[] { new TableSource { Name = "Default tag table", Path = Fixtures.File("tags_a.xml") } });

        Assert.Equal(new[] { "START", "TIMER_STOP" }, set.Tags.Values.Select(t => t.Name).ToArray());
        Assert.Equal("%I0.0", set.Tags["start"].Address);
        Assert.Equal("Bool", set.Tags["START"].DataType);
        Assert.Equal("Start knop", set.Tags["START"].Comment);
        Assert.Equal("Default tag table", set.Tags["START"].Table);
        Assert.Equal("1915", set.Constants["MAX_HOOGTE"].Value);
        Assert.Equal("Int", set.Constants["MAX_HOOGTE"].DataType);
    }

    [Fact]
    public void Describes_added_removed_and_changed_tags_and_constants()
    {
        var source = TagSet.Read(new[] { new TableSource { Name = "Default tag table", Path = Fixtures.File("tags_b.xml") } });
        var target = TagSet.Read(new[] { new TableSource { Name = "Default tag table", Path = Fixtures.File("tags_a.xml") } });

        var lines = TagSetDiff.Describe(source, target);

        Assert.Equal(
            new[]
            {
                "~ tag START : address %I0.0 -> %I0.1",
                "~ tag START : comment \"Start knop\" -> \"Startknop\"",
                "+ tag STOP : Bool %I0.2 (table Default tag table)",
                "- tag TIMER_STOP : Timer %T605 (table Default tag table)",
                "~ constant MAX_HOOGTE : value 1915 -> 2000",
                "+ constant MIN_HOOGTE : Int := 0 (table Default tag table)"
            },
            lines);
    }

    [Fact]
    public void Reports_a_tag_that_lives_in_another_table_without_calling_it_a_change()
    {
        var source = TagSet.Read(new[] { new TableSource { Name = "Default tag table", Path = Fixtures.File("tags_a.xml") } });
        var target = TagSet.Read(new[] { new TableSource { Name = "ALGEMEEN", Path = Fixtures.File("tags_algemeen.xml") } });

        var lines = TagSetDiff.Describe(source, target);

        Assert.Contains("i tag 'TIMER_STOP' is in table 'Default tag table' (source) and 'ALGEMEEN' (target)", lines);
        Assert.DoesNotContain(lines, l => l.Contains("TIMER_STOP") && (l.StartsWith("+") || l.StartsWith("-")));
    }

    [Fact]
    public void Compares_the_writable_flag_and_fingerprints_content_independent_of_the_table()
    {
        var writable = TagSet.Read(new[] { new TableSource { Name = "Default tag table", Path = Fixtures.File("tags_writable_a.xml") } });
        var locked = TagSet.Read(new[] { new TableSource { Name = "Default tag table", Path = Fixtures.File("tags_writable_b.xml") } });
        var moved = TagSet.Read(new[]
        {
            new TableSource { Name = "Default tag table", Path = Fixtures.File("tags_src_default.xml") },
            new TableSource { Name = "ALGEMEEN", Path = Fixtures.File("tags_src_algemeen.xml") }
        });
        var together = TagSet.Read(new[] { new TableSource { Name = "Default tag table", Path = Fixtures.File("tags_tgt_default.xml") } });

        Assert.Equal(new[] { "~ tag WACHT_OP_GET_DATA_IN_CAMERA_AANWEZIG : writable from outside false -> true" }, TagSetDiff.Describe(writable, locked));
        Assert.Equal(moved.Fingerprint(), together.Fingerprint());
        Assert.NotEqual(moved.Fingerprint(), writable.Fingerprint());
    }
}
