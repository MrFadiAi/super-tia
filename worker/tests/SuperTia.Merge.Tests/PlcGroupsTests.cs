using SuperTia.Merge.Window;

using StringOrder = System.StringComparer;

namespace SuperTia.Merge.Tests;

/// <summary>
/// Which PLCs belong together, proposed from their names: the heart of setting a project up in the window
/// (design of 1 December 2026, rule 3.1). The names are those of the PLATVORMSTELLING project.
/// </summary>
public class PlcGroupsTests
{
    private static readonly string[] Codes = Enumerable.Range(1, 12).SelectMany(n => new[] { n.ToString("00") + "A", n.ToString("00") + "B" }).ToArray();

    /// <summary>PLF-01A-PLC to PLF-12B-PLC.</summary>
    internal static readonly string[] Platform = Codes.Select(c => "PLF-" + c + "-PLC").ToArray();

    /// <summary>PLF_01A_PLC_CARROUSEL to PLF_12B_PLC_CARROUSEL.</summary>
    internal static readonly string[] Carrousel = Codes.Select(c => "PLF_" + c + "_PLC_CARROUSEL").ToArray();

    private static string[] Sorted(IEnumerable<string> names) => names.OrderBy(n => n, StringOrder.OrdinalIgnoreCase).ToArray();

    [Fact]
    public void The_48_PLCs_of_the_project_are_two_groups_and_nothing_is_left_out()
    {
        var proposal = PlcGroups.Propose(Platform.Concat(Carrousel).Reverse().ToArray());

        Assert.Equal(new[] { "PLC", "PLC_CARROUSEL" }, proposal.Groups.Select(g => g.Name));
        Assert.Equal(Sorted(Platform), proposal.Groups[0].Plcs);
        Assert.Equal(Sorted(Carrousel), proposal.Groups[1].Plcs);
        Assert.Empty(proposal.Ungrouped);
    }

    [Fact]
    public void Names_that_differ_only_in_digits_form_a_group_named_after_the_rest()
    {
        var proposal = PlcGroups.Propose(new[] { "STATION2_PLC", "STATION10_PLC", "STATION1_PLC" });

        Assert.Single(proposal.Groups);
        Assert.Equal("STATION_PLC", proposal.Groups[0].Name);
        // In name order, as everywhere in the window.
        Assert.Equal(new[] { "STATION10_PLC", "STATION1_PLC", "STATION2_PLC" }, proposal.Groups[0].Plcs);
        Assert.Empty(proposal.Ungrouped);
    }
    [Fact]
    public void A_PLC_that_is_alone_in_its_shape_and_a_name_without_digits_are_not_in_a_group()
    {
        var proposal = PlcGroups.Propose(new[] { "SPECIAL_PLC", "PLF-02B-PLC", "CPU1511C-1PN", "PLF-01A-PLC", "LINE7" });

        Assert.Single(proposal.Groups);
        Assert.Equal(new[] { "PLF-01A-PLC", "PLF-02B-PLC" }, proposal.Groups[0].Plcs);
        Assert.Equal(new[] { "CPU1511C-1PN", "LINE7", "SPECIAL_PLC" }, proposal.Ungrouped);
    }

    [Fact]
    public void When_two_shapes_give_the_same_name_those_take_what_comes_before_the_cell_code()
    {
        var proposal = PlcGroups.Propose(new[] { "CAR-02A-PLC", "PLF-01A-PLC", "Z-01A-DB", "PLF-02A-PLC", "CAR-01A-PLC", "Z-02B-DB" });

        Assert.Equal(new[] { "CAR", "PLF", "DB" }, proposal.Groups.Select(g => g.Name));
    }

    [Fact]
    public void A_name_that_is_used_then_as_well_gets_a_number()
    {
        var proposal = PlcGroups.Propose(new[] { "PLF_02A", "PLF-01B", "PLF-01A", "PLF_02B" });

        Assert.Equal(new[] { "PLF", "PLF 2" }, proposal.Groups.Select(g => g.Name));
        Assert.Equal(new[] { "PLF-01A", "PLF-01B" }, proposal.Groups[0].Plcs);
        Assert.Equal(new[] { "PLF_02A", "PLF_02B" }, proposal.Groups[1].Plcs);
    }

    [Fact]
    public void Letters_in_any_case_are_one_shape_and_names_are_trimmed_and_sorted()
    {
        var proposal = PlcGroups.Propose(new[] { " plf-02b-plc ", "PLF-01A-PLC", "PLF-01A-PLC" });

        Assert.Single(proposal.Groups);
        Assert.Equal(new[] { "PLF-01A-PLC", "plf-02b-plc" }, proposal.Groups[0].Plcs);
    }

    [Fact]
    public void A_second_cell_code_in_a_name_is_part_of_the_shape()
    {
        var proposal = PlcGroups.Propose(new[] { "PLF-01A-PLC-2B", "PLF-02A-PLC-3B" });

        Assert.Empty(proposal.Groups);
        Assert.Equal(2, proposal.Ungrouped.Count);
    }

    [Fact]
    public void Without_PLCs_there_is_nothing()
    {
        var proposal = PlcGroups.Propose(Array.Empty<string>());

        Assert.Empty(proposal.Groups);
        Assert.Empty(proposal.Ungrouped);
    }

    // ---- the pattern of a group (rule 3.2) ----------------------------------------------------------------------

    private static bool Matches(string pattern, string plc) =>
        System.Text.RegularExpressions.Regex.IsMatch(plc, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>The one thing the file must be right about: the pattern matches every PLC of the group and no other.</summary>
    private static void MatchesExactly(string pattern, IReadOnlyList<string> members, IReadOnlyList<string> all)
    {
        Assert.Equal(Sorted(members), Sorted(all.Where(plc => Matches(pattern, plc))));
    }

    [Fact]
    public void The_platform_PLCs_get_the_pattern_that_the_settings_file_of_the_project_has()
    {
        var pattern = PlcGroups.Pattern(Platform, Platform.Concat(Carrousel).ToList());

        Assert.Equal(@"^PLF-\d{2}[AB]-PLC$", pattern);
        MatchesExactly(pattern, Platform, Platform.Concat(Carrousel).ToList());
    }

    [Fact]
    public void The_carrousel_PLCs_get_their_pattern()
    {
        var all = Platform.Concat(Carrousel).ToList();

        var pattern = PlcGroups.Pattern(Carrousel, all);

        Assert.Equal(@"^PLF_\d{2}[AB]_PLC_CARROUSEL$", pattern);
        MatchesExactly(pattern, Carrousel, all);
    }

    [Fact]
    public void A_PLC_of_the_same_shape_outside_the_group_makes_a_list_of_the_PLCs()
    {
        var all = Platform.Concat(Carrousel).ToList();
        var members = Platform.Where(p => p != "PLF-05A-PLC").ToList();

        var pattern = PlcGroups.Pattern(members, all);

        Assert.StartsWith("^(?:PLF-01A-PLC|", pattern);
        Assert.Contains("|PLF-05B-PLC|", pattern);
        Assert.DoesNotContain("PLF-05A-PLC", pattern);
        MatchesExactly(pattern, members, all);
    }
    [Fact]
    public void A_PLC_of_another_shape_in_the_group_makes_a_list()
    {
        var members = Platform.Take(3).Concat(new[] { "SPECIAL_PLC" }).ToList();
        var all = Platform.Concat(Carrousel).Append("SPECIAL_PLC").ToList();

        var pattern = PlcGroups.Pattern(members, all);

        Assert.StartsWith("^(?:", pattern);
        Assert.Contains("|SPECIAL_PLC)", pattern);
        MatchesExactly(pattern, members, all);
    }

    [Fact]
    public void Cell_codes_of_one_and_two_digits_give_one_to_two_digits()
    {
        var members = new[] { "PLF-8A-PLC", "PLF-12B-PLC", "PLF-9A-PLC" };

        var pattern = PlcGroups.Pattern(members, members);

        Assert.Equal(@"^PLF-\d{1,2}[AB]-PLC$", pattern);
        MatchesExactly(pattern, members, members);
    }

    [Theory]
    [InlineData("PLF-03C-PLC")]
    [InlineData("PLF-01Z-PLC")]
    public void Three_different_letters_make_a_list(string third)
    {
        var members = new[] { "PLF-01A-PLC", "PLF-02B-PLC", third };

        var pattern = PlcGroups.Pattern(members, members);

        Assert.StartsWith("^(?:PLF-01A-PLC|", pattern);
        MatchesExactly(pattern, members, members);
    }

    [Fact]
    public void Four_digits_in_the_cell_code_make_a_list()
    {
        var members = new[] { "CPU1511C-1PN", "CPU1512C-1PN" };

        var pattern = PlcGroups.Pattern(members, members);

        Assert.StartsWith("^(?:CPU1511C-1PN|CPU1512C-1PN)$", pattern);
    }

    [Fact]
    public void Characters_that_mean_something_in_a_pattern_are_taken_literally()
    {
        var all = new[] { "PLF[1]-01A-PLC", "PLF[1]-02A-PLC", "PLF11-01A-PLC", "STATION.1_PLC", "STATION.2_PLC", "STATIONX1_PLC" };

        var around = PlcGroups.Pattern(all.Take(2).ToList(), all);
        var listed = PlcGroups.Pattern(all.Skip(3).Take(2).ToList(), all);

        Assert.Equal(@"^PLF\[1\]-\d{2}[A]-PLC$", around);
        MatchesExactly(around, all.Take(2).ToList(), all);
        Assert.Equal(@"^(?:STATION\.1_PLC|STATION\.2_PLC)$", listed);
        MatchesExactly(listed, all.Skip(3).Take(2).ToList(), all);
    }

    [Fact]
    public void An_empty_group_gets_a_pattern_that_matches_no_PLC()
    {
        var pattern = PlcGroups.Pattern(Array.Empty<string>(), Platform);

        MatchesExactly(pattern, Array.Empty<string>(), Platform);
    }

    // ---- what a review found ---------------------------------------------------------------------------------------------

    [Fact]
    public void A_group_whose_cell_code_ends_the_name_is_named_after_what_comes_before()
    {
        var proposal = PlcGroups.Propose(new[] { "PLC02B", "PLC12A", "PLC01A" });

        Assert.Equal(new[] { "PLC" }, proposal.Groups.Select(g => g.Name));
    }

    [Fact]
    public void A_backslash_in_a_PLC_name_is_taken_literally_in_the_list()
    {
        var all = new[] { @"PLC\1", @"PLC\2", "PLC1" };

        var pattern = PlcGroups.Pattern(all.Take(2).ToList(), all);

        Assert.Equal(@"^(?:PLC\\1|PLC\\2)$", pattern);
        MatchesExactly(pattern, all.Take(2).ToList(), all);
    }
}
