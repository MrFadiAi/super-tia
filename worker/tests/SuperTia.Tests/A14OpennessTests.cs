using SuperTia.Contracts;
using Xunit;

namespace SuperTia.Tests;

/// <summary>Pure tests for the A14 Openness-side halves: the classic-row attribute mapping and
/// the PLC search forms of a bound HMI tag (the operand lane that lets the tracer find references
/// the auto-named HMI tag string can never match).</summary>
public class A14OpennessTests
{
    private static Dictionary<string, string> Attrs(params (string K, string V)[] pairs)
    {
        var map = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in pairs) map[k] = v;
        return map;
    }

    [Fact]
    public void Row_From_Attributes_Probes_Candidates_First_Hit_Wins()
    {
        var row = HmiTagSearchForms.RowFromAttributes(Attrs(
            ("Name", "KNOB_STOP_SPROEI"),
            ("Connected", "PLF_01A_PLC"),
            ("PlcTag", "\"DATA SPROEIEN\".BITS.KNOP_STOP_SPROEI"),
            ("Tag", "should-not-win-lower-priority"),
            ("Address", "%M2024.7")));
        Assert.NotNull(row);
        Assert.Equal("KNOB_STOP_SPROEI", row!.Name);
        Assert.Equal("PLF_01A_PLC", row.Connection);
        Assert.Equal("\"DATA SPROEIEN\".BITS.KNOP_STOP_SPROEI", row.PlcTag);
        Assert.Equal("%M2024.7", row.Address);
    }

    [Fact]
    public void Row_Without_Name_Is_Null()
    {
        Assert.Null(HmiTagSearchForms.RowFromAttributes(Attrs(("PlcTag", "x"))));
    }

    [Fact]
    public void Search_Forms_Name_Only_When_No_Row_Matches()
    {
        var rows = new List<HmiClassicTagRowInfo>
        {
            new() { Name = "OTHER_TAG", PlcTag = "\"DB\".Field" },
        };
        var (terms, addresses) = HmiTagSearchTermResolver.SearchForms("SOME_TAG", rows);
        Assert.Equal(new[] { "SOME_TAG" }, terms);
        Assert.Empty(addresses);
    }

    [Fact]
    public void Search_Forms_Add_Operand_Forms_For_Quoted_PlcTag()
    {
        var rows = new List<HmiClassicTagRowInfo>
        {
            new() { Name = "KNOB_STOP_SPROEI", PlcTag = "\"DATA SPROEIEN\".BITS.KNOP_STOP_SPROEI" },
        };
        var (terms, addresses) = HmiTagSearchTermResolver.SearchForms("KNOB_STOP_SPROEI", rows);
        Assert.Contains("KNOB_STOP_SPROEI", terms);
        Assert.Contains("\"DATA SPROEIEN\".BITS.KNOP_STOP_SPROEI", terms);
        Assert.Contains("DATA SPROEIEN.BITS.KNOP_STOP_SPROEI", terms);
        Assert.Contains("DATA SPROEIEN_BITS_KNOP_STOP_SPROEI", terms);
        Assert.Empty(addresses);
    }

    [Fact]
    public void Search_Forms_Address_Rides_The_Address_Lane()
    {
        var rows = new List<HmiClassicTagRowInfo>
        {
            new() { Name = "MOTOR_ON", Address = "%Q2024.0" },
        };
        var (terms, addresses) = HmiTagSearchTermResolver.SearchForms("MOTOR_ON", rows);
        Assert.Equal(new[] { "MOTOR_ON" }, terms);
        Assert.Equal(new[] { "%Q2024.0" }, addresses);
    }

    [Fact]
    public void Search_Forms_Unquoted_PlcTag_Adds_It_Once()
    {
        var rows = new List<HmiClassicTagRowInfo>
        {
            new() { Name = "T", PlcTag = "DB10.DBW0" },
        };
        var (terms, _) = HmiTagSearchTermResolver.SearchForms("T", rows);
        Assert.Equal(2, terms.Count);
        Assert.DoesNotContain("DB10.DBW0".Replace('.', '_'), terms);
    }
}
