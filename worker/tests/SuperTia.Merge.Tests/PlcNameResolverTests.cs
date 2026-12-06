using SuperTia.Merge;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Tests;

public class PlcNameResolverTests
{
    private static readonly PlcInfo[] Plcs =
    {
        new PlcInfo { Plc = "PLF-02A-PLC", Device = "PLF-01A-PLC_1", Family = "platform" },
        new PlcInfo { Plc = "PLF-12B-PLC", Device = "PLF-01B-PLC_11", Family = "platform" },
        new PlcInfo { Plc = "PLF_02A_PLC_CARROUSEL", Device = "PLF_01A_PLC_CARROUSEL_1", Family = "carrousel" }
    };

    [Theory]
    [InlineData("PLF-02A-PLC", null, "PLF-02A-PLC")]
    [InlineData("plf-02a-plc", null, "PLF-02A-PLC")]
    [InlineData("PLF-01A-PLC_1", null, "PLF-02A-PLC")]
    [InlineData(" 2A ", "platform", "PLF-02A-PLC")]
    [InlineData("02a", "platform", "PLF-02A-PLC")]
    [InlineData("12B", null, "PLF-12B-PLC")]
    [InlineData("PLF_02A_PLC_CARROUSEL", null, "PLF_02A_PLC_CARROUSEL")]
    public void Resolves_a_unique_name(string query, string? family, string expected)
    {
        var found = PlcNameResolver.Find(query, Plcs, family);

        Assert.Single(found);
        Assert.Equal(expected, found[0].Plc);
    }

    [Fact]
    public void A_cell_code_that_matches_two_families_needs_a_family()
    {
        Assert.Equal(2, PlcNameResolver.Find("2A", Plcs, null).Count);
    }

    [Fact]
    public void An_unknown_name_finds_nothing()
    {
        Assert.Empty(PlcNameResolver.Find("3C", Plcs, null));
    }

    [Fact]
    public void Describe_lists_the_candidates()
    {
        var text = PlcNameResolver.Describe("2A", Plcs);

        Assert.Contains("2A", text);
        Assert.Contains("PLF-02A-PLC", text);
        Assert.Contains("PLF_02A_PLC_CARROUSEL", text);
    }

    [Fact]
    public void The_family_filter_ignores_letter_case()
    {
        var found = PlcNameResolver.Find("PLF-02A-PLC", Plcs, "PLATFORM");

        Assert.Single(found);
    }
}
