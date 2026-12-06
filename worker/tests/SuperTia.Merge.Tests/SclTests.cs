using System.Xml.Linq;
using SuperTia.Merge.Diff;
using SuperTia.Merge.Exports;

namespace SuperTia.Merge.Tests;

public class SclRendererTests
{
    [Fact]
    public void Renders_structured_text_back_to_source_lines()
    {
        var lines = SclRenderer.RenderLines(XDocument.Load(Fixtures.File("scl_a.xml")));

        Assert.Equal(
            new[]
            {
                "// ===== network 1: BEREKENING =====",
                "// TEL A EN B OP",
                "TOTAAL := A + B;",
                "N := DINT_TO_LINT(TIME_TO_DINT(T));",
                "CALL FB_X(IN := A);"
            },
            lines);
    }
}

public class SclDiffTests
{
    [Fact]
    public void Identical_sources_have_no_differences()
    {
        var lines = SclRenderer.RenderLines(XDocument.Load(Fixtures.File("scl_a.xml")));

        Assert.Empty(SclDiff.Describe(lines, lines));
    }

    [Fact]
    public void Shows_an_added_line_with_context()
    {
        var source = SclRenderer.RenderLines(XDocument.Load(Fixtures.File("scl_b.xml")));
        var target = SclRenderer.RenderLines(XDocument.Load(Fixtures.File("scl_a.xml")));

        var lines = SclDiff.Describe(source, target);

        Assert.Equal(
            new[]
            {
                "  // TEL A EN B OP",
                "  TOTAAL := A + B;",
                "+ RESULT := TOTAAL * 2;",
                "  N := DINT_TO_LINT(TIME_TO_DINT(T));",
                "  CALL FB_X(IN := A);"
            },
            lines);
    }
}
