using SuperTia.Merge.Diff;
using SuperTia.Merge.Exports;

namespace SuperTia.Merge.Tests;

public class DataDefinitionTests
{
    [Fact]
    public void Reads_a_global_db_with_nested_members()
    {
        var definition = DataDefinitionReader.Read(Fixtures.File("db_a.xml"));

        Assert.Equal("DB_LIJN", definition.Name);
        Assert.Equal("Optimized", definition.Header.Where(h => h.Key == "MemoryLayout").Select(h => h.Value).Single());
        Assert.Equal(
            new[]
            {
                "Static:PLATFORM_NUMMER", "Static:OVERZETTER_TYPE", "Static:OPTIES", "Static:OPTIES.PLUKSCHIJF",
                "Static:OPTIES.VISCON", "Static:NAAM"
            },
            definition.Members.Select(m => m.Key).ToArray());
        var platform = definition.Members[0];
        Assert.Equal("Int", platform.DataType);
        Assert.Equal("Retain", platform.Remanence);
        Assert.True(platform.HasStartValue);
        Assert.Equal("1", platform.StartValue);
        Assert.Equal("true", platform.Attributes.Single(a => a.Key == "BooleanAttribute:SetPoint").Value);
        Assert.Equal("KOLOM NUMMER BIJ OVERZETTER", definition.Members[1].Comment);
        Assert.False(definition.Members[5].HasStartValue);
    }

    [Fact]
    public void Reads_a_udt()
    {
        var definition = DataDefinitionReader.Read(Fixtures.File("udt_a.xml"));

        Assert.Equal("UDT_TEST", definition.Name);
        Assert.Equal("None:TEKST", definition.Members.Single().Key);
        Assert.Equal("Array[1..20] of String", definition.Members[0].DataType);
    }

    [Fact]
    public void Describes_header_value_and_structure_changes()
    {
        var source = DataDefinitionReader.Read(Fixtures.File("db_b.xml"));
        var target = DataDefinitionReader.Read(Fixtures.File("db_a.xml"));

        var lines = DataDefinitionDiff.Describe(source, target);

        Assert.Equal(
            new[]
            {
                "~ MemoryLayout: Optimized -> Standard",
                "~ Static:PLATFORM_NUMMER : start value 1 -> 5",
                "~ Static:OPTIES.VISCON : start value false -> true",
                "+ member Static:OPTIES.ROBOT : Bool := false",
                "- member Static:NAAM : String"
            },
            lines);
    }

    [Fact]
    public void Limits_the_number_of_lines()
    {
        var lines = DiffLimits.Apply(Enumerable.Range(1, 10).Select(i => "line " + i).ToList(), 4);

        Assert.Equal(new[] { "line 1", "line 2", "line 3", "line 4", "... (6 more lines)" }, lines);
    }
}
