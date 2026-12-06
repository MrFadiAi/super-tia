using SuperTia.Merge;

namespace SuperTia.Merge.Tests;

public class SmokeTests
{
    [Fact]
    public void Tool_reports_its_version()
    {
        Assert.Equal("Super Tia", Tool.Name);
        Assert.StartsWith("0.", Tool.Version);
    }
}
