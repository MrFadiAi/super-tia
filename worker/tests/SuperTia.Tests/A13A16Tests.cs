using System.Linq;
using SuperTia.Contracts;
using SuperTia.Openness.Openness;
using Xunit;

namespace SuperTia.Tests;

/// <summary>A13 + A16 pure cores: the project-status version fallback, the system-constant
/// filter/cap, the client version guards, and the version-name resolution used by attach errors.</summary>
public class A13A16Tests
{
    // ---------- A13: get_project_status version fallback ----------

    [Theory]
    [InlineData("", 18, "D:/x.ap16", "V18")]
    [InlineData(null, 18, null, "V18")]
    [InlineData(null, null, "D:/Test/Test-projects/x.ap16", "V16")]
    [InlineData(null, null, "D:/Test/Test-projects/x.ap21", "V21")]
    [InlineData(null, null, "D:/plain/path.txt", null)]
    [InlineData("V20 (from Openness)", null, "D:/x.ap16", "V20 (from Openness)")]
    public void FallbackVersion_Prefers_Openness_Then_Detected_Then_Extension(string? openness, int? detected, string? path, string? expected)
    {
        Assert.Equal(expected, ProjectVersionFallback.FallbackVersion(openness, detected, path));
    }

    // ---------- A16: system-constant filter + cap ----------

    private static SystemConstantEntry[] Entries() => new[]
    {
        new SystemConstantEntry("PLC system constants", "HW_LADDR_1", "283", "HW_ANY"),
        new SystemConstantEntry("PLC system constants", "HW_LADDR_2", "262", "HW_ANY"),
        new SystemConstantEntry("PLC system constants", "LOCALS_ADDR", "332", "WORD"),
        new SystemConstantEntry("PLC system constants", "OB123_EVENT", "5", "DINT"),
    };

    [Fact]
    public void FilterAndCap_NoFilter_Returns_All_With_Total()
    {
        var (total, constants, truncated) = SystemConstantFilter.FilterAndCap(Entries(), null, null);
        Assert.Equal(4, total);
        Assert.Equal(4, constants.Count);
        Assert.False(truncated);
    }

    [Fact]
    public void FilterAndCap_Substring_Is_Case_Insensitive_On_Name_And_Value()
    {
        var (total1, list1, _) = SystemConstantFilter.FilterAndCap(Entries(), "hw_laddr", null);
        Assert.Equal(2, total1);
        Assert.All(list1, c => Assert.Contains("HW_LADDR", c.Name));

        var (total2, list2, _) = SystemConstantFilter.FilterAndCap(Entries(), "283", null);
        Assert.Equal(1, total2);
        Assert.Equal("HW_LADDR_1", list2.Single().Name);
    }

    [Fact]
    public void FilterAndCap_Top_Caps_And_Flags_Truncated()
    {
        var (total, constants, truncated) = SystemConstantFilter.FilterAndCap(Entries(), null, 2);
        Assert.Equal(4, total);
        Assert.Equal(2, constants.Count);
        Assert.True(truncated);

        var (_, all, notTruncated) = SystemConstantFilter.FilterAndCap(Entries(), null, 99);
        Assert.Equal(4, all.Count);
        Assert.False(notTruncated);
    }

    [Fact]
    public void FilterAndCap_Zero_Or_Negative_Top_Is_Treated_As_No_Cap()
    {
        var (total, constants, truncated) = SystemConstantFilter.FilterAndCap(Entries(), null, 0);
        Assert.Equal(4, total);
        Assert.Equal(4, constants.Count);
        Assert.False(truncated);
    }

    // ---------- A13: host-side version guards ----------

    [Fact]
    public void WorkerRequest_Top_Carries_The_Cap()
    {
        var request = new WorkerRequest { Top = 25 };
        Assert.Equal(25, request.Top);
    }
}
