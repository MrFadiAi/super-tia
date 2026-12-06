using SuperTia.Merge;

namespace SuperTia.Merge.Tests;

public class CommandLineTests
{
    [Fact]
    public void Parses_command_options_flags_and_equals_form()
    {
        var c = CommandLine.Parse(new[] { "diff", "--source", "01A", "--targets", "02A, 03B", "--verbose", "--out=D:\\r.md", "extra" });

        Assert.Equal("diff", c.Command);
        Assert.Equal("01A", c.Option("source"));
        Assert.Equal(new[] { "02A", "03B" }, c.OptionList("targets"));
        Assert.True(c.Flag("verbose"));
        Assert.Equal("D:\\r.md", c.Option("out"));
        Assert.Equal(new[] { "extra" }, c.Positional);
        Assert.Null(c.Option("missing"));
        Assert.False(c.Flag("missing"));
    }

    [Fact]
    public void Parses_no_arguments()
    {
        var c = CommandLine.Parse(Array.Empty<string>());

        Assert.Equal("", c.Command);
        Assert.Empty(c.Names);
        Assert.Empty(c.Flags);
    }

    [Fact]
    public void Option_names_ignore_case()
    {
        var c = CommandLine.Parse(new[] { "list", "--Config", "x.json" });

        Assert.Equal("x.json", c.Option("config"));
    }

    [Fact]
    public void The_command_may_come_after_options()
    {
        // tiamerge.cmd passes --config before the command.
        var c = CommandLine.Parse(new[] { "--config", "D:\\x\\tiamerge.json", "diff", "--family", "platform" });

        Assert.Equal("diff", c.Command);
        Assert.Equal("D:\\x\\tiamerge.json", c.Option("config"));
        Assert.Equal("platform", c.Option("family"));
        Assert.Empty(c.Positional);
    }

    [Fact]
    public void A_repeated_option_keeps_every_value()
    {
        // init uses several --family and --protect options; the last value alone would silently drop families.
        var c = CommandLine.Parse(new[] { "init", "--family", "platform=^PLF-", "--family", "carrousel=CARROUSEL$",
            "--protect", "platform:DB_LIJN", "--protect", "platform:DB_KAL" });

        Assert.Equal(new[] { "platform=^PLF-", "carrousel=CARROUSEL$" }, c.OptionList("family"));
        Assert.Equal(new[] { "platform:DB_LIJN", "platform:DB_KAL" }, c.OptionList("protect"));
        Assert.Equal("carrousel=CARROUSEL$", c.Option("family"));
        Assert.DoesNotContain("family", c.Flags);
    }

    [Fact]
    public void Options_without_a_value_are_flags_and_are_reported()
    {
        // A value that is forgotten, or an empty variable in a .cmd file: the next --option follows at once.
        var c = CommandLine.Parse(new[] { "diff", "--snapshot", "--source", "--family", "platform" });

        Assert.True(c.Flag("snapshot"));
        Assert.True(c.Flag("source"));
        Assert.Null(c.Option("snapshot"));
        Assert.Equal(new[] { "snapshot", "source" }, c.MissingValues("snapshot", "source", "family", "targets", "out"));
    }

    [Fact]
    public void Unknown_options_are_reported()
    {
        var c = CommandLine.Parse(new[] { "diff", "--snapthot", "x", "--family", "platform", "--verbos" });

        Assert.Equal(new[] { "snapthot", "verbos" }, c.UnknownOptions("config", "snapshot", "source", "family", "targets", "out"));
    }

    [Fact]
    public void A_value_that_starts_with_a_dash_is_still_a_value_after_an_equals_sign()
    {
        var c = CommandLine.Parse(new[] { "diff", "--out=-report.md" });

        Assert.Equal("-report.md", c.Option("out"));
    }
}
