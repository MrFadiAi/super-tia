using SuperTia.Merge.Config;
using SuperTia.Merge.Window;
using StringOrder = System.StringComparer;

namespace SuperTia.Merge.Tests;

/// <summary>
/// What is on the settings screen before it is saved (design of 1 December 2026, rules 3.2 and 3.4): the groups
/// with their PLCs, the objects that are never written, why it cannot be saved, and the settings file it makes.
/// </summary>
public class SettingsDraftTests
{
    private static readonly string[] All = PlcGroupsTests.Platform.Concat(PlcGroupsTests.Carrousel).ToArray();

    /// <summary>The settings file of the project as it is: a pattern written by hand, wider than what the window makes.</summary>
    private static TiaMergeConfig FileOfTheProject() => new()
    {
        ProjectPath = @"D:\Old\PLATVORMSTELLING.ap18",
        StateDir = "state",
        Families =
        {
            new FamilyConfig { Name = "platform", PlcNamePattern = @"^PLF-\d{1,2}[A-Z]-PLC$", Protected = { "DB_LIJN" }, Exclude = { "OLD_*" } },
            new FamilyConfig { Name = "carrousel", PlcNamePattern = @"^PLF_\d{2}[AB]_PLC_CARROUSEL$", Protected = { "DB_*" } }
        }
    };

    private static string PatternOf(TiaMergeConfig config, string family) => config.Families.Single(f => f.Name == family).PlcNamePattern;

    private static string[] Matching(string pattern) =>
        All.Where(p => System.Text.RegularExpressions.Regex.IsMatch(p, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            .OrderBy(p => p, StringOrder.OrdinalIgnoreCase).ToArray();

    [Fact]
    public void A_new_project_starts_with_what_the_names_propose()
    {
        var draft = SettingsDraft.Proposed(All);

        Assert.Equal(new[] { "PLC", "PLC_CARROUSEL" }, draft.Groups.Select(g => g.Name));
        Assert.All(draft.Groups, g => Assert.Equal("", g.OriginalName));
        Assert.Empty(draft.Ungrouped);
        Assert.Empty(draft.ProtectedOf(0));
        Assert.Equal("", draft.Problem);
    }

    [Fact]
    public void The_settings_of_a_file_show_its_groups_with_the_PLCs_their_patterns_match_and_the_rest_ungrouped()
    {
        var plcs = All.Append("SPECIAL_PLC").ToArray();

        var draft = SettingsDraft.From(FileOfTheProject(), plcs);

        Assert.Equal(new[] { "platform", "carrousel" }, draft.Groups.Select(g => g.Name));
        Assert.Equal(PlcGroupsTests.Platform.OrderBy(p => p, StringOrder.OrdinalIgnoreCase), draft.Groups[0].Plcs);
        Assert.Equal(new[] { "SPECIAL_PLC" }, draft.Ungrouped);
        Assert.Equal(new[] { "DB_LIJN" }, draft.ProtectedOf(0));
        Assert.True(draft.IsProtected(0, "db_lijn"));
        Assert.True(draft.IsProtected(1, "DB_HMI"));
        Assert.False(draft.IsProtected(0, "DB_HMI"));
        Assert.Equal("", draft.Problem);
    }
    [Fact]
    public void A_PLC_is_moved_to_another_group_and_out_of_the_groups_and_the_old_draft_does_not_change()
    {
        var before = SettingsDraft.Proposed(All);

        var moved = before.MovePlc("PLF-05A-PLC", 1);
        var gone = moved.MovePlc("PLF-05A-PLC", null);

        Assert.Contains("PLF-05A-PLC", moved.Groups[1].Plcs);
        Assert.DoesNotContain("PLF-05A-PLC", moved.Groups[0].Plcs);
        Assert.Equal(new[] { "PLF-05A-PLC" }, gone.Ungrouped);
        Assert.Contains("PLF-05A-PLC", before.Groups[0].Plcs);
        Assert.Empty(before.Ungrouped);
    }

    [Fact]
    public void A_group_with_another_name_keeps_its_protected_objects()
    {
        var draft = SettingsDraft.From(FileOfTheProject(), All).RenameGroup(0, "  the platforms ");

        Assert.Equal(new[] { "the platforms", "carrousel" }, draft.Groups.Select(g => g.Name));
        Assert.Equal(new[] { "DB_LIJN" }, draft.ProtectedOf(0));
        Assert.Equal(new[] { "DB_*" }, draft.ProtectedOf(1));
    }

    [Fact]
    public void A_new_group_is_empty_and_gets_a_name_that_is_free_and_a_removed_group_lets_its_PLCs_go()
    {
        var draft = SettingsDraft.Proposed(All).AddGroup();

        Assert.Equal("group 1", draft.Groups[2].Name);
        Assert.Empty(draft.Groups[2].Plcs);
        Assert.Equal("group 2", draft.AddGroup().Groups[3].Name);

        var removed = draft.RemoveGroup(0);

        Assert.Equal(new[] { "PLC_CARROUSEL", "group 1" }, removed.Groups.Select(g => g.Name));
        Assert.Equal(PlcGroupsTests.Platform.OrderBy(p => p, StringOrder.OrdinalIgnoreCase), removed.Ungrouped);
        // The group that is left is the first, and it keeps its protected objects.
        var left = SettingsDraft.From(FileOfTheProject(), All).RemoveGroup(1);
        Assert.Equal(new[] { "platform" }, left.Groups.Select(g => g.Name));
        Assert.Equal(new[] { "DB_LIJN" }, left.ProtectedOf(0));
    }

    [Fact]
    public void It_says_why_it_cannot_be_saved()
    {
        var proposed = SettingsDraft.Proposed(All);
        var overlapping = new TiaMergeConfig
        {
            Families = { new FamilyConfig { Name = "wide", PlcNamePattern = "^PLF" }, new FamilyConfig { Name = "other", PlcNamePattern = "01A" } }
        };

        Assert.Equal("Put at least one PLC in a group.", SettingsDraft.Proposed(new[] { "SPECIAL_PLC" }).Problem);
        Assert.StartsWith("Group group 1 has no PLC.", proposed.AddGroup().Problem);
        Assert.StartsWith("A group has no name.", proposed.RenameGroup(0, "  ").Problem);
        Assert.StartsWith("The name PLC is used twice.", proposed.RenameGroup(1, "plc").Problem);
        Assert.StartsWith("PLF-01A-PLC is in two groups: wide and other.", SettingsDraft.From(overlapping, All).Problem);
    }
    [Fact]
    public void A_group_that_keeps_its_PLCs_keeps_the_pattern_written_by_hand_also_under_another_name()
    {
        var file = FileOfTheProject();
        var draft = SettingsDraft.From(file, All).RenameGroup(0, "PLCs");

        var config = draft.ToConfig(file, @"D:\New\PLATVORMSTELLING.ap18");

        Assert.Equal(@"^PLF-\d{1,2}[A-Z]-PLC$", PatternOf(config, "PLCs"));
        Assert.Equal(@"^PLF_\d{2}[AB]_PLC_CARROUSEL$", PatternOf(config, "carrousel"));
        Assert.Equal(@"D:\New\PLATVORMSTELLING.ap18", config.ProjectPath);
        Assert.Equal("state", config.StateDir);
        Assert.Equal(new[] { "OLD_*" }, config.Families[0].Exclude);
        Assert.Equal(new[] { "DB_LIJN" }, config.Families[0].Protected);
        Assert.Equal(new[] { "DB_*" }, config.Families[1].Protected);
        Assert.Equal("", draft.Problem);
    }

    [Fact]
    public void A_group_whose_PLCs_changed_gets_a_pattern_that_matches_exactly_them()
    {
        var file = FileOfTheProject();
        var draft = SettingsDraft.From(file, All).MovePlc("PLF-05A-PLC", null);

        var config = draft.ToConfig(file, @"D:\New\PLATVORMSTELLING.ap18");

        Assert.StartsWith("^(?:PLF-01A-PLC|", PatternOf(config, "platform"));
        Assert.Equal(draft.Groups[0].Plcs.OrderBy(p => p, StringOrder.OrdinalIgnoreCase), Matching(PatternOf(config, "platform")));
        Assert.Equal(@"^PLF_\d{2}[AB]_PLC_CARROUSEL$", PatternOf(config, "carrousel"));
    }

    [Fact]
    public void A_new_project_gets_the_patterns_the_window_makes()
    {
        var config = SettingsDraft.Proposed(All).ToConfig(new TiaMergeConfig { StateDir = "state-PACKER" }, @"D:\P\PACKER.ap18");

        Assert.Equal(@"^PLF-\d{2}[AB]-PLC$", PatternOf(config, "PLC"));
        Assert.Equal(@"^PLF_\d{2}[AB]_PLC_CARROUSEL$", PatternOf(config, "PLC_CARROUSEL"));
        Assert.Equal(@"D:\P\PACKER.ap18", config.ProjectPath);
        Assert.Equal("state-PACKER", config.StateDir);
        Assert.True(config.Sync.Compile);
        Assert.True(config.Sync.RollbackPlcOnCompileError);
    }

    [Fact]
    public void Ticking_puts_the_name_on_the_protected_objects_and_unticking_takes_it_off()
    {
        var draft = SettingsDraft.Proposed(All);

        var ticked = draft.Protect(0, "DB_LIJN", on: true, new[] { "DB_LIJN", "FC_ONE" });

        Assert.Equal(new[] { "DB_LIJN" }, ticked.ProtectedOf(0));
        Assert.True(ticked.IsProtected(0, "db_lijn"));
        Assert.Empty(ticked.Protect(0, "DB_LIJN", on: false, new[] { "DB_LIJN" }).ProtectedOf(0));
        Assert.Empty(draft.ProtectedOf(0));
    }

    [Fact]
    public void Unticking_one_object_of_a_pattern_written_by_hand_keeps_the_others()
    {
        var objects = new[] { "DB_LIJN", "DB_SETTINGS", "DB_HMI", "FC_ONE" };
        var draft = SettingsDraft.From(FileOfTheProject(), All);

        var unticked = draft.Protect(1, "DB_SETTINGS", on: false, objects);

        Assert.Equal(new[] { "DB_LIJN", "DB_HMI" }, unticked.ProtectedOf(1));
        Assert.False(unticked.IsProtected(1, "DB_SETTINGS"));
        Assert.True(unticked.IsProtected(1, "DB_HMI"));
        // What a pattern covers already is protected: ticking it adds nothing.
        Assert.Equal(new[] { "DB_*" }, draft.Protect(1, "DB_HMI", on: true, objects).ProtectedOf(1));
    }

    [Fact]
    public void Two_groups_with_the_same_name_each_keep_their_own_protected_objects()
    {
        // While he types a name that another group has already, the name is used twice. Nothing may get mixed up then.
        var draft = SettingsDraft.From(FileOfTheProject(), All);

        var twice = draft.RenameGroup(1, "platform");

        Assert.Equal(new[] { "platform", "platform" }, twice.Groups.Select(g => g.Name));
        Assert.Equal(new[] { "DB_LIJN" }, twice.ProtectedOf(0));
        Assert.Equal(new[] { "DB_*" }, twice.ProtectedOf(1));
        Assert.StartsWith("The name platform is used twice.", twice.Problem);
        // A tick in the second group stays in the second group.
        var ticked = twice.Protect(1, "DB_SETTINGS", on: true, new[] { "DB_LIJN", "DB_SETTINGS" });
        Assert.Equal(new[] { "DB_LIJN" }, ticked.ProtectedOf(0));
        Assert.Equal(new[] { "DB_*" }, ticked.ProtectedOf(1));

        var back = twice.RenameGroup(1, "carrousel");

        Assert.Equal("", back.Problem);
        var config = back.ToConfig(FileOfTheProject(), @"D:\P\X.ap18");
        Assert.Equal(new[] { "DB_LIJN" }, config.Families[0].Protected);
        Assert.Equal(new[] { "DB_*" }, config.Families[1].Protected);
        // Removing the second group leaves the first as it was.
        var one = twice.RemoveGroup(1);
        Assert.Equal(new[] { "DB_LIJN" }, one.ProtectedOf(0));
        Assert.Equal(PlcGroupsTests.Platform.OrderBy(p => p, StringOrder.OrdinalIgnoreCase), one.Groups[0].Plcs);
    }

    [Fact]
    public void A_PLC_put_back_into_the_group_it_is_in_stands_there_once()
    {
        // He chooses another group in the question, thinks again, and clicks the PLC's own group. (A re-check found the PLC twice.)
        var draft = SettingsDraft.From(FileOfTheProject(), All);

        var back = draft.MovePlc("PLF-05A-PLC", 0);

        Assert.Equal(PlcGroupsTests.Platform.OrderBy(p => p, StringOrder.OrdinalIgnoreCase), back.Groups[0].Plcs);
        Assert.Equal("", back.Problem);
        // The group is still what its pattern matches, so the pattern written by hand is kept.
        Assert.Equal(@"^PLF-\d{1,2}[A-Z]-PLC$", PatternOf(back.ToConfig(FileOfTheProject(), @"D:\P\X.ap18"), "platform"));
    }

    [Fact]
    public void The_number_of_a_group_that_is_not_on_the_screen_changes_nothing()
    {
        var draft = SettingsDraft.Proposed(All);

        Assert.Same(draft, draft.RenameGroup(5, "x"));
        Assert.Same(draft, draft.RemoveGroup(-1));
        Assert.Same(draft, draft.MovePlc("PLF-01A-PLC", 7));
        Assert.Same(draft, draft.Protect(9, "DB_LIJN", on: true, new[] { "DB_LIJN" }));
        Assert.Empty(draft.ProtectedOf(9));
        Assert.False(draft.IsProtected(9, "DB_LIJN"));
    }
}
