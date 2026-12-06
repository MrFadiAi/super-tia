using SuperTia.Merge.Config;

namespace SuperTia.Merge.Tests;

/// <summary>
/// Where the settings file of a project lies and how the window finds it again (design of 1 December 2026, rule 3.5).
/// </summary>
public class SettingsFilesTests
{
    private static TiaMergeConfig ConfigFor(string project) =>
        new() { ProjectPath = project, Families = { new FamilyConfig { Name = "platform", PlcNamePattern = "^PLF" } } };

    private static string Settings(string folder, string file, string project)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, file);
        ConfigFor(project).Save(path);
        return path;
    }

    [Fact]
    public void The_settings_file_of_a_project_is_tiamerge_dash_the_project_in_the_folder()
    {
        Assert.Equal(Path.Combine(@"D:\Tools", "tiamerge-PACKER.json"), SettingsFiles.ForProject(@"D:\Tools", "PACKER.ap18"));
        Assert.Equal("state-PACKER", SettingsFiles.StateFolderOf("PACKER.ap18"));
    }

    [Fact]
    public void What_a_file_name_cannot_hold_becomes_an_underscore_and_nothing_becomes_project()
    {
        Assert.Equal(Path.Combine(@"D:\Tools", "tiamerge-LINE_1.json"), SettingsFiles.ForProject(@"D:\Tools", "LINE:1.ap17"));
        Assert.Equal("state-project", SettingsFiles.StateFolderOf(""));
    }

    [Fact]
    public void A_folder_lists_tiamerge_json_first_and_then_the_files_of_projects_by_name()
    {
        using var dir = new TempDir();
        Settings(dir.Path, "tiamerge-B.json", @"D:\B\B.ap18");
        Settings(dir.Path, "tiamerge.json", @"D:\A\A.ap18");
        Settings(dir.Path, "tiamerge-A.json", @"D:\Other\A.ap18");
        File.WriteAllText(Path.Combine(dir.Path, "tiamerge-notes.txt"), "");

        var files = SettingsFiles.InFolder(dir.Path);

        Assert.Equal(new[] { "tiamerge.json", "tiamerge-A.json", "tiamerge-B.json" }, files.Select(Path.GetFileName));
        Assert.Empty(SettingsFiles.InFolder(Path.Combine(dir.Path, "not-there")));
    }

    [Fact]
    public void The_file_of_a_project_is_found_by_its_project_file_name_in_the_first_folder_that_has_it()
    {
        using var dir = new TempDir();
        var here = Path.Combine(dir.Path, "here");
        var elsewhere = Path.Combine(dir.Path, "elsewhere");
        var old = Settings(here, "tiamerge.json", @"D:\Old\PLATVORMSTELLING.ap18");
        var packer = Settings(elsewhere, "tiamerge-PACKER.json", @"E:\Copies\PACKER 2026-11-30\PACKER.ap18");

        Assert.Equal(packer, SettingsFiles.FindFor("PACKER.ap18", new[] { here, elsewhere, Path.Combine(dir.Path, "missing") }));
        // In any letter case.
        Assert.Equal(old, SettingsFiles.FindFor("platvormstelling.ap18", new[] { here, elsewhere }));
        Assert.Null(SettingsFiles.FindFor("OTHER.ap18", new[] { here, elsewhere }));
    }

    [Fact]
    public void A_file_that_cannot_be_used_as_settings_is_skipped()
    {
        using var dir = new TempDir();
        var good = Settings(dir.Path, "tiamerge-GOOD.json", @"D:\G\G.ap18");
        File.WriteAllText(Path.Combine(dir.Path, "tiamerge-broken.json"), "{ not json");
        // Written without the check of the settings: a family without a pattern cannot be used.
        new TiaMergeConfig { ProjectPath = @"D:\X\X.ap18", Families = { new FamilyConfig { Name = "x" } } }.Save(Path.Combine(dir.Path, "tiamerge-x.json"));
        new TiaMergeConfig().Save(Path.Combine(dir.Path, "tiamerge-empty.json"));

        Assert.Equal(good, SettingsFiles.FindFor("G.ap18", new[] { dir.Path }));
        Assert.Null(SettingsFiles.FindFor("X.ap18", new[] { dir.Path }));
    }

    [Fact]
    public void The_file_with_exactly_the_name_of_the_project_comes_before_a_copy_that_names_the_same_project()
    {
        using var dir = new TempDir();
        // A copy somebody made by hand sorts before the real file by name, and says the same project inside.
        Settings(dir.Path, "tiamerge-PACKER - Copy.json", @"D:\P\PACKER.ap18");
        var real = Settings(dir.Path, "tiamerge-PACKER.json", @"D:\P\PACKER.ap18");

        Assert.Equal(real, SettingsFiles.FindFor("PACKER.ap18", new[] { dir.Path }));
    }
}
