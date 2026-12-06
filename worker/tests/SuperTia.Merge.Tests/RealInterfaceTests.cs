using SuperTia.Merge.Diff;
using SuperTia.Merge.Exports;

namespace SuperTia.Merge.Tests;

/// <summary>
/// Regression tests on real DB exports. UDT-typed members are expanded under Sections > Section and array
/// element values are stored as Subelement elements; both must be flattened, or most start values are invisible.
/// </summary>
public class RealInterfaceTests
{
    [RealFact]
    public void Reads_typed_members_nested_in_sections()
    {
        var definition = DataDefinitionReader.Read(Fixtures.File("private/real/data-analoog.xml"));

        var member = definition.Members.FirstOrDefault(m => m.Path == "Mushroomscale platform1.Config.Scaling.2-point scaling.Cnt value 1");
        Assert.NotNull(member);
        Assert.Equal("Static", member!.Section);
        Assert.Equal("5134206.0", member.StartValue);
        Assert.Contains(definition.Members, m => m.Path == "Mushroomscale platform1.Config.Type of scaling" && m.StartValue == "2");
    }

    [RealFact]
    public void Reads_array_element_start_values()
    {
        var definition = DataDefinitionReader.Read(Fixtures.File("private/real/db-alarmen-algemeen.xml"));

        var element = definition.Members.FirstOrDefault(m => m.Path.EndsWith(".TEKST[0,1]"));
        Assert.NotNull(element);
        Assert.Equal("'DRAWER DETECTION FAULT'", element!.StartValue);
        Assert.Contains(definition.Members, m => m.Path.EndsWith(".TEKST[0,2]") && m.StartValue == "'HYDRAULIC PUMP FAULT'");
    }

    [RealFact]
    public void A_changed_array_element_value_is_described()
    {
        using var dir = new TempDir();
        var original = File.ReadAllText(Fixtures.File("private/real/db-alarmen-algemeen.xml"));
        var changed = original.Replace("<StartValue>'HYDRAULIC PUMP FAULT'</StartValue>", "<StartValue>'PUMP FAULT'</StartValue>");
        Assert.NotEqual(original, changed);
        var changedPath = System.IO.Path.Combine(dir.Path, "changed.xml");
        File.WriteAllText(changedPath, changed);

        var lines = DataDefinitionDiff.Describe(DataDefinitionReader.Read(changedPath), DataDefinitionReader.Read(Fixtures.File("private/real/db-alarmen-algemeen.xml")));

        var line = Assert.Single(lines);
        Assert.StartsWith("~ Static:TEKST.MELDING.TEKST[0,2] : start value 'HYDRAULIC PUMP FAULT' -> 'PUMP FAULT'", line);
    }

    [RealFact]
    public void A_changed_calibration_value_inside_a_typed_member_is_described()
    {
        using var dir = new TempDir();
        var original = File.ReadAllText(Fixtures.File("private/real/data-analoog.xml"));
        var changed = original.Replace("<StartValue>5134206.0</StartValue>", "<StartValue>6000000.0</StartValue>");
        Assert.NotEqual(original, changed);
        var changedPath = System.IO.Path.Combine(dir.Path, "changed.xml");
        File.WriteAllText(changedPath, changed);

        var lines = DataDefinitionDiff.Describe(DataDefinitionReader.Read(changedPath), DataDefinitionReader.Read(Fixtures.File("private/real/data-analoog.xml")));

        Assert.Equal(new[] { "~ Static:Mushroomscale platform1.Config.Scaling.2-point scaling.Cnt value 1 : start value 5134206.0 -> 6000000.0" }, lines);
    }
}
