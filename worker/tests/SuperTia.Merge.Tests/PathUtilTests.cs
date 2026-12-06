using SuperTia.Merge;

namespace SuperTia.Merge.Tests;

public class PathUtilTests
{
    [Theory]
    [InlineData(@"D:\A\X.ap18", @"D:\A\X.ap18", true)]
    [InlineData(@"D:\A\X.ap18", @"d:\a\X.AP18", true)]
    [InlineData(@"D:\A\X.ap18", @"D:\A\\X.ap18", true)]
    [InlineData(@"D:\A\X.ap18", @"D:\B\X.ap18", false)]
    [InlineData(@"D:\A", @"D:\A\", true)]
    public void Compares_full_paths_ignoring_case_and_trailing_separators(string a, string b, bool expected)
    {
        Assert.Equal(expected, PathUtil.SamePath(a, b));
    }
}
