using System.Text.Json;
using SuperTia.Contracts;
using SuperTia.Merge.Exports;
using SuperTia.McpServer.Safety;
using Xunit;

namespace SuperTia.Tests;

public class PreviewDiffTests
{
    private const string StateJson = """
    [
      {"name":"Default tag table","folderPath":"/","tags":[
        {"name":"MOTOR_ON","dataType":"Bool","logicalAddress":"%Q0.0"},
        {"name":"SPEED","dataType":"Int","logicalAddress":"%IW4"}
      ],
       "userConstants":[
        {"name":"MAX_SPEED","dataType":"Int","value":"10"}
      ]},
      {"name":"KETTING","folderPath":"/","tags":[]}
    ]
    """;

    [Fact]
    public void CreateLineDiff_Insertion_Renders_One_Hunk_Not_Pair_Flagging()
    {
        var before = string.Join("\n", Enumerable.Range(1, 6).Select(i => "line " + i));
        var after = string.Join("\n", Enumerable.Range(1, 6).SelectMany(i => i == 3 ? new[] { "line 3", "line 3b inserted" } : new[] { "line " + i }));
        var diff = WriteSafetyTooling.CreateLineDiff(before, after);
        Assert.Contains("+++ requested", diff);
        Assert.Contains("+ line 3b inserted", diff);
        var removed = diff.Split('\n').Count(l => l.StartsWith("- "));
        Assert.Equal(0, removed);
    }

    [Fact]
    public void CreateLineDiff_Deletion_Renders_Minus_Hunk()
    {
        var before = string.Join("\n", Enumerable.Range(1, 6).Select(i => "line " + i));
        var after = string.Join("\n", Enumerable.Range(1, 5).Select(i => "line " + i));
        var diff = WriteSafetyTooling.CreateLineDiff(before, after);
        Assert.Contains("- line 6", diff);
        Assert.DoesNotContain("+ ", diff.Replace("+++ requested", ""));
    }

    [Fact]
    public void CreateLineDiff_Identical_Input_Gives_No_Body()
    {
        var diff = WriteSafetyTooling.CreateLineDiff("a\nb", "a\nb");
        Assert.DoesNotContain("\n+ ", diff);
        Assert.DoesNotContain("\n- ", diff);
    }

    [Fact]
    public void CanonicalText_Strips_Metadata_UIds_And_Trims()
    {
        var xml = """
<Document>
  <DocumentInfo><Created>2026-12-06T10:00:00.0000000Z</Created></DocumentInfo>
  <SW.Blocks.FC ID="0"><AttributeList><Name>FC_X</Name><Number>2</Number><Created>x</Created></AttributeList><ObjectList><SW.Blocks.CompileUnit ID="1" CompositionName="CompileUnits"><AttributeList><NetworkSource><StatementList><StlStatement UId="21"><LineComment Inserted="false"><Text>  padded  </Text></LineComment><StlToken Text="COMMENT" /></StlStatement></StatementList></NetworkSource></AttributeList></SW.Blocks.CompileUnit></ObjectList></SW.Blocks.FC>
</Document>
""";
        var canonical = ExportCanonical.CanonicalText(xml);
        Assert.NotNull(canonical);
        Assert.DoesNotContain("DocumentInfo", canonical);
        Assert.DoesNotContain("UId", canonical);
        Assert.DoesNotContain("padded  ", canonical);
    }

    [Fact]
    public void CanonicalText_Non_Xml_Returns_Null()
    {
        Assert.Null(ExportCanonical.CanonicalText("      L     0\n      T     \"X\""));
        Assert.Null(ExportCanonical.CanonicalText("key: value\n"));
    }

    [Fact]
    public void UpdateFormatGate_Rejects_Plain_Stl_On_V16_V18_Accepts_On_V21()
    {
        var stl = "// Network 1\n      L     0\n      T     \"X\"";
        Assert.NotNull(BlockXmlPreflight.ValidateForUpdateFormat(stl, 16));
        Assert.NotNull(BlockXmlPreflight.ValidateForUpdateFormat(stl, 18));
        Assert.Null(BlockXmlPreflight.ValidateForUpdateFormat(stl, 21));
        Assert.NotNull(BlockXmlPreflight.ValidateForUpdateFormat(stl, null));
    }

    [Fact]
    public void UpdateFormatGate_Accepts_Block_Export_Xml_Rejects_Other_Xml()
    {
        var ok = """<Document><SW.Blocks.FC><AttributeList><Name>FC_X</Name></AttributeList></SW.Blocks.FC></Document>""";
        Assert.Null(BlockXmlPreflight.ValidateForUpdateFormat(ok, 18));
        var other = """<Document><SomethingElse/></Document>""";
        Assert.NotNull(BlockXmlPreflight.ValidateForUpdateFormat(other, 18));
        var malformed = "<Document><unclosed>";
        Assert.NotNull(BlockXmlPreflight.ValidateForUpdateFormat(malformed, 18));
    }

    [Fact]
    public void TagDiff_Update_Shows_Changed_Fields_Only()
    {
        var diff = PreviewDiffBuilder.TagDiff(StateJson, "Default tag table", "/", "MOTOR_ON", dataType: "Int", logicalAddress: "%Q0.1");
        Assert.Contains("dataType: Bool -> Int", diff);
        Assert.Contains("logicalAddress: %Q0.0 -> %Q0.1", diff);
        Assert.DoesNotContain("name:", diff);
    }

    [Fact]
    public void TagDiff_Create_In_Known_Table_Names_Addition()
    {
        var diff = PreviewDiffBuilder.TagDiff(StateJson, "Default tag table", "/", "NEW_TAG", dataType: "Bool");
        Assert.Contains("+ NEW_TAG Bool (new in 'Default tag table')", diff);
    }

    [Fact]
    public void TagDiff_Missing_Table_Is_Honest()
    {
        var diff = PreviewDiffBuilder.TagDiff(StateJson, "NOPE", "/", "X", dataType: "Bool");
        Assert.Contains("was not found", diff);
        Assert.Contains("2 table(s)", diff);
    }

    [Fact]
    public void TagDiff_Rename_Shows_Name_Line()
    {
        var diff = PreviewDiffBuilder.TagDiff(StateJson, "Default tag table", "/", "MOTOR_ON", newName: "MOTOR_OFF");
        Assert.Contains("name: MOTOR_ON -> MOTOR_OFF", diff);
    }

    [Fact]
    public void TagDiff_No_Field_Change_Is_Stated()
    {
        var diff = PreviewDiffBuilder.TagDiff(StateJson, "Default tag table", "/", "MOTOR_ON", dataType: "Bool");
        Assert.Contains("changes no readable field", diff);
    }

    [Fact]
    public void ConstantDiff_Update_Shows_Value_Change()
    {
        var diff = PreviewDiffBuilder.ConstantDiff(StateJson, "Default tag table", "/", "MAX_SPEED", value: "20");
        Assert.Contains("value: 10 -> 20", diff);
    }

    [Fact]
    public void TagDeleteDiff_Shows_Removed_Row()
    {
        var diff = PreviewDiffBuilder.TagDeleteDiff(StateJson, "Default tag table", "/", "SPEED");
        Assert.Contains("- SPEED Int %IW4 (removed)", diff);
    }

    [Fact]
    public void ConstantDeleteDiff_Missing_Table_Is_Honest()
    {
        var diff = PreviewDiffBuilder.ConstantDeleteDiff(StateJson, "GHOST", "/", "X");
        Assert.Contains("was not found", diff);
    }
}
