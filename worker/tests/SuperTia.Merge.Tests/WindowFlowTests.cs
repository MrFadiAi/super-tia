using SuperTia.Merge.Config;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;
using SuperTia.Merge.Service;
using SuperTia.Merge.Window;

namespace SuperTia.Merge.Tests;

/// <summary>
/// A PLC engineer who clicks and never types: the course of the window, with a fake TIA Portal.
/// Part 1: the engine, the start, the reading, and which PLC has the change.
/// In the "merge-folders" collection: its connect-once tests swap the static MergeFolders.Root and must not
/// run in parallel with the MergeFoldersTests that swap the same static.
/// </summary>
[Collection("merge-folders")]
public partial class WindowFlowTests
{
    private const string Project = @"D:\Proj\Test.ap18";

    internal static TiaMergeConfig Config() => new() { ProjectPath = Project, Families = { WindowRulesTests.Family() } };

    internal static OpenProject Portal(int id, string project, bool withWindow = true) =>
        new(id, @"C:\Program Files\Siemens\Automation\Portal V18\Siemens.Automation.Portal.exe", withWindow, project);

    /// <summary>What the window needs from TIA Portal, with a snapshot of a fixture as the project.</summary>
    internal sealed class FakeEngine : IWindowEngine
    {
        public List<OpenProject> Projects { get; } = new();
        public string? ReadProject;
        public string? ReadFamilies;
        public string? ReadDir;
        public int ProgressCalls;
        public List<string> Log { get; } = new();
        public Func<Snapshot> SnapshotOf = () => throw new InvalidOperationException("no snapshot");
        public bool Modified { get; set; }

        public WindowException? FailOnRead;
        public WindowRefusedException? RefuseCopy;
        public WindowException? FailOnCopy;

        /// <summary>Runs while the reading waits for its first result (a TIA Portal that does not answer yet).</summary>
        public Action? DuringRead { get; set; }

        /// <summary>Answers the stop question of the copy; null when never asked.</summary>
        public bool? StopAnswer { get; set; }
        public int StopQuestions { get; private set; }

        /// <summary>Runs when the first PLC is done, while the copy runs (to click "Stop after this PLC").</summary>
        public Action? DuringCopy { get; set; }
        public Func<PlanTarget, PlcSyncState> OutcomeOf { get; set; } = _ => PlcSyncState.Succeeded;

        /// <summary>True to write the journals as versions of TiaMerge before the copy went through a master copy did: everything imported.</summary>
        public bool ImportedTheOldWay { get; set; }

        public List<SyncPlan> Copied { get; } = new();
        public List<IReadOnlyList<string>> ProtectedHeard { get; } = new();
        public List<(SyncPlan Plan, IReadOnlyList<string> Plcs)> Undone { get; } = new();

        public int Searches;
        /// <summary>When set, says what TIA Portal answers to a question about its open projects.</summary>
        public Func<IReadOnlyList<OpenProject>>? OnFindProjects;

        public IReadOnlyList<OpenProject> FindProjects()
        {
            Searches++;
            return OnFindProjects?.Invoke() ?? Projects;
        }

        /// <summary>The PLCs the project has for the settings screen; empty: the PLCs of the reading.</summary>
        public List<PlcInfo> Plcs { get; } = new();
        public string? ListedProject;
        public int Listings;
        /// <summary>When set, is thrown when the PLCs are looked up.</summary>
        public WindowException? FailOnList;

        public IReadOnlyList<PlcInfo> ListPlcs(string projectPath)
        {
            ListedProject = projectPath;
            Listings++;
            if (FailOnList != null) throw FailOnList;
            return Plcs.Count > 0 ? Plcs : SnapshotOf().Plcs;
        }

        public ProjectReading ReadAll(string projectPath, IReadOnlyList<FamilyConfig> families, string snapshotDir,
            Snapshot? baseline, string readingsFolder, Action<SnapshotProgress> progress, string? siblingsRoot = null)
        {
            ReadProject = projectPath;
            ReadFamilies = string.Join(",", families.Select(f => f.Name));
            ReadDir = snapshotDir;
            ReadBaseline = baseline;
            ReadingsFolder = readingsFolder;
            if (FailOnRead != null) throw FailOnRead;
            DuringRead?.Invoke();
            var snapshot = SnapshotOf();
            var plcs = snapshot.Plcs;
            for (var i = 1; i <= plcs.Count; i++)
            {
                progress(new SnapshotProgress { Plc = plcs[i - 1].Plc, Done = i * 100, Total = plcs.Count * 100, PlcIndex = i, Plcs = plcs.Count });
                ProgressCalls++;
            }
            return new ProjectReading { Snapshot = snapshot, IsModified = Modified, Reused = ReadReused, ReusedBaselineAt = ReadBaselineAt };
        }

        public Snapshot? ReadBaseline;
        public string ReadingsFolder = "";
        public int ReadReused;
        public string ReadBaselineAt = "";

        public bool HasUnsavedChanges(string projectPath) => Modified;

        /// <summary>The PLCs the compiles asked for, in order.</summary>
        public List<string> Compiled { get; } = new();

        /// <summary>What the compile of a PLC gives; a test sets it. Success by default.</summary>
        public Func<string, PlcCompileReport> CompileOutcomeOf { get; set; } = _ => new PlcCompileReport { State = "Success" };
        public WindowException? FailOnCompile;

        public PlcCompileReport CompilePlc(string projectPath, string plcName)
        {
            Compiled.Add(plcName);
            if (FailOnCompile != null) throw FailOnCompile;
            return CompileOutcomeOf(plcName);
        }

        public SyncReport Copy(SyncPlan plan, IReadOnlyList<string> protectedObjects, string backupRoot, Action<string> log, Action<SyncStep> step, Func<bool> stop)
        {
            Copied.Add(plan);
            ProtectedHeard.Add(protectedObjects.ToList());
            if (RefuseCopy != null) throw RefuseCopy;
            log("Exporting the targets again, to check that nothing changed since the plan was made ...");
            step(new SyncStep { Phase = CopyPhase.Checking, Plc = plan.Targets[0].Plc, Index = 1, Total = plan.Targets.Count });
            var report = new SyncReport { PlanId = plan.PlanId, ProjectPath = plan.ProjectPath, BackupRoot = backupRoot };
            for (var i = 0; i < plan.Targets.Count; i++)
            {
                var target = plan.Targets[i];
                step(new SyncStep { Phase = CopyPhase.Backup, Plc = target.Plc, Index = i + 1, Total = plan.Targets.Count });
                step(new SyncStep { Phase = CopyPhase.Compile, Plc = target.Plc, Index = i + 1, Total = plan.Targets.Count });
                var outcome = OutcomeOf(target);
                // What the real engine does before the first write: the journal is on disk, without a sync time.
                var folder = BackupJournal.Folder(backupRoot, plan.PlanId, target.Plc);
                var snapshot = SnapshotOf();
                var journal = new BackupJournal { PlanId = plan.PlanId, Plc = target.Plc, ProjectPath = plan.ProjectPath };
                // Like the real engine: every operation is an entry, and after the sync it names the version the PLC got.
                journal.Entries.Add(new BackupEntry { Kind = PlanOperationKind.ImportBlock, Name = "FC_TEST", Applied = true });
                foreach (var op in target.Operations)
                    journal.Entries.Add(new BackupEntry
                    {
                        Kind = op.Kind, Name = op.Name, Applied = true, Created = op.Create, CopiedLikeTiaPortal = !ImportedTheOldWay,
                        HashAfter = snapshot.EntriesOf(plan.SourcePlc).FirstOrDefault(e => e.Kind != ObjectKind.TagTable
                            && string.Equals(e.Name, op.Name, StringComparison.OrdinalIgnoreCase))?.EqualityHash ?? ""
                    });
                journal.Save(folder);
                if (FailOnCopy != null) throw FailOnCopy;
                if (outcome == PlcSyncState.Succeeded)
                {
                    journal.SyncedUtc = "2026-11-26T10:01:00Z";
                    journal.Save(folder);
                }
                else if (outcome == PlcSyncState.RolledBack)
                {
                    journal.RollbackStartedUtc = "2026-11-26T10:02:00Z";
                    journal.RolledBackUtc = "2026-11-26T10:03:00Z";
                    journal.Save(folder);
                }
                if (outcome == PlcSyncState.Succeeded)
                    report.Plcs.Add(new SyncPlcResult
                    {
                        Plc = target.Plc, State = PlcSyncState.Succeeded, Verified = true,
                        Done = target.Operations.Select(o => "replace " + o.Name).ToList()
                    });
                else if (outcome == PlcSyncState.RolledBack)
                    report.Plcs.Add(new SyncPlcResult
                    {
                        Plc = target.Plc, State = PlcSyncState.RolledBack,
                        Message = "the change was undone, because the change does not compile on this PLC (1 compile error): X."
                    });
                log(target.Plc + ": " + (outcome == PlcSyncState.Succeeded ? "synced" : "rolled back"));
                step(new SyncStep { Phase = CopyPhase.Done, Plc = target.Plc, Index = i + 1, Total = plan.Targets.Count, Outcome = outcome });
                if (i == 0) DuringCopy?.Invoke();
                StopQuestions++;
                // Like the real engine: it asks the window after every PLC.
                if ((StopAnswer ?? stop()) && i < plan.Targets.Count - 1)
                {
                    var left = plan.Targets.Skip(i + 1).Select(t => t.Plc).ToList();
                    foreach (var plc in left)
                        report.Plcs.Add(new SyncPlcResult { Plc = plc, State = PlcSyncState.Stopped, Message = "stopped on request: nothing was written to this PLC." });
                    break;
                }
            }
            return report;
        }

        public SyncReport Undo(SyncPlan plan, IReadOnlyList<string> plcs, string backupRoot, Action<string> log, Action<SyncStep> step)
        {
            Undone.Add((plan, plcs));
            if (FailOnCopy != null) throw FailOnCopy;
            var report = new SyncReport { PlanId = plan.PlanId, ProjectPath = plan.ProjectPath };
            for (var i = 0; i < plcs.Count; i++)
            {
                step(new SyncStep { Phase = CopyPhase.RollingBack, Plc = plcs[i], Index = i + 1, Total = plcs.Count });
                // Like the real engine: the journal of the PLC says from when the rollback ran and when it was done,
                // so the earlier copies know that this PLC cannot be put back again.
                var folder = BackupJournal.Folder(backupRoot, plan.PlanId, plcs[i]);
                if (File.Exists(BackupJournal.FileIn(folder)))
                {
                    var journal = BackupJournal.Load(folder);
                    journal.RollbackStartedUtc = "2026-11-26T10:02:00Z";
                    journal.Save(folder);
                    journal.RolledBackUtc = "2026-11-26T10:03:00Z";
                    journal.Save(folder);
                }

                log(plcs[i] + ": rolled back");
                report.Plcs.Add(new SyncPlcResult { Plc = plcs[i], State = PlcSyncState.RolledBack, Message = "rolled back with the rollback command." });
                step(new SyncStep { Phase = CopyPhase.Done, Plc = plcs[i], Index = i + 1, Total = plcs.Count, Outcome = PlcSyncState.RolledBack });
            }
            return report;
        }
    }

    /// <summary>The project of the tests: 01A has the heartbeat, 08A and 08B have their own FC_MYC.</summary>
    internal static string WithChange(string root) => WindowRulesTests.Project(root);

    /// <summary>A project in which every PLC is the same.</summary>
    internal static string AllTheSame(string root) => WindowRulesTests.Project(root, withCell8: false, withHeartbeat: false);

    /// <summary>A window with a fake TIA Portal that has the given fixture snapshot open.</summary>
    internal sealed class Rig : IDisposable
    {
        public TempDir Dir { get; } = new();
        public FakeEngine Engine { get; } = new();
        public WindowFlow Flow { get; }
        public string StateDir => Path.Combine(Dir.Path, "state");
        public string SnapshotDir { get; }

        public Rig(Func<string, string> project, bool modified = false, params OpenProject[] projects)
            : this(project, modified, null, projects)
        {
        }

        /// <summary>A window with settings that were loaded from a file.</summary>
        public Rig(TiaMergeConfig settings, Func<string, string> project)
            : this(project, false, settings, Array.Empty<OpenProject>())
        {
        }

        private Rig(Func<string, string> project, bool modified, TiaMergeConfig? config, OpenProject[] projects)
        {
            SnapshotDir = project(Dir.Path);
            Engine.SnapshotOf = () => Snapshot.Load(SnapshotDir);
            Engine.Modified = modified;
            if (projects.Length == 0) projects = new[] { Portal(1, Project) };
            Engine.Projects.AddRange(projects);
            var serial = 0;
            Flow = new WindowFlow(Engine, config ?? Config(), config?.ResolveStateDir() ?? StateDir, () => "20261126-" + (100000 + ++serial));
            // A test does not wait between two questions to TIA Portal.
            Flow.Pause = () => { };
        }

        public void Dispose() => Dir.Dispose();
    }

    /// <summary>Search, read, choose the PLC TiaMerge proposes, and go to "What will change".</summary>
    internal static WindowFlow ToReview(Rig rig, string? source = null)
    {
        var flow = rig.Flow;
        flow.Search();
        flow.Read();
        Assert.Equal(WindowState.Pick, flow.State);
        if (source != null) flow.Pick(source);
        flow.Next();
        Assert.Equal(WindowState.Review, flow.State);
        return flow;
    }

    // ---- start ---------------------------------------------------------------------------------------

    [Fact]
    public void The_open_project_is_found_and_the_instance_with_the_window_is_selected_without_connecting()
    {
        using var rig = new Rig(AllTheSame, modified: false, Portal(1, "", withWindow: false), Portal(2, @"D:\Proj\Other.ap18"));
        rig.Engine.Projects[0] = new OpenProject(1, @"C:\...\Siemens.Automation.Portal.exe", false, @"D:\Proj\Copy.ap18");

        rig.Flow.Search();

        Assert.Null(rig.Engine.ReadProject);
        Assert.Equal(@"D:\Proj\Other.ap18", rig.Flow.Project!.ProjectPath);
        Assert.Equal(@"D:\Proj\Copy.ap18", rig.Flow.ProjectChoices[0].ProjectPath);
        Assert.Equal(WindowState.Start, rig.Flow.State);
        Assert.False(rig.Flow.IsBusy);
        Assert.Equal("", rig.Flow.Notice);
    }

    // ---- connect once --------------------------------------------------------------------------------

    private sealed class RememberedRoot : IDisposable
    {
        private readonly string _before = MergeFolders.Root;
        public TempDir Dir { get; } = new();

        public RememberedRoot() => MergeFolders.Root = Path.Combine(Dir.Path, "rollout");

        public void Dispose()
        {
            MergeFolders.Root = _before;
            Dir.Dispose();
        }
    }

    /// <summary>A fresh worker seeds its first search with the remembered project (connect once).</summary>
    internal static TiaMergeConfig Seeded(string path) => new() { ProjectPath = path };

    [Fact]
    public void A_seeded_search_picks_a_different_single_open_project_and_remembers_it()
    {
        using var remembered = new RememberedRoot();
        MergeFolders.RememberProject(@"D:\Old\REMEMBERED.ap18");
        // The remembered project is not open; another one is, and it is the only one.
        using var rig = new Rig(Seeded(@"D:\Old\REMEMBERED.ap18"), AllTheSame);
        rig.Flow.Search();
        Assert.Equal(Project, rig.Flow.Project!.ProjectPath);
        Assert.Equal(Project, MergeFolders.LastProject());
        Assert.Equal(WindowState.Start, rig.Flow.State);
    }

    [Fact]
    public void A_seeded_search_with_nothing_open_keeps_the_memory()
    {
        using var remembered = new RememberedRoot();
        MergeFolders.RememberProject(@"D:\Old\REMEMBERED.ap18");
        using var rig = new Rig(Seeded(@"D:\Old\REMEMBERED.ap18"), AllTheSame);
        // TIA Portal runs with no project open: every attempt answers the same nothing.
        rig.Engine.Projects.Clear();
        rig.Engine.Projects.Add(Portal(1, ""));
        rig.Flow.Search();
        Assert.Null(rig.Flow.Project);
        Assert.Equal(@"D:\Old\REMEMBERED.ap18", MergeFolders.LastProject());
        Assert.Equal(WindowState.Start, rig.Flow.State);
    }

    [Fact]
    public void An_instance_that_does_not_tell_its_project_is_one_without_a_project()
    {
        // A TIA Portal process that does not answer a question gives null, not an empty string.
        var instance = new OpenProject(7, @"C:\Program Files\Siemens\Automation\Portal V18\Siemens.Automation.Portal.exe", true, null!);

        Assert.False(instance.HasProject);
        Assert.Equal("(no project open)", instance.ProjectName);
    }

    [Fact]
    public void The_project_the_settings_name_is_chosen_before_the_instance_with_a_window()
    {
        // The working project has the window; a dated copy with the same file name lies open in an instance without one.
        using var rig = new Rig(AllTheSame, modified: false,
            Portal(1, @"D:\Work\PLATVORMSTELLING.ap18"), Portal(2, @"D:\Copies\2026-11-26\PLATVORMSTELLING.ap18", withWindow: false));
        // The settings are for the copy.
        var settings = Config();
        settings.ProjectPath = @"D:\Copies\2026-11-26\PLATVORMSTELLING.ap18";
        rig.Flow.UseSettings(settings);

        rig.Flow.Search();

        Assert.Equal(2, rig.Flow.Project!.ProcessId);
        rig.Flow.Read();
        Assert.Equal(@"D:\Copies\2026-11-26\PLATVORMSTELLING.ap18", rig.Engine.ReadProject);
    }

    [Fact]
    public void With_no_project_open_the_window_says_so_and_reading_is_switched_off()
    {
        using var rig = new Rig(AllTheSame);
        rig.Engine.Projects[0] = Portal(1, "");
        rig.Flow.Search();
        Assert.Contains("no project is open", rig.Flow.Notice);
        Assert.Equal("No project is open in TIA Portal.", rig.Flow.ReadRefusal);
        rig.Flow.Read();
        Assert.Null(rig.Engine.ReadProject);

        rig.Engine.Projects.Clear();
        rig.Flow.Search();
        Assert.Contains("No TIA Portal is running", rig.Flow.Notice);
    }

    [Fact]
    public void An_instance_that_cannot_say_its_project_is_asked_again_until_it_can()
    {
        using var rig = new Rig(AllTheSame);
        // The first time, the instance of the project cannot say which project it has (TIA Portal is busy in it).
        var asked = 0;
        rig.Engine.OnFindProjects = () => ++asked == 1
            ? new[] { Portal(1, @"D:\Work\PLATVORMSTELLING.ap18"), Portal(2, "") }
            : new[] { Portal(1, @"D:\Work\PLATVORMSTELLING.ap18"), Portal(2, Project) };

        rig.Flow.Search();

        Assert.Equal(2, asked);
        Assert.Equal(Project, rig.Flow.Project!.ProjectPath);
        Assert.False(rig.Flow.SettingsNeeded);
    }

    [Fact]
    public void When_the_instance_still_cannot_say_it_after_five_questions_the_window_does_not_wait_any_longer()
    {
        using var rig = new Rig(AllTheSame);
        rig.Engine.OnFindProjects = () => new[] { Portal(1, @"D:\Work\PLATVORMSTELLING.ap18"), Portal(2, "") };

        rig.Flow.Search();

        Assert.Equal(5, rig.Engine.Searches);
        Assert.Equal(@"D:\Work\PLATVORMSTELLING.ap18", rig.Flow.Project!.ProjectPath);
        Assert.True(rig.Flow.SettingsNeeded);
    }

    [Fact]
    public void Settings_for_another_project_are_refused()
    {
        using var rig = new Rig(AllTheSame, modified: false, Portal(1, @"D:\Proj\Other.ap18"));

        rig.Flow.Search();

        Assert.True(rig.Flow.SettingsNeeded);
        Assert.Contains("not set up for Super Tia", rig.Flow.ReadRefusal);
        rig.Flow.Read();
        Assert.Null(rig.Engine.ReadProject);
    }

    [Fact]
    public void He_can_choose_another_instance_and_the_settings_of_the_start_are_named()
    {
        using var rig = new Rig(AllTheSame, modified: false, Portal(1, @"D:\Proj\Other.ap18"), Portal(2, Project));
        rig.Flow.Search();
        // Two instances with a window: the project the settings name is chosen, and he can choose the other.
        Assert.Equal(Project, rig.Flow.Project!.ProjectPath);
        Assert.False(rig.Flow.SettingsNeeded);

        rig.Flow.SelectProject(rig.Flow.ProjectChoices[0]);

        Assert.Equal(@"D:\Proj\Other.ap18", rig.Flow.Project!.ProjectPath);
        Assert.True(rig.Flow.SettingsNeeded);
        Assert.StartsWith("Settings: 1 PLC group (platform). Never touched: DB_LIJN.", rig.Flow.SettingsText);
    }

    [Fact]
    public void A_copy_that_was_interrupted_is_offered_for_undo_at_the_start()
    {
        using var rig = new Rig(AllTheSame);
        var store = new PlanStore(rig.StateDir);
        var plan = new SyncPlan
        {
            PlanId = "20261126-090000", ProjectPath = Project, SourcePlc = "PLF-01A-PLC", CreatedUtc = "2026-11-26T09:00:00Z",
            SnapshotDir = @"D:\Proj\snap", SourceFingerprint = new string('a', 64)
        };
        plan.Targets.Add(new PlanTarget { Plc = "PLF-02A-PLC", Fingerprint = new string('b', 64) });
        plan.Targets.Add(new PlanTarget { Plc = "PLF-02B-PLC", Fingerprint = new string('c', 64) });
        store.Save(plan, null);
        var journal = new BackupJournal { PlanId = plan.PlanId, Plc = "PLF-02A-PLC", SyncedUtc = "" };
        journal.Entries.Add(new BackupEntry { Kind = PlanOperationKind.ImportBlock, Name = "FC_TEST", Applied = true });
        journal.Save(BackupJournal.Folder(store.BackupsDir, plan.PlanId, "PLF-02A-PLC"));

        rig.Flow.Search();

        Assert.Equal("20261126-090000", rig.Flow.InterruptedCopy!.PlanId);
        Assert.Contains("was interrupted", rig.Flow.Notice);
        Assert.Equal(DateTime.Parse("2026-11-26T09:00:00Z").ToLocalTime().ToString("dd-MM HH:mm"), WindowFlow.When("2026-11-26T09:00:00Z"));
        Assert.Equal("25-11-2026 14:30", WindowFlow.Day("2026-11-25 14:30:15"));
    }

    // ---- reading -------------------------------------------------------------------------------------

    [Fact]
    public void Reading_connects_once_reads_the_plcs_of_the_groups_and_offers_the_plc_with_the_newest_change()
    {
        using var rig = new Rig(WithChange);
        var changes = 0;
        rig.Flow.Changed += () => changes++;

        rig.Flow.Search();
        rig.Flow.Read();

        Assert.Equal(Project, rig.Engine.ReadProject);
        Assert.Equal("platform", rig.Engine.ReadFamilies);
        Assert.StartsWith(rig.StateDir, rig.Engine.ReadDir);
        // The folder of the readings goes along: an earlier reading of it can prove what a block looks like.
        Assert.Equal(Path.Combine(rig.StateDir, "snapshots"), rig.Engine.ReadingsFolder);
        Assert.Equal(5, rig.Engine.ProgressCalls);
        Assert.Equal(WindowState.Pick, rig.Flow.State);
        Assert.Equal("PLF-01A-PLC", rig.Flow.Source!.Plc);
        Assert.Equal(new[] { "PLF-01A-PLC", "PLF-08A-PLC", "PLF-08B-PLC" }, rig.Flow.Candidates.Select(c => c.Plc));
        Assert.Equal(new[] { "PLF-01A-PLC", "PLF-02A-PLC", "PLF-02B-PLC", "PLF-08A-PLC", "PLF-08B-PLC" }, rig.Flow.GroupPlcs.Select(p => p.Plc));
        Assert.Empty(rig.Flow.GroupPlcs[1].Objects);
        Assert.False(rig.Flow.GroupPlcs[1].CanBeSource);
        Assert.True(changes > 0);
        Assert.False(rig.Flow.IsBusy);
    }

    [Fact]
    public void Reading_names_what_it_took_from_the_earlier_reading()
    {
        using var rig = new Rig(AllTheSame);
        rig.Engine.ReadReused = 9;
        rig.Engine.ReadBaselineAt = "2026-11-26T12:45:00Z";
        rig.Flow.Search();
        rig.Flow.Read();

        Assert.Contains("9 of", rig.Flow.ReadingSummary);
        Assert.Contains("objects were the same as in the reading of", rig.Flow.ReadingSummary);
    }

    [Fact]
    public void The_reading_reuses_the_newest_earlier_reading_of_the_same_project()
    {
        using var rig = new Rig(AllTheSame);
        Directory.CreateDirectory(Path.Combine(rig.StateDir, "snapshots"));
        Snapshot.Write(Path.Combine(rig.StateDir, "snapshots", "20260101-000000"), Project,
            new List<PlcInfo>(), new List<ManifestEntry>());
        rig.Flow.Search();
        rig.Flow.Read();

        Assert.NotNull(rig.Engine.ReadBaseline);
        Assert.Equal("20260101-000000", Path.GetFileName(rig.Engine.ReadBaseline!.Dir));
    }

    [Fact]
    public void Read_everything_exports_everything_again()
    {
        using var rig = new Rig(AllTheSame);
        Directory.CreateDirectory(Path.Combine(rig.StateDir, "snapshots"));
        Snapshot.Write(Path.Combine(rig.StateDir, "snapshots", "20260101-000000"), Project,
            new List<PlcInfo>(), new List<ManifestEntry>());
        rig.Flow.ReadEverything = true;
        rig.Flow.Search();
        rig.Flow.Read();

        Assert.Null(rig.Engine.ReadBaseline);
    }

    [Fact]
    public void When_all_plcs_are_the_same_there_is_nothing_to_copy()
    {
        using var rig = new Rig(AllTheSame);

        rig.Flow.Search();
        rig.Flow.Read();

        Assert.Equal(WindowState.Start, rig.Flow.State);
        Assert.Contains("All PLCs are the same", rig.Flow.Notice);
        Assert.False(rig.Flow.IsBusy);
    }

    [Fact]
    public void A_plc_whose_objects_cannot_be_read_cannot_be_the_plc_with_the_change()
    {
        using var rig = new Rig(WithChange);
        ToPick(rig);
        // 08B has the newest change, but a block of it is not compiled: nobody can tell what changed.
        SnapshotBuilder.SetStatus(rig.SnapshotDir, "PLF-08B-PLC", "DB_SETTINGS", ExportStatus.Inconsistent, "not compiled (inconsistent)");
        rig.Flow.Read();
        var notReadable = rig.Flow.Candidates.First(c => c.Plc == "PLF-08B-PLC");
        Assert.True(notReadable.CannotBeSource);
        Assert.StartsWith("PLF-08B-PLC has 1 object that is not compiled", rig.Flow.PickRefusal(notReadable));
        Assert.Equal("PLF-01A-PLC", rig.Flow.Source!.Plc);

        rig.Flow.Pick("PLF-08B-PLC");

        // Refused with the reason; the PLC that was chosen before stays the one with the change.
        Assert.Equal("PLF-01A-PLC", rig.Flow.Source!.Plc);
        Assert.Equal(WindowState.Pick, rig.Flow.State);
        Assert.StartsWith("PLF-08B-PLC has 1 object that is not compiled", rig.Flow.Error);
        Assert.Contains("Compile the PLC — from Super Tia or in TIA Portal", rig.Flow.Error);
    }

    [Fact]
    public void A_reading_removes_the_oldest_readings_that_no_plan_needs()
    {
        using var rig = new Rig(WithChange);
        var logged = new List<string>();
        var flow = new WindowFlow(rig.Engine, Config(), rig.StateDir, () => "20261126-100001", logged.Add);
        // Seven earlier readings lie in the state folder; the reading that runs now is not among them.
        var snapshots = Path.Combine(rig.StateDir, "snapshots");
        for (var day = 20; day <= 26; day++)
        {
            var folder = Path.Combine(snapshots, "202611" + day + "-080000");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, Snapshot.InfoFileName), "{}");
        }

        flow.Search();
        flow.Read();

        Assert.Equal(WindowState.Pick, flow.State);
        Assert.Equal(new[] { "20261122-080000", "20261123-080000", "20261124-080000", "20261125-080000", "20261126-080000" },
            Directory.GetDirectories(snapshots).Select(Path.GetFileName));
        Assert.Contains(logged, line => line == "removed an old reading: 20261120-080000");
        Assert.Contains(logged, line => line == "removed an old reading: 20261121-080000");
    }

    [Fact]
    public void When_the_plc_with_the_newest_change_cannot_be_read_no_other_plc_is_chosen_in_its_place()
    {
        using var rig = new Rig(WithChange);
        // 08A was changed last, but one of its blocks is not compiled: nobody can tell what changed.
        SnapshotBuilder.SetModified(rig.SnapshotDir, "PLF-08A-PLC", "FC_MYC", "2026-11-26 09:00:00");
        SnapshotBuilder.SetStatus(rig.SnapshotDir, "PLF-08A-PLC", "DB_SETTINGS", ExportStatus.Inconsistent, "not compiled (inconsistent)");
        rig.Flow.Search();

        rig.Flow.Read();
        rig.Flow.Next();

        Assert.Equal(WindowState.Pick, rig.Flow.State);
        Assert.Null(rig.Flow.Source);
        Assert.StartsWith("PLF-08A-PLC has 1 object that is not compiled", rig.Flow.Notice);
        Assert.Contains("Compile the PLC — from Super Tia or in TIA Portal", rig.Flow.Notice);
        // He can still choose a PLC that can be read.
        rig.Flow.Pick("PLF-01A-PLC");
        rig.Flow.Next();
        Assert.Equal(WindowState.Review, rig.Flow.State);
        Assert.Equal("PLF-01A-PLC", rig.Flow.Source!.Plc);
    }

    private static void ToPick(Rig rig)
    {
        rig.Flow.Search();
        rig.Flow.Read();
        Assert.Equal(WindowState.Pick, rig.Flow.State);
    }

    [Fact]
    public void A_plc_that_is_the_same_as_the_others_cannot_be_chosen()
    {
        using var rig = new Rig(WithChange);
        ToPick(rig);

        Assert.StartsWith("PLF-02A-PLC has exactly the same objects as the other 4 PLCs.", rig.Flow.PickRefusal("PLF-02A-PLC"));
        rig.Flow.Pick("PLF-02A-PLC");
        Assert.NotEqual("PLF-02A-PLC", rig.Flow.Source!.Plc);
    }

    [Fact]
    public void He_can_choose_another_plc_than_the_one_tiamerge_proposes()
    {
        using var rig = new Rig(WithChange);
        ToPick(rig);

        rig.Flow.Pick("PLF-08A-PLC");
        rig.Flow.Next();

        Assert.Equal(WindowState.Review, rig.Flow.State);
        Assert.Equal("PLF-08A-PLC", rig.Flow.Overview!.SourcePlc);
        Assert.Contains(rig.Flow.Objects, o => o.Name == "FC_MYC");
        // His version is on 08A and 08B; the other PLCs have another one. Unticked until he says so.
        Assert.Equal(new[] { "FC_MYC" }, rig.Flow.MinorityObjects);
        // 01A, 02A and 02B get the version of 08A; 08B has it already.
        var text = rig.Flow.MinorityText;
        Assert.Equal("This replaces FC_MYC on 3 PLCs with a version that is on 2 PLCs: PLF-08A-PLC and PLF-08B-PLC."
            + " They are not ticked; tick an object when the other PLCs may get it.", text);
        // FC_MYC is in the list, unticked; the copy waits, because nothing else differs for the PLCs that can take it.
        Assert.Equal(new[] { "FC_MYC" }, rig.Flow.Objects.Where(o => !rig.Flow.IsTicked(o.Name)).Select(o => o.Name));
        Assert.Equal("Tick at least one PLC that gets the copy.", rig.Flow.CopyRefusal);

        rig.Flow.ToggleObject("FC_MYC", true);

        Assert.Equal(new[] { "PLF-02A-PLC", "PLF-02B-PLC" }, rig.Flow.TickedTargets.OrderBy(p => p));
        Assert.Equal(2, rig.Flow.TargetCount);
    }

    [Fact]
    public void A_reading_that_fails_is_an_error_and_nothing_is_shown_as_read()
    {
        using var rig = new Rig(WithChange);
        rig.Engine.FailOnRead = new WindowException("TIA Portal did not let Super Tia connect. Nothing was changed.");
        rig.Flow.Search();

        rig.Flow.Read();

        Assert.Equal("TIA Portal did not let Super Tia connect. Nothing was changed.", rig.Flow.Error);
        Assert.Equal(WindowState.Start, rig.Flow.State);
        Assert.Null(rig.Flow.Snapshot);
        Assert.False(rig.Flow.IsBusy);
    }

    [Fact]
    public void An_unexpected_failure_of_a_job_does_not_end_the_window()
    {
        using var rig = new Rig(WithChange);
        rig.Engine.SnapshotOf = () => throw new InvalidOperationException("boom");
        rig.Flow.Search();

        rig.Flow.Read();

        Assert.StartsWith("Something unexpected went wrong: boom", rig.Flow.Error);
        Assert.Equal(WindowState.Start, rig.Flow.State);
        Assert.False(rig.Flow.IsBusy);
    }
}
