using SuperTia.Merge;

namespace SuperTia.Merge.Tests;

public class GlobTests
{
    [Theory]
    [InlineData("DB_LIJN", "DB_LIJN", true)]
    [InlineData("db_lijn", "DB_LIJN", true)]
    [InlineData("DB_*", "DB_LIJN", true)]
    [InlineData("*archief*", "FOUTMELDINGEN/archief", true)]
    [InlineData("DB_?", "DB_1", true)]
    [InlineData("DB_?", "DB_12", false)]
    [InlineData("DB_*", "FC_X", false)]
    [InlineData("", "FC_X", false)]
    [InlineData("A+B", "A+B", true)]
    [InlineData("A+B", "AB", false)]
    public void Matches_wildcards_case_insensitively(string pattern, string value, bool expected)
    {
        Assert.Equal(expected, Glob.Matches(pattern, value));
    }

    [Theory]
    [InlineData("DB_(1)", "DB_(1)", true)]
    [InlineData("DB_(1)", "DB_1", false)]
    [InlineData("A|B", "A|B", true)]
    [InlineData("A|B", "A", false)]
    [InlineData("DB_(X", "DB_(X", true)]
    [InlineData("a(b)c", "ab)c", false)]
    public void Parentheses_and_pipes_are_literal_characters(string pattern, string value, bool expected)
    {
        Assert.Equal(expected, Glob.Matches(pattern, value));
    }
}
