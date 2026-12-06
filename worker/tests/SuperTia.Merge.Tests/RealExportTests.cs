using System.Xml.Linq;
using SuperTia.Merge.Diff;
using SuperTia.Merge.Exports;

namespace SuperTia.Merge.Tests;

/// <summary>Regression tests on real V18 exports: OB1 of PLF-01A-PLC, which has one more call than the other 23 PLCs.</summary>
public class RealExportTests
{
    private static StlProgram Ob1(string plc) =>
        StlRenderer.Read(XDocument.Load(Fixtures.File("private/real/ob1-" + plc + ".xml")));

    [RealFact]
    public void The_only_difference_is_the_added_heartbeat_call()
    {
        var lines = StlDiff.Describe(Ob1("plf-01a"), Ob1("plf-02a"));

        Assert.Equal(new[] { "network 8 \"KRATTEN TRANSPORT\":", "  + CALL FC_HEARTBEAT_LOGGING_CHR" }, lines);
    }

    [RealFact]
    public void The_real_block_renders_with_sensible_text()
    {
        var program = Ob1("plf-02a");
        var statements = program.Networks.SelectMany(n => n.Statements).ToList();

        Assert.Equal("HOOFDPROGRAMMA", BlockExport.ReadHeader(XDocument.Load(Fixtures.File("private/real/ob1-plf-02a.xml"))).Name);
        Assert.Equal("OB", BlockExport.ReadHeader(XDocument.Load(Fixtures.File("private/real/ob1-plf-02a.xml"))).BlockType);
        // Facts of the real block on 2026-11-25: 10 networks with 262 statements in total.
        Assert.Equal(10, program.Networks.Count);
        Assert.Equal(262, statements.Count);
        Assert.Equal("KRATTEN TRANSPORT", program.Networks[7].Title);
        Assert.Contains(statements, s => s.Text == "CALL FC_CONTROL_LOGGING_CHR");
        Assert.Contains(statements, s => s.Text.StartsWith("A "));
        Assert.All(statements, s => Assert.NotEqual("", s.UId));
    }
}
