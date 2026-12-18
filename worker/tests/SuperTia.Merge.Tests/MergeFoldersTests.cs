using System.Text.RegularExpressions;
using SuperTia.Merge.Config;
using SuperTia.Merge.Service;

namespace SuperTia.Merge.Tests;

/// <summary>Where Super Tia keeps the state of a project: one folder per project, keyed by its name and path (decision 3 of the port).</summary>
[Collection("merge-folders")]
public class MergeFoldersTests
{
    private sealed class Root : IDisposable
    {
        private readonly string _before = MergeFolders.Root;
        public TempDir Dir { get; } = new();

        public Root() => MergeFolders.Root = Path.Combine(Dir.Path, "rollout");

        public void Dispose()
        {
            MergeFolders.Root = _before;
            Dir.Dispose();
        }
    }

    [Fact]
    public void The_last_project_is_empty_when_none_is_remembered()
    {
        using var root = new Root();
        Assert.Equal("", MergeFolders.LastProject());
    }

    [Fact]
    public void The_last_project_round_trips_and_survives_a_new_read()
    {
        using var root = new Root();
        MergeFolders.RememberProject(@"D:\Projects\A.ap18");
        Assert.Equal(@"D:\Projects\A.ap18", MergeFolders.LastProject());
        // Another selection overwrites; null and empty keep what is remembered.
        MergeFolders.RememberProject(@"D:\Projects\B.ap18");
        Assert.Equal(@"D:\Projects\B.ap18", MergeFolders.LastProject());
        MergeFolders.RememberProject(null);
        Assert.Equal(@"D:\Projects\B.ap18", MergeFolders.LastProject());
        MergeFolders.RememberProject("");
        Assert.Equal(@"D:\Projects\B.ap18", MergeFolders.LastProject());
    }

    [Fact]
    public void A_corrupt_last_project_file_reads_as_empty()
    {
        using var root = new Root();
        Directory.CreateDirectory(MergeFolders.Root);
        File.WriteAllText(Path.Combine(MergeFolders.Root, "last-project.json"), "not json at all");
        Assert.Equal("", MergeFolders.LastProject());
    }

    [Fact]
    public void The_key_is_the_project_name_a_dash_and_eight_lower_case_hex_characters()
    {
        var key = MergeFolders.Key(@"D:\Projects\PLATVORMSTELLING.ap18");

        Assert.Matches(new Regex("^PLATVORMSTELLING-[0-9a-f]{8}$"), key);
    }

    [Fact]
    public void The_key_is_the_same_for_the_same_path_and_another_for_another_path()
    {
        var a = MergeFolders.Key(@"D:\Projects\PLATVORMSTELLING.ap18");
        var b = MergeFolders.Key(@"D:\Projects\PLATVORMSTELLING.ap18");
        var copy = MergeFolders.Key(@"D:\Projects\Copy\PLATVORMSTELLING.ap18");

        Assert.Equal(a, b);
        Assert.NotEqual(a, copy);
        Assert.StartsWith("PLATVORMSTELLING-", copy);
    }

    [Fact]
    public void The_path_counts_regardless_of_letter_case_and_the_name_keeps_its_spelling()
    {
        // Windows paths are the same whatever their case: the hash part is the same. The name is spelled as given.
        Assert.Equal(MergeFolders.Key(@"D:\Projects\PACKER.ap18").Substring(7), MergeFolders.Key(@"d:\projects\PACKER.ap18").Substring(7));
        Assert.StartsWith("PACKER-", MergeFolders.Key(@"D:\Projects\PACKER.ap18"));
        Assert.StartsWith("packer-", MergeFolders.Key(@"D:\Projects\packer.ap18"));
    }

    [Fact]
    public void Characters_a_folder_name_cannot_hold_become_underscores()
    {
        Assert.DoesNotContain(Path.GetInvalidFileNameChars(), MergeFolders.Key(@"D:\P\a:b.ap18"));
        Assert.StartsWith("a_b-", MergeFolders.Key(@"D:\P\a:b.ap18"));
    }

    [Fact]
    public void The_folder_and_the_settings_file_are_under_the_root()
    {
        using var root = new Root();

        var folder = MergeFolders.ProjectFolder(@"D:\Projects\PACKER.ap18");

        Assert.Equal(Path.Combine(MergeFolders.Root, MergeFolders.Key(@"D:\Projects\PACKER.ap18")), folder);
        Assert.Equal(Path.Combine(folder, "settings.json"), MergeFolders.SettingsFile(@"D:\Projects\PACKER.ap18"));
    }

    [Fact]
    public void The_settings_round_trip_keeps_the_project_the_version_and_the_groups_and_name_state_next_to_the_file()
    {
        using var root = new Root();
        var file = MergeFolders.SettingsFile(@"D:\Projects\PACKER.ap18");
        var config = MergeFolders.NewConfig(@"D:\Projects\PACKER.ap18", 21);
        config.Families.Add(new FamilyConfig { Name = "plc", PlcNamePattern = @"^PLC-\d{2}$", Protected = { "DB_LIJN" } });
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        config.Save(file);

        var loaded = TiaMergeConfig.Load(file);

        Assert.Equal(@"D:\Projects\PACKER.ap18", loaded.ProjectPath);
        Assert.Equal(21, loaded.TiaVersion);
        Assert.Equal("state", loaded.StateDir);
        Assert.Equal(Path.Combine(Path.GetDirectoryName(file)!, "state"), loaded.ResolveStateDir());
        Assert.Equal("plc", loaded.FamilyOf("PLC-01"));
        Assert.True(loaded.GetFamily("plc")!.IsProtected("DB_LIJN"));
        Assert.Equal(file, loaded.ConfigFilePath);
    }

    [Fact]
    public void The_settings_of_a_project_are_found_by_its_project_file_name()
    {
        using var root = new Root();
        var packer = MergeFolders.SettingsFile(@"D:\Projects\PACKER.ap18");
        Directory.CreateDirectory(Path.GetDirectoryName(packer)!);
        MergeFolders.NewConfig(@"D:\Projects\PACKER.ap18", 18).Save(packer);
        var other = MergeFolders.SettingsFile(@"D:\Other\OTHER.ap21");
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        MergeFolders.NewConfig(@"D:\Other\OTHER.ap21", 21).Save(other);

        Assert.Equal(packer, MergeFolders.SettingsFileOfProjectFileName("PACKER.ap18"));
        Assert.Equal(packer, MergeFolders.SettingsFileOfProjectFileName(@"X:\wherever\packer.AP18"));
        Assert.Equal(other, MergeFolders.SettingsFileOfProjectFileName("OTHER.ap21"));
        Assert.Null(MergeFolders.SettingsFileOfProjectFileName("NONE.ap18"));
        Assert.Null(MergeFolders.SettingsFileOfProjectFileName(""));
    }

    [Fact]
    public void A_file_that_is_not_settings_is_nobodys_settings()
    {
        using var root = new Root();
        var file = MergeFolders.SettingsFile(@"D:\Projects\PACKER.ap18");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "{ not json");

        Assert.Null(MergeFolders.SettingsFileOfProjectFileName("PACKER.ap18"));
    }

    [Fact]
    public void The_folders_a_new_project_gets_name_the_settings_file_and_state_next_to_it()
    {
        var folders = MergeFolders.FoldersFor(@"D:\Projects\PACKER.ap18");

        Assert.Equal(MergeFolders.SettingsFile(@"D:\Projects\PACKER.ap18"), folders.SettingsFile);
        Assert.Equal("state", folders.StateDir);
    }
    [Fact]
    public void A_project_uses_its_own_folders_settings_first()
    {
        using var root = new Root();
        var hig = @"D:\Projects\HIG\Plant.ap18";
        var bio = @"D:\Other\BIO\Plant.ap18";
        var own = MergeFolders.SettingsFile(hig);
        Directory.CreateDirectory(Path.GetDirectoryName(own)!);
        MergeFolders.NewConfig(hig, 18).Save(own);
        var bioFile = MergeFolders.SettingsFile(bio);
        Directory.CreateDirectory(Path.GetDirectoryName(bioFile)!);
        MergeFolders.NewConfig(bio, 18).Save(bioFile);

        Assert.Equal(own, MergeFolders.SettingsFileOfProject(hig));
        Assert.Equal(bioFile, MergeFolders.SettingsFileOfProject(bio));
    }

    [Fact]
    public void A_fresh_dated_copy_runs_on_the_newest_siblings_settings()
    {
        using var root = new Root();
        // Two dated copies in the same parent folder; the fresh one has no settings of its own. A sister
        // project with the same file name in another parent folder must not win over the same-project sibling.
        var old = @"D:\Projects\Plant 2026-12-16\Plant.ap18";
        var fresh = @"D:\Projects\Plant 2026-12-17\Plant.ap18";
        var oldFile = MergeFolders.SettingsFile(old);
        Directory.CreateDirectory(Path.GetDirectoryName(oldFile)!);
        MergeFolders.NewConfig(old, 18).Save(oldFile);
        var sister = @"D:\Elsewhere\Plant 2026-12-16\Plant.ap18";
        var sisterFile = MergeFolders.SettingsFile(sister);
        Directory.CreateDirectory(Path.GetDirectoryName(sisterFile)!);
        MergeFolders.NewConfig(sister, 18).Save(sisterFile);

        Assert.Equal(oldFile, MergeFolders.SettingsFileOfProject(fresh));
    }

    [Fact]
    public void A_project_with_no_settings_of_its_own_falls_back_to_the_file_name_rule()
    {
        using var root = new Root();
        var bio = @"D:\Projects\BIO\Plant.ap18";
        var bioFile = MergeFolders.SettingsFile(bio);
        Directory.CreateDirectory(Path.GetDirectoryName(bioFile)!);
        MergeFolders.NewConfig(bio, 18).Save(bioFile);
        var hig = @"D:\Elsewhere\HIG\Plant.ap18";

        Assert.Equal(bioFile, MergeFolders.SettingsFileOfProject(hig));
    }
}

public class MergeArgsTests
{
    [Fact]
    public void Nothing_empty_or_not_an_object_gives_empty_arguments()
    {
        Assert.Empty(MergeArgs.Parse(null).Names);
        Assert.Empty(MergeArgs.Parse("  ").Names);
        Assert.Empty(MergeArgs.Parse("[1,2]").Names);
        Assert.Empty(MergeArgs.Parse("{ not json").Names);
    }

    [Fact]
    public void Names_match_regardless_of_letter_case_and_values_come_as_string_bool_int_or_list()
    {
        var args = MergeArgs.Parse(@"{""Source"": ""01A"", ""Targets"": ""02A, 03B"", ""Only"": [""FC_*"", ""OB1""], ""Yes"": true, ""Row"": ""3"", ""Force"": ""false""}");

        Assert.Equal("01A", args.String("source"));
        Assert.Equal(new[] { "02A", "03B" }, args.Strings("targets"));
        Assert.Equal(new[] { "FC_*", "OB1" }, args.Strings("only"));
        Assert.True(args.Bool("yes"));
        Assert.Equal(3, args.Int("row"));
        Assert.False(args.Bool("force", true));
        Assert.Null(args.String("nothing"));
        Assert.False(args.Has("nothing"));
        Assert.Null(args.Int("source"));
    }

    [Fact]
    public void A_list_from_a_string_ignores_empty_parts_and_repeats()
    {
        Assert.Equal(new[] { "a", "b" }, MergeArgs.Parse(@"{""plc"": ""a,, b, A""}").Strings("plc"));
        Assert.Empty(MergeArgs.Parse("{}").Strings("plc"));
    }
}

public class MergeActionsTests
{
    [Fact]
    public void Every_action_is_known_by_name_regardless_of_case_and_has_a_prefix()
    {
        Assert.Equal("win.copy", MergeActions.Find("WIN.Copy")!.Name);
        Assert.Equal("cli", MergeActions.Find("cli.sync")!.Prefix);
        Assert.Equal("hmi", MergeActions.Find("hmi.read")!.Prefix);
        Assert.Equal("job", MergeActions.Find("job.status")!.Prefix);
        Assert.Null(MergeActions.Find("win.nothing"));
        Assert.Equal(MergeActions.All.Count, MergeActions.Names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Exactly_these_actions_write_to_the_project_and_the_copy_actions_can_be_stopped()
    {
        Assert.Equal(new[] { "cli.sync", "cli.rollback", "win.copy", "win.undo_last", "win.undo", "hmi.copy", "hmi.undo_last", "hmi.undo" }, MergeActions.WriteActions);
        Assert.True(MergeActions.Find("win.copy")!.CanStop);
        Assert.True(MergeActions.Find("cli.sync")!.CanStop);
        Assert.True(MergeActions.Find("hmi.copy")!.CanStop);
        Assert.False(MergeActions.Find("win.undo")!.CanStop);
        Assert.False(MergeActions.Find("win.status")!.Writes);
        Assert.False(MergeActions.Find("cli.plan")!.Writes);
    }

    [Fact]
    public void The_actions_that_connect_to_TIA_Portal_are_jobs_and_the_pure_steps_are_not()
    {
        Assert.True(MergeActions.Find("win.read")!.IsJob);
        Assert.True(MergeActions.Find("win.copy")!.IsJob);
        Assert.True(MergeActions.Find("win.open_settings")!.IsJob);
        Assert.True(MergeActions.Find("win.check_saved")!.IsJob);
        Assert.True(MergeActions.Find("cli.list")!.IsJob);
        Assert.True(MergeActions.Find("hmi.read")!.IsJob);
        Assert.False(MergeActions.Find("win.search")!.IsJob);
        Assert.False(MergeActions.Find("win.next")!.IsJob);
        Assert.False(MergeActions.Find("win.show_grid")!.IsJob);
        Assert.False(MergeActions.Find("win.status")!.IsJob);
        Assert.False(MergeActions.Find("job.status")!.IsJob);
    }

    [Fact]
    public void Every_win_and_hmi_action_gets_a_handler_from_the_actions_of_the_window()
    {
        var router = new MergeRouter(new MergeJobRegistry(), new MergeEngineThread("test"));
        var refusals = new MergeEngineRecorder(new WindowFlowTests.FakeEngine());
        WindowActions.Register(router, () => throw new InvalidOperationException(), () => "", refusals);
        HmiActions.Register((action, handler) => router.Register(action, handler), () => throw new InvalidOperationException(), () => "", refusals);

        foreach (var action in MergeActions.All.Where(a => a.Prefix is "win" or "hmi"))
            Assert.True(router.TryGetHandler(action.Name, out _), action.Name + " has no handler");
        Assert.False(router.TryGetHandler("cli.list", out _));
    }

}
