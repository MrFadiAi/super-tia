using SuperTia.Merge.Config;
using SuperTia.Merge.Service;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;
using SuperTia.Merge.Window;

namespace SuperTia.Merge.Tests;

/// <summary>
/// The course of the settings screen of the PLC window, with a fake TIA Portal (design of 1 December 2026, section 2):
/// open it, change the groups and the protected objects, go back. Saving is the next part.
/// The project is the fixture of WindowRulesTests: PLF-01A-PLC, 02A, 02B, 08A and 08B.
/// </summary>
public class WindowFlowSettingsTests
{
    private const string Project = @"D:\Proj\Test.ap18";

    /// <summary>Settings for another project: the open project is not set up.</summary>
    private static TiaMergeConfig OtherSettings() => new() { ProjectPath = @"D:\Other\Other.ap18" };

    /// <summary>Settings of the open project: one group with only cell 8, DB_SETTINGS never written.</summary>
    private static TiaMergeConfig SettingsOfTheProject() => new()
    {
        ProjectPath = Project,
        Families = { new FamilyConfig { Name = "platform", PlcNamePattern = "^PLF-08", Protected = { "DB_SETTINGS" } } }
    };

    /// <summary>
    /// A window on the fixture project. Without settings for it (the standard) the project is not set up; the
    /// settings in use are for another project. With settings they are a file in the settings folder.
    /// </summary>
    private sealed class Setup : IDisposable
    {
        public readonly TempDir Dir = new();
        public readonly WindowFlowTests.FakeEngine Engine = new();
        public readonly WindowFlow Flow;
        public readonly string StateDir;
        public readonly string SettingsFolder;

        /// <summary>What the window logged.</summary>
        public readonly List<string> Log = new();

        /// <summary>withOwnValues: DB_SETTINGS has a version of its own on every PLC, as DB_LIJN has in the project.</summary>
        public Setup(TiaMergeConfig? settingsOfTheProject = null, bool withOwnValues = false, string? alsoOpen = null)
        {
            var snapshot = WindowRulesTests.Project(Path.Combine(Dir.Path, "project"));
            if (withOwnValues)
            {
                var copies = Path.Combine(Dir.Path, "copies");
                Directory.CreateDirectory(copies);
                for (var i = 0; i < 5; i++)
                {
                    var copy = SnapshotBuilder.Copy(copies, "db-" + i + ".xml", Fixtures.File("db_a.xml"), text => text.Replace("<StartValue>", "<StartValue>" + (i + 1)));
                    SnapshotBuilder.SetContent(snapshot, "PLF-" + new[] { "01A", "02A", "02B", "08A", "08B" }[i] + "-PLC", "DB_SETTINGS", copy);
                }
            }
            Engine.SnapshotOf = () => Snapshot.Load(snapshot);
            Engine.Projects.Add(WindowFlowTests.Portal(1, Project));
            // alsoOpen: a second TIA Portal instance with another project open.
            if (alsoOpen != null) Engine.Projects.Add(WindowFlowTests.Portal(2, alsoOpen));
            SettingsFolder = Path.Combine(Dir.Path, "settings");
            StateDir = Path.Combine(Dir.Path, "state");
            var settings = settingsOfTheProject == null ? OtherSettings() : Save(settingsOfTheProject);
            var serial = 0;
            Flow = new WindowFlow(Engine, settings, StateDir, () => "20261201-" + (100000 + ++serial), Log.Add);
            Flow.Pause = () => { };
            Flow.SettingsFolder = SettingsFolder;
            Flow.Search();
        }

        /// <summary>The file a new project gets when the window sets it up.</summary>
        public string FileOfTheProject => Path.Combine(SettingsFolder, "tiamerge-Test.json");

        /// <summary>The state folder of that file, relative to it as the window writes it.</summary>
        public string StateFolderOfTheProject => Path.Combine(SettingsFolder, "state-Test");

        private TiaMergeConfig Save(TiaMergeConfig settings)
        {
            Directory.CreateDirectory(SettingsFolder);
            settings.Save(Path.Combine(SettingsFolder, SettingsFiles.DefaultName));
            return TiaMergeConfig.Load(Path.Combine(SettingsFolder, SettingsFiles.DefaultName));
        }

        /// <summary>Every file in the settings folder: what the window wrote.</summary>
        public string[] FilesWritten => Directory.Exists(SettingsFolder) ? Directory.GetFiles(SettingsFolder).Select(Path.GetFileName).ToArray() : Array.Empty<string>();

        public void Dispose() => Dir.Dispose();
    }

    [Fact]
    public void On_a_project_without_settings_the_screen_opens_and_looks_the_PLCs_up()
    {
        using var rig = new Setup();
        var flow = rig.Flow;
        Assert.True(flow.SettingsNeeded);
        var changes = 0;
        flow.Changed += () => changes++;

        flow.OpenSettings();

        Assert.Equal(WindowState.Settings, flow.State);
        Assert.Equal(SettingsMode.NewProject, flow.SettingsOpenedAs);
        Assert.Equal(Project, rig.Engine.ListedProject);
        Assert.Equal(new[] { "PLC" }, flow.Groups.Select(g => g.Name));
        Assert.Equal(new[] { "PLF-01A-PLC", "PLF-02A-PLC", "PLF-02B-PLC", "PLF-08A-PLC", "PLF-08B-PLC" }, flow.Groups[0].Plcs);
        Assert.Empty(flow.Ungrouped);
        Assert.Empty(flow.ProjectPlcs.Select(p => p.Plc).Except(flow.Groups[0].Plcs));
        Assert.False(flow.IsBusy);
        Assert.Equal("", flow.SettingsProblem);
        Assert.True(changes > 0, "the window is told that the screen changed");
    }
    [Fact]
    public void With_settings_the_screen_shows_the_groups_of_the_file_and_what_it_protects()
    {
        using var rig = new Setup(SettingsOfTheProject());
        var flow = rig.Flow;
        Assert.False(flow.SettingsNeeded);

        flow.OpenSettings();

        Assert.Equal(WindowState.Settings, flow.State);
        Assert.Equal(SettingsMode.Change, flow.SettingsOpenedAs);
        Assert.Equal(new[] { "platform" }, flow.Groups.Select(g => g.Name));
        Assert.Equal(new[] { "PLF-08A-PLC", "PLF-08B-PLC" }, flow.Groups[0].Plcs);
        Assert.Equal(new[] { "PLF-01A-PLC", "PLF-02A-PLC", "PLF-02B-PLC" }, flow.Ungrouped);
        Assert.True(flow.IsProtected(0, "DB_SETTINGS"));
        // The screen names the file a save writes: the project's own file, also when the rules in use came from another folder.
        Assert.Equal(rig.FileOfTheProject, flow.SettingsFileToWrite);
        Assert.False(flow.SettingsFileExists);
    }

    [Fact]
    public void When_TIA_Portal_refuses_the_window_is_back_on_the_start_screen_with_the_reason()
    {
        using var rig = new Setup();
        rig.Engine.FailOnList = new WindowException("TIA Portal did not let Super Tia connect. Nothing was changed.");

        rig.Flow.OpenSettings();

        Assert.Equal(WindowState.Start, rig.Flow.State);
        Assert.Contains("did not let Super Tia connect", rig.Flow.Error);
        Assert.False(rig.Flow.IsBusy);
        Assert.Empty(rig.Flow.Groups);
    }

    [Fact]
    public void While_the_PLCs_are_looked_up_the_screen_is_busy_and_nothing_can_be_changed()
    {
        using var rig = new Setup();
        var flow = rig.Flow;
        var seen = new List<(WindowState State, bool Busy)>();
        var clicks = 0;
        flow.Changed += () =>
        {
            seen.Add((flow.State, flow.IsBusy));
            if (!flow.IsBusy) return;
            // A click that comes in while the engine works changes nothing.
            clicks++;
            flow.MovePlc("PLF-02A-PLC", null);
            flow.Back();
        };

        flow.OpenSettings();

        // The first thing the window hears is the settings screen that waits for the PLCs.
        Assert.Equal((WindowState.Settings, true), seen[0]);
        Assert.True(clicks > 0);
        Assert.Equal(WindowState.Settings, flow.State);
        Assert.Empty(flow.Ungrouped);
        Assert.Equal("", flow.Error);
    }

    [Fact]
    public void A_PLC_is_moved_a_group_renamed_made_and_removed_and_an_object_ticked_and_unticked()
    {
        using var rig = new Setup();
        var flow = rig.Flow;
        flow.OpenSettings();
        var changes = 0;
        flow.Changed += () => changes++;

        flow.MovePlc("PLF-02A-PLC", null);
        Assert.Contains("PLF-02A-PLC", flow.Ungrouped);
        flow.MovePlc("PLF-02A-PLC", 0);
        Assert.DoesNotContain("PLF-02A-PLC", flow.Ungrouped);
        flow.RenameGroup(0, " platform ");
        Assert.Equal(new[] { "platform" }, flow.Groups.Select(g => g.Name));
        flow.NewGroup();
        Assert.Equal(new[] { "platform", "group 1" }, flow.Groups.Select(g => g.Name));
        Assert.StartsWith("Group group 1 has no PLC.", flow.SettingsProblem);
        flow.RemoveGroup(1);
        Assert.Equal("", flow.SettingsProblem);
        flow.ToggleProtected(0, "DB_SETTINGS", on: true);
        Assert.True(flow.IsProtected(0, "DB_SETTINGS"));
        flow.ToggleProtected(0, "DB_SETTINGS", on: false);
        Assert.False(flow.IsProtected(0, "DB_SETTINGS"));

        // Every change is told to the window once.
        Assert.Equal(7, changes);
        Assert.Equal(WindowState.Settings, flow.State);
        Assert.Empty(rig.FilesWritten);
    }
    [Fact]
    public void Back_leaves_the_screen_without_writing_anything_and_the_actions_do_nothing_elsewhere()
    {
        using var rig = new Setup();
        var flow = rig.Flow;
        flow.OpenSettings();
        flow.MovePlc("PLF-02A-PLC", null);
        flow.ToggleProtected(0, "DB_SETTINGS", on: true);

        flow.Back();

        Assert.Equal(WindowState.Start, flow.State);
        Assert.Null(flow.SettingsOpenedAs);
        Assert.Empty(flow.Groups);
        Assert.Equal("", flow.SettingsProblem);
        Assert.Empty(rig.FilesWritten);
        flow.MovePlc("PLF-02A-PLC", 0);
        flow.NewGroup();
        Assert.Empty(flow.Groups);
    }

    [Fact]
    public void A_new_project_gets_its_file_in_the_settings_folder()
    {
        using var rig = new Setup();

        rig.Flow.OpenSettings();

        Assert.Equal(Path.Combine(rig.SettingsFolder, "tiamerge-Test.json"), rig.Flow.SettingsFileToWrite);
        Assert.False(rig.Flow.SettingsFileExists);
    }

    // ---- saving -------------------------------------------------------------------------------------------------------

    /// <summary>The project is set up as far as the groups: the file is written and the first reading ran.</summary>
    private static string SaveGroupsOf(Setup rig)
    {
        var flow = rig.Flow;
        flow.OpenSettings();
        flow.RenameGroup(0, "platform");
        flow.SaveGroups();
        return rig.FileOfTheProject;
    }

    [Fact]
    public void Saving_the_groups_writes_the_file_of_the_project_and_starts_the_first_reading()
    {
        using var rig = new Setup();
        var flow = rig.Flow;
        flow.OpenSettings();
        flow.RenameGroup(0, "platform");
        flow.MovePlc("PLF-02B-PLC", null);

        flow.SaveGroups();

        var file = rig.FileOfTheProject;
        Assert.True(File.Exists(file));
        var config = TiaMergeConfig.Load(file);
        Assert.Equal(Project, config.ProjectPath);
        Assert.Equal("state-Test", config.StateDir);
        Assert.Equal(new[] { "platform" }, config.Families.Select(f => f.Name));
        Assert.StartsWith("^(?:PLF-01A-PLC|", config.Families[0].PlcNamePattern);
        Assert.Empty(config.Families[0].Protected);
        Assert.Equal(file, flow.Config.ConfigFilePath);
        Assert.False(flow.SettingsNeeded);
        // The settings in use come from the state folder of the project, and the window remembers that the second step is next.
        Assert.Equal(rig.StateFolderOfTheProject, flow.Config.ResolveStateDir());
        Assert.True(File.Exists(Path.Combine(rig.StateFolderOfTheProject, WindowSettings.FileName)));
        // The first reading ran; the second step is next.
        Assert.Equal(WindowState.Settings, flow.State);
        Assert.Equal(SettingsMode.OwnValues, flow.SettingsOpenedAs);
        Assert.Equal("", flow.Error);
        Assert.Equal(new[] { "tiamerge-Test.json" }, rig.FilesWritten);
    }
    [Fact]
    public void After_the_first_reading_the_objects_with_own_values_are_proposed_and_ticked_and_saving_puts_them_in_the_file()
    {
        using var rig = new Setup(withOwnValues: true);
        var file = SaveGroupsOf(rig);
        var flow = rig.Flow;

        Assert.Equal(new[] { "DB_SETTINGS" }, flow.OwnValuesOf(0).Select(o => o.Name));
        Assert.Equal(5, flow.OwnValuesOf(0)[0].Versions);
        Assert.True(flow.IsProtected(0, "DB_SETTINGS"));
        Assert.Empty(TiaMergeConfig.Load(file).Families[0].Protected);
        // What is protected stands first in the list to tick.
        Assert.Equal("DB_SETTINGS", flow.ObjectsOfGroup(0)[0].Name);

        flow.SaveOwnValues();

        Assert.Equal(new[] { "DB_SETTINGS" }, TiaMergeConfig.Load(file).Families[0].Protected);
        Assert.Equal(WindowState.Pick, flow.State);
        Assert.Null(flow.SettingsOpenedAs);
    }

    [Fact]
    public void In_the_second_step_the_groups_cannot_be_changed_because_the_reading_belongs_to_them()
    {
        using var rig = new Setup(withOwnValues: true);
        SaveGroupsOf(rig);
        var flow = rig.Flow;

        // A group with another name, or a PLC out of it, would not go with the reading of before: the protected
        // objects of the file would not be found back (a review found that DB_SETTINGS was then copied to the others).
        flow.RenameGroup(0, "the cells");
        flow.MovePlc("PLF-08A-PLC", null);
        flow.NewGroup();
        flow.RemoveGroup(0);
        Assert.Equal(new[] { "platform" }, flow.Groups.Select(g => g.Name));
        Assert.Equal(5, flow.Groups[0].Plcs.Count);

        flow.SaveOwnValues();
        flow.Next();

        Assert.Equal(WindowState.Review, flow.State);
        Assert.Contains("DB_SETTINGS", flow.ProtectedNames);
        // It is not among the objects to copy, and no PLC gets an operation for it.
        Assert.DoesNotContain(flow.Objects, o => o.Name == "DB_SETTINGS");
        Assert.DoesNotContain(flow.Overview!.Plan.Targets.SelectMany(t => t.Operations), op => op.Name == "DB_SETTINGS");
        Assert.Equal(new[] { "DB_SETTINGS" }, TiaMergeConfig.Load(rig.FileOfTheProject).Families[0].Protected);
    }

    [Fact]
    public void Skipping_the_second_step_goes_on_and_it_does_not_come_back()
    {
        using var rig = new Setup(withOwnValues: true);
        var file = SaveGroupsOf(rig);
        var flow = rig.Flow;

        flow.SkipOwnValues();

        Assert.Equal(WindowState.Pick, flow.State);
        Assert.Empty(TiaMergeConfig.Load(file).Families[0].Protected);
        flow.Read();
        Assert.Equal(WindowState.Pick, flow.State);
    }

    [Fact]
    public void Was_the_window_closed_before_the_second_step_then_it_comes_after_the_next_reading()
    {
        using var rig = new Setup();
        var file = SaveGroupsOf(rig);

        // The window is started again on the state folder of the project.
        var again = new WindowFlow(rig.Engine, TiaMergeConfig.Load(file), rig.StateFolderOfTheProject, () => "20261201-200000") { Pause = () => { } };
        again.Search();

        Assert.Equal(Project, again.Project!.ProjectPath);
        again.Read();

        Assert.Equal(WindowState.Settings, again.State);
        Assert.Equal(SettingsMode.OwnValues, again.SettingsOpenedAs);
        Assert.Equal(new[] { "platform" }, again.Groups.Select(g => g.Name));
        Assert.Equal(5, again.Groups[0].Plcs.Count);
    }
    [Fact]
    public void What_has_a_problem_is_not_saved_and_the_reason_is_shown()
    {
        using var rig = new Setup();
        var flow = rig.Flow;
        flow.OpenSettings();
        flow.NewGroup();

        flow.SaveGroups();
        flow.SaveOwnValues();
        flow.SaveSettings();

        Assert.Equal(WindowState.Settings, flow.State);
        Assert.StartsWith("Group group 1 has no PLC.", flow.Error);
        Assert.Empty(rig.FilesWritten);
    }

    [Fact]
    public void A_file_that_is_there_already_is_replaced_only_when_asked()
    {
        using var rig = new Setup();
        Directory.CreateDirectory(rig.SettingsFolder);
        SettingsOfTheProject().Save(rig.FileOfTheProject);
        var flow = rig.Flow;
        flow.OpenSettings();

        Assert.True(flow.SettingsFileExists);
        flow.SaveGroups();
        Assert.StartsWith("tiamerge-Test.json exists already", flow.Error);
        Assert.Equal(SettingsOfTheProject().Families[0].PlcNamePattern, TiaMergeConfig.Load(rig.FileOfTheProject).Families[0].PlcNamePattern);

        flow.SaveGroups(replaceExisting: true);

        Assert.Equal(@"^PLF-\d{2}[AB]-PLC$", TiaMergeConfig.Load(rig.FileOfTheProject).Families[0].PlcNamePattern);
        Assert.Equal(WindowState.Settings, flow.State);
    }

    [Fact]
    public void A_file_that_cannot_be_written_gives_a_message_and_changes_nothing()
    {
        using var rig = new Setup();
        // A folder where the file should be.
        Directory.CreateDirectory(rig.FileOfTheProject);
        var flow = rig.Flow;
        flow.OpenSettings();

        flow.SaveGroups(replaceExisting: true);

        Assert.Equal(WindowState.Settings, flow.State);
        Assert.StartsWith("The settings file could not be written", flow.Error);
        Assert.True(flow.SettingsNeeded);
        Assert.Equal(SettingsMode.NewProject, flow.SettingsOpenedAs);
    }
    [Fact]
    public void Changing_the_settings_writes_the_file_in_use_keeps_what_it_had_and_is_back_on_the_start_screen()
    {
        using var rig = new Setup(SettingsOfTheProject());
        var flow = rig.Flow;
        flow.Read();
        Assert.Equal(WindowState.Pick, flow.State);
        flow.Back();
        flow.OpenSettings();
        flow.MovePlc("PLF-02A-PLC", 0);
        flow.RenameGroup(0, "the cells");
        flow.ToggleProtected(0, "FC_MYC", on: true);

        flow.SaveSettings();

        var file = Path.Combine(rig.SettingsFolder, "tiamerge.json");
        var config = TiaMergeConfig.Load(file);
        Assert.Equal(new[] { "the cells" }, config.Families.Select(f => f.Name));
        Assert.Equal(new[] { "DB_SETTINGS", "FC_MYC" }, config.Families[0].Protected);
        Assert.StartsWith("^(?:PLF-02A-PLC|", config.Families[0].PlcNamePattern);
        Assert.Equal(18, config.TiaVersion);
        Assert.Equal(file, flow.Config.ConfigFilePath);
        Assert.Equal(WindowState.Start, flow.State);
        Assert.Contains("The settings are saved", flow.Notice);
        // The reading belongs to the groups of before.
        Assert.Null(flow.Snapshot);
    }

    [Fact]
    public void Changing_nothing_keeps_the_pattern_that_was_written_by_hand()
    {
        using var rig = new Setup(SettingsOfTheProject());
        var flow = rig.Flow;
        flow.OpenSettings();

        flow.SaveSettings();

        Assert.Equal(@"^PLF-08", TiaMergeConfig.Load(Path.Combine(rig.SettingsFolder, "tiamerge.json")).Families[0].PlcNamePattern);
        Assert.Equal(WindowState.Start, flow.State);
    }

    // ---- the settings file of the project found at the start -----------------------------------------------------------

    [Fact]
    public void At_the_start_the_settings_file_of_the_open_project_is_taken_when_the_settings_found_are_for_another_project()
    {
        using var rig = new Setup();
        Directory.CreateDirectory(rig.SettingsFolder);
        SettingsOfTheProject().Save(rig.FileOfTheProject);
        var flow = rig.Flow;
        Assert.True(flow.SettingsNeeded);
        flow.FindSettingsFile = path => SuperTia.Merge.Model.BaselineReuse.SameProject(path, Project) ? rig.FileOfTheProject : null;

        flow.Search();

        Assert.Equal(Project, flow.Config.ProjectPath);
        Assert.Equal(rig.FileOfTheProject, flow.Config.ConfigFilePath);
        Assert.False(flow.SettingsNeeded);
        Assert.Null(flow.ReadRefusal);
        Assert.Equal(new[] { "platform" }, flow.ReadChoices.Select(c => c.Name));
        Assert.Equal(Project, flow.Project!.ProjectPath);
        Assert.Contains(rig.Log, line => line.Contains("Settings file of this project taken"));
    }

    [Fact]
    public void At_the_start_without_a_file_for_the_open_project_nothing_changes()
    {
        using var rig = new Setup();
        var flow = rig.Flow;
        flow.FindSettingsFile = _ => Path.Combine(rig.SettingsFolder, "not-there.json");

        flow.Search();

        Assert.True(flow.SettingsNeeded);
        Assert.Equal(@"D:\Other\Other.ap18", flow.Config.ProjectPath);
    }

    [Fact]
    public void At_the_start_a_file_for_the_project_that_cannot_be_used_is_named_in_the_log_and_changes_nothing()
    {
        using var rig = new Setup();
        Directory.CreateDirectory(rig.SettingsFolder);
        File.WriteAllText(rig.FileOfTheProject, "{ not settings");
        var flow = rig.Flow;
        flow.FindSettingsFile = _ => rig.FileOfTheProject;

        flow.Search();

        Assert.True(flow.SettingsNeeded);
        Assert.Contains(rig.Log, line => line.Contains("could not be used"));
    }

    // ---- what a review of the first version found ----------------------------------------------------------------------

    [Fact]
    public void Choosing_another_open_project_in_the_list_takes_the_settings_file_of_that_project()
    {
        // Two instances are open: this project (the settings found are for it) and SECOND.ap18, set up in the window before.
        const string second = @"D:\Proj\Second\SECOND.ap18";
        using var rig = new Setup(SettingsOfTheProject(), alsoOpen: second);
        Directory.CreateDirectory(rig.SettingsFolder);
        var secondFile = Path.Combine(rig.SettingsFolder, "tiamerge-SECOND.json");
        new TiaMergeConfig { ProjectPath = second, Families = { new FamilyConfig { Name = "line", PlcNamePattern = "^SECOND", Protected = { "DB_OWN" }, Exclude = { "OLD_*" } } } }.Save(secondFile);
        var flow = rig.Flow;
        flow.FindSettingsFile = name => SettingsFiles.FindFor(name, new[] { rig.SettingsFolder });
        Assert.Equal(Project, flow.Project!.ProjectPath);

        flow.SelectProject(flow.ProjectChoices.Single(p => p.ProjectName == "SECOND.ap18"));

        Assert.Equal(secondFile, flow.Config.ConfigFilePath);
        Assert.False(flow.SettingsNeeded);
        Assert.Null(flow.ReadRefusal);
        Assert.False(flow.SettingsFileExists);
        Assert.Equal(new[] { "line" }, flow.ReadChoices.Select(c => c.Name));

        // And back again: the settings of the first project are taken again.
        flow.SelectProject(flow.ProjectChoices.Single(p => p.ProjectName == "Test.ap18"));

        Assert.Equal(Path.Combine(rig.SettingsFolder, "tiamerge.json"), flow.Config.ConfigFilePath);
        Assert.Equal(new[] { "platform" }, flow.ReadChoices.Select(c => c.Name));
    }

    [Fact]
    public void A_project_without_a_settings_file_stays_not_set_up_when_it_is_chosen_in_the_list()
    {
        const string second = @"D:\Proj\Second\SECOND.ap18";
        using var rig = new Setup(SettingsOfTheProject(), alsoOpen: second);
        var flow = rig.Flow;
        flow.FindSettingsFile = name => SettingsFiles.FindFor(name, new[] { rig.SettingsFolder });

        flow.SelectProject(flow.ProjectChoices.Single(p => p.ProjectName == "SECOND.ap18"));

        Assert.Equal(second, flow.Project!.ProjectPath);
        Assert.True(flow.SettingsNeeded);
        Assert.StartsWith("This project is not set up for Super Tia yet", flow.ReadRefusal);
    }

    [Fact]
    public void While_two_groups_have_the_same_name_nothing_gets_mixed_up()
    {
        // While he types a name that another group has already, the name is used twice.
        using var rig = new Setup(SettingsOfTheProject());
        var flow = rig.Flow;
        flow.OpenSettings();
        flow.NewGroup();
        flow.MovePlc("PLF-01A-PLC", 1);
        flow.ToggleProtected(1, "FC_MYC", on: true);

        flow.RenameGroup(1, "PLATFORM");

        Assert.StartsWith("The name platform is used twice.", flow.SettingsProblem);
        Assert.True(flow.IsProtected(0, "DB_SETTINGS"));
        Assert.False(flow.IsProtected(0, "FC_MYC"));
        Assert.True(flow.IsProtected(1, "FC_MYC"));
        Assert.False(flow.IsProtected(1, "DB_SETTINGS"));
        // What is typed in the second box changes the second group only.
        flow.RenameGroup(1, "cells");
        Assert.Equal("", flow.SettingsProblem);
        Assert.Equal(new[] { "platform", "cells" }, flow.Groups.Select(g => g.Name));
        Assert.Equal(new[] { "PLF-08A-PLC", "PLF-08B-PLC" }, flow.Groups[0].Plcs);
        Assert.Equal(new[] { "PLF-01A-PLC" }, flow.Groups[1].Plcs);

        flow.SaveSettings();

        var config = TiaMergeConfig.Load(Path.Combine(rig.SettingsFolder, "tiamerge.json"));
        Assert.Equal(new[] { "platform", "cells" }, config.Families.Select(f => f.Name));
        Assert.Equal(new[] { "DB_SETTINGS" }, config.Families[0].Protected);
        Assert.Equal(new[] { "FC_MYC" }, config.Families[1].Protected);
    }

    // ---- what a review found, second part -----------------------------------------------------------------------------

    [Fact]
    public void When_the_settings_change_nothing_of_an_earlier_reading_stays_on_the_screen()
    {
        using var rig = new Setup(SettingsOfTheProject());
        var flow = rig.Flow;
        flow.Read();
        Assert.NotNull(flow.ReadAt);
        flow.Back();
        flow.OpenSettings();
        flow.RenameGroup(0, "cells");

        flow.SaveSettings();

        Assert.Null(flow.ReadAt);
        Assert.Equal("", flow.SnapshotDir);
        Assert.Null(flow.ProjectState);
        Assert.Equal("", flow.ReadingSummary);
    }

    [Fact]
    public void After_the_second_step_was_saved_a_window_started_again_does_not_come_back_to_it()
    {
        using var rig = new Setup(withOwnValues: true);
        var file = SaveGroupsOf(rig);
        rig.Flow.SaveOwnValues();

        var again = ReadWithANewWindow(rig, file);

        Assert.Equal(WindowState.Pick, again.State);
    }

    [Fact]
    public void After_the_second_step_was_skipped_a_window_started_again_does_not_come_back_to_it_either()
    {
        using var rig = new Setup();
        var file = SaveGroupsOf(rig);
        rig.Flow.SkipOwnValues();

        var again = ReadWithANewWindow(rig, file);

        Assert.Equal(WindowState.Pick, again.State);
    }

    [Fact]
    public void A_reading_that_does_not_work_after_the_groups_were_saved_leaves_the_start_screen_and_step_2_comes_after_the_next_reading()
    {
        using var rig = new Setup();
        var flow = rig.Flow;
        flow.OpenSettings();
        flow.RenameGroup(0, "platform");
        rig.Engine.FailOnRead = new WindowException("TIA Portal did not let Super Tia connect. Nothing was changed.");

        flow.SaveGroups();

        Assert.Equal(WindowState.Start, flow.State);
        Assert.Contains("did not let Super Tia connect", flow.Error);
        Assert.True(File.Exists(rig.FileOfTheProject));

        rig.Engine.FailOnRead = null;
        flow.Read();

        Assert.Equal(WindowState.Settings, flow.State);
        Assert.Equal(SettingsMode.OwnValues, flow.SettingsOpenedAs);
    }

    [Fact]
    public void Back_in_the_second_step_keeps_it_for_the_next_reading()
    {
        using var rig = new Setup();
        var flow = rig.Flow;
        SaveGroupsOf(rig);

        flow.Back();

        Assert.Equal(WindowState.Start, flow.State);
        flow.Read();
        Assert.Equal(WindowState.Settings, flow.State);
        Assert.Equal(SettingsMode.OwnValues, flow.SettingsOpenedAs);
    }

    [Fact]
    public void After_a_group_got_another_name_on_the_screen_its_objects_with_own_values_are_still_found()
    {
        using var rig = new Setup(SettingsOfTheProject(), withOwnValues: true);
        var flow = rig.Flow;
        // The objects with own values are proposed from a reading.
        flow.Read();
        flow.Back();
        flow.OpenSettings();

        flow.RenameGroup(0, "cells");

        Assert.Equal(new[] { "DB_SETTINGS" }, flow.OwnValuesOf(0).Select(o => o.Name));
        Assert.Contains(flow.ObjectsOfGroup(0), o => o.Name == "DB_SETTINGS");
    }

    [Fact]
    public void In_Change_an_object_with_own_values_that_is_not_protected_yet_is_proposed_but_not_ticked()
    {
        using var rig = new Setup(new TiaMergeConfig { ProjectPath = Project, Families = { new FamilyConfig { Name = "platform", PlcNamePattern = "^PLF" } } },
            withOwnValues: true);
        var flow = rig.Flow;
        flow.Read();
        flow.Back();
        flow.OpenSettings();

        Assert.Equal(new[] { "DB_SETTINGS" }, flow.OwnValuesOf(0).Select(o => o.Name));
        Assert.False(flow.IsProtected(0, "DB_SETTINGS"));
    }

    [Fact]
    public void In_Change_a_new_group_without_a_PLC_is_not_saved()
    {
        using var rig = new Setup(SettingsOfTheProject());
        var flow = rig.Flow;
        flow.OpenSettings();
        flow.NewGroup();

        flow.SaveSettings();

        Assert.Equal(WindowState.Settings, flow.State);
        Assert.StartsWith("Group group 1 has no PLC.", flow.Error);
        Assert.Equal(@"^PLF-08", TiaMergeConfig.Load(Path.Combine(rig.SettingsFolder, "tiamerge.json")).Families[0].PlcNamePattern);
    }

    [Fact]
    public void A_window_that_must_keep_its_state_folder_stays_in_it_also_with_the_settings_of_a_new_project()
    {
        // The demo: it never writes in the state folder of the settings, which can be those of a real project.
        using var rig = new Setup();
        rig.Flow.KeepStateFolder = true;

        SaveGroupsOf(rig);

        Assert.Equal(rig.FileOfTheProject, rig.Flow.Config.ConfigFilePath);
        Assert.True(File.Exists(Path.Combine(rig.StateDir, WindowSettings.FileName)));
        Assert.False(Directory.Exists(rig.StateFolderOfTheProject));
    }

    /// <summary>The window is started again on the state folder of the project, and reads.</summary>
    private static WindowFlow ReadWithANewWindow(Setup rig, string file)
    {
        var again = new WindowFlow(rig.Engine, TiaMergeConfig.Load(file), rig.StateFolderOfTheProject, () => "20261201-200000") { Pause = () => { } };
        again.Search();
        again.Read();
        return again;
    }

    // ---- what a re-check of the fixes found ----------------------------------------------------------------------------

    [Fact]
    public void A_demo_that_keeps_its_state_folder_is_not_written_into_a_settings_file_by_Always_keep()
    {
        // A re-check found: "Always keep this object per PLC" wrote the settings file and left the state folder of the demo.
        using var rig = new Setup(SettingsOfTheProject());
        rig.Flow.KeepStateFolder = true;
        var file = Path.Combine(rig.SettingsFolder, "tiamerge.json");
        var flow = rig.Flow;
        flow.Read();
        flow.Next();
        Assert.Equal(WindowState.Review, flow.State);
        var before = File.ReadAllText(file);

        flow.AlwaysKeep("HOOFDPROGRAMMA");

        Assert.Equal(before, File.ReadAllText(file));
        Assert.Contains("HOOFDPROGRAMMA", flow.Config.GetFamily("platform")!.Protected);
        Assert.Equal(rig.SettingsFolder, Path.GetDirectoryName(flow.Config.ConfigFilePath));
    }

    /// <summary>A copy of the project that was interrupted in the middle of a PLC, as the state folder of the settings tells of it.</summary>
    private static void InterruptedCopyIn(string stateDir, string project)
    {
        var store = new PlanStore(stateDir);
        var plan = new SyncPlan
        {
            PlanId = "20261201-090000", ProjectPath = project, SourcePlc = "PLF-01A-PLC", CreatedUtc = "2026-12-01T09:00:00Z",
            SnapshotDir = @"D:\Proj\snap", SourceFingerprint = new string('a', 64)
        };
        plan.Targets.Add(new PlanTarget { Plc = "PLF-02A-PLC", Fingerprint = new string('b', 64) });
        store.Save(plan, null);
        var journal = new BackupJournal { PlanId = plan.PlanId, Plc = "PLF-02A-PLC", SyncedUtc = "" };
        journal.Entries.Add(new BackupEntry { Kind = PlanOperationKind.ImportBlock, Name = "FC_TEST", Applied = true });
        journal.Save(BackupJournal.Folder(store.BackupsDir, plan.PlanId, "PLF-02A-PLC"));
    }

    [Fact]
    public void Choosing_another_open_project_takes_the_interrupted_copy_of_that_project_and_not_that_of_the_one_of_before()
    {
        const string second = @"D:\Proj\Second\SECOND.ap18";
        using var rig = new Setup(SettingsOfTheProject(), alsoOpen: second);
        // In the state folder the window started with.
        InterruptedCopyIn(rig.StateDir, Project);
        Directory.CreateDirectory(rig.SettingsFolder);
        var secondFile = Path.Combine(rig.SettingsFolder, "tiamerge-SECOND.json");
        new TiaMergeConfig { ProjectPath = second, Families = { new FamilyConfig { Name = "line", PlcNamePattern = "^SECOND" } } }.Save(secondFile);
        var flow = rig.Flow;
        flow.FindSettingsFile = name => SettingsFiles.FindFor(name, new[] { rig.SettingsFolder });
        flow.Search();
        Assert.Equal("20261201-090000", flow.InterruptedCopy?.PlanId);
        Assert.Contains("was interrupted", flow.Notice);

        flow.SelectProject(flow.ProjectChoices.Single(p => p.ProjectName == "SECOND.ap18"));

        Assert.Null(flow.InterruptedCopy);
        Assert.DoesNotContain("was interrupted", flow.Notice);
    }
}
