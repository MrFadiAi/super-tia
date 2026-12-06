using System.Xml.Linq;
using SuperTia.Merge.Exports;

namespace SuperTia.Merge.Tests;

public class StlRendererTests
{
    [Fact]
    public void Reads_the_block_header()
    {
        var header = BlockExport.ReadHeader(BlockExport.Load(Fixtures.File("stl_a.xml")));

        Assert.Equal("FC", header.BlockType);
        Assert.Equal("FC_TEST", header.Name);
        Assert.Equal(10, header.Number);
        Assert.Equal("STL", header.Language);
        Assert.Equal("Optimized", header.Get("MemoryLayout"));
        Assert.False(header.Has("Interface"));
    }

    [Fact]
    public void Rejects_a_file_that_is_not_a_block_export()
    {
        var document = XDocument.Parse("<Document><SW.Tags.PlcTagTable ID=\"0\" /></Document>");

        Assert.Throws<InvalidDataException>(() => BlockExport.Root(document));
    }

    [Fact]
    public void Renders_statements_with_their_stable_ids()
    {
        var program = StlRenderer.Read(XDocument.Load(Fixtures.File("stl_a.xml")));

        Assert.Equal(2, program.Networks.Count);
        Assert.Equal("MOTOR AAN", program.Networks[0].Title);
        Assert.Equal(
            new[] { "A START", "= MOTOR", "CALL FB_TIM, TIM_DB(IN := START, Q)", "// L     16", "LABEL_X: NOP 0" },
            program.Networks[0].Statements.Select(s => s.Text).ToArray());
        Assert.Equal(new[] { "21", "22", "50", "60", "70" }, program.Networks[0].Statements.Select(s => s.UId).ToArray());
        Assert.Equal("MOTOR UIT", program.Networks[1].Title);
        Assert.Equal(2, program.Networks[1].Statements.Count);
    }

    [Fact]
    public void Maps_brackets_and_keeps_trailing_comments()
    {
        var program = StlRenderer.Read(XDocument.Load(Fixtures.File("stl_b.xml")));

        Assert.Equal(
            new[] { "A STOP", "= MOTOR_OFF", "A( X", "O Y // LET OP", ")" },
            program.Networks[1].Statements.Select(s => s.Text).ToArray());
    }
}
