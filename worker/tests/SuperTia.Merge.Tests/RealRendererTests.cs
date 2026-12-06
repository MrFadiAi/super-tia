using System.Xml.Linq;
using SuperTia.Merge.Diff;
using SuperTia.Merge.Exports;

namespace SuperTia.Merge.Tests;

/// <summary>
/// Regression tests on real STL and SCL exports. The first version of the renderers dropped named constants,
/// array indexes, template and call parameters, absolute and indirect addresses, region names and printed
/// call parameters twice, so such changes were reported as "differs in details that are not rendered".
/// </summary>
public class RealRendererTests
{
    private static StlProgram Stl(string name) => StlRenderer.Read(XDocument.Load(Fixtures.File("private/real/" + name + ".xml")));

    private static StlStatement Statement(StlProgram program, string networkTitle, string uid) =>
        program.Networks.Single(n => n.Title == networkTitle).Statements.Single(s => s.UId == uid);

    private static IReadOnlyList<string> Scl(string name) => SclRenderer.RenderLines(XDocument.Load(Fixtures.File("private/real/" + name + ".xml")));

    [RealFact]
    public void Stl_named_constants_are_rendered_by_name()
    {
        Assert.Equal("L ROOD", Statement(Stl("fc-signaalkolom"), "KLEUREN TOEKENNEN BIJ EEN BEPAALD NIVEAU", "94").Text);
    }

    [RealFact]
    public void Stl_array_indexes_are_part_of_the_operand()
    {
        Assert.StartsWith("A STAT_REG[0] // 1 = CONTROL UNIT READY", Statement(Stl("danfoss-30x-profibus"), "Uitlezen Status Bits", "242").Text);
    }

    [RealFact]
    public void Stl_absolute_local_addresses_are_rendered_as_in_the_source()
    {
        var program = Stl("fc-verwerk-rtc");

        Assert.Equal("L LB 2", Statement(program, "LEES TIJDKLOK", "28").Text);
        Assert.Equal("L LB 1", Statement(program, "LEES TIJDKLOK", "34").Text);
        Assert.Equal("L LB 0", Statement(program, "LEES TIJDKLOK", "40").Text);
    }

    [RealFact]
    public void Stl_indirect_addresses_keep_area_and_width()
    {
        Assert.Equal("L IW[IQ_TEMP.IQ_PCD03_INDEX2]", Statement(Stl("danfoss-30x-profibus"), "uitleeswaarden", "64").Text);
    }

    [RealFact]
    public void Stl_instruction_calls_show_template_and_parameters()
    {
        var text = Statement(Stl("fc-verwerk-rtc"), "LEES KLOK", "22").Text;

        Assert.StartsWith("CALL RD_LOC_T{date_type = Date_And_Time}(RET_VAL := ERROR_CODE, OUT := ", text);
    }

    [RealFact]
    public void A_changed_array_index_or_constant_is_seen_by_the_stl_diff()
    {
        using var dir = new TempDir();
        // STAT_REG[0] becomes STAT_REG[999] (statement 242 of the network "Uitlezen Status Bits").
        var indexOriginal = File.ReadAllText(Fixtures.File("private/real/danfoss-30x-profibus.xml"));
        var component = indexOriginal.IndexOf("Name=\"STAT_REG\" AccessModifier=\"Array\"", StringComparison.Ordinal);
        Assert.True(component > 0);
        var value = indexOriginal.IndexOf("<ConstantValue>0</ConstantValue>", component, StringComparison.Ordinal);
        Assert.True(value > component && value - component < 400);
        var indexPath = System.IO.Path.Combine(dir.Path, "index.xml");
        File.WriteAllText(indexPath, indexOriginal.Substring(0, value) + "<ConstantValue>999</ConstantValue>" + indexOriginal.Substring(value + "<ConstantValue>0</ConstantValue>".Length));
        var constOriginal = File.ReadAllText(Fixtures.File("private/real/fc-signaalkolom.xml"));
        var constPath = System.IO.Path.Combine(dir.Path, "constant.xml");
        File.WriteAllText(constPath, constOriginal.Replace("<Constant Name=\"ROOD\" />", "<Constant Name=\"GROEN\" />"));

        var indexLines = StlDiff.Describe(StlRenderer.Read(XDocument.Load(indexPath)), Stl("danfoss-30x-profibus"));
        var constLines = StlDiff.Describe(StlRenderer.Read(XDocument.Load(constPath)), Stl("fc-signaalkolom"));

        Assert.Contains(indexLines, l => l.TrimStart().StartsWith("~ A STAT_REG[999]") && l.EndsWith("was: A STAT_REG[0] // 1 = CONTROL UNIT READY"));
        Assert.Contains(constLines, l => l == "  ~ L GROEN    was: L ROOD");
    }

    [RealFact]
    public void Scl_lines_keep_constants_indexes_and_region_names()
    {
        var lines = Scl("fb-krat-register-3");

        Assert.Contains(lines, l => l.Contains("FOR T_POINTER := ARRAY_GROOTTE_GEWOGEN TO"));
        Assert.Contains(lines, l => l.Contains("IF IO_BUFFER_GEWOGEN[T_POINTER].D_KRAT_ID"));
        Assert.Contains(lines, l => l.Contains("IO_BUFFER_GEWOGEN[T_POINTER - 1]"));
        Assert.Contains(lines, l => l == "REGION KRAT_AFGEVOERD");
    }

    [RealFact]
    public void Scl_calls_render_each_parameter_once()
    {
        var lines = Scl("cyclic-interrupt");

        Assert.Contains(lines, l => l.Contains("LIMIT(IN := DB_BUFFER_PULSEN.TELLER,"));
        Assert.DoesNotContain(lines, l => l.Contains("value_type") || l.Contains(":=  :="));
    }

    [RealFact]
    public void A_changed_array_index_is_seen_by_the_scl_diff()
    {
        using var dir = new TempDir();
        // IO_BUFFER_GEWOGEN[T_POINTER] becomes IO_BUFFER_GEWOGEN[T_POINTER + 1] in its first occurrence.
        var original = File.ReadAllText(Fixtures.File("private/real/fb-krat-register-3.xml"));
        var component = original.IndexOf("<Component Name=\"IO_BUFFER_GEWOGEN\"", StringComparison.Ordinal);
        Assert.True(component > 0);
        var index = original.IndexOf("Name=\"T_POINTER\"", component, StringComparison.Ordinal);
        Assert.True(index > component && index - component < 400);
        var changedPath = System.IO.Path.Combine(dir.Path, "changed.xml");
        File.WriteAllText(changedPath, original.Substring(0, index) + "Name=\"T_POINTER + 1\"" + original.Substring(index + "Name=\"T_POINTER\"".Length));

        var lines = SclDiff.Describe(SclRenderer.RenderLines(XDocument.Load(changedPath)), Scl("fb-krat-register-3"));

        Assert.Contains(lines, l => l.StartsWith("-") && l.Contains("IO_BUFFER_GEWOGEN[T_POINTER]"));
        Assert.Contains(lines, l => l.StartsWith("+") && l.Contains("IO_BUFFER_GEWOGEN[T_POINTER + 1]"));
    }
}
