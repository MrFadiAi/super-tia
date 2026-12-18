using System.Text.Json;
using SuperTia.Merge.Config;
using SuperTia.Merge.Hmi;
using SuperTia.Merge.Service;
using SuperTia.Merge.Window;

namespace SuperTia.Merge.Tests;

/// <summary>
/// The course of the window for HMI tags, with a fake TIA Portal. The reading is the one of HmiTestData.Project():
/// 01A and 02A have the tags A to F and the internal tag T; 03B and 06A lack T.
/// In the "merge-folders" collection: HmiFlow.Search/SelectProject remember the project (connect once), so the
/// rig swaps the static MergeFolders.Root and the class runs serialized with the other Root-swapping classes.
/// </summary>
[Collection("merge-folders")]
public class HmiFlowTests
{
    private const string Project = @"D:\Proj\Test.ap18";
    private const string Source = "PLF-01A-HMI_MTP700";
    private const string Other = "PLF-02A-HMI_MTP700";
    private const string Target = "PLF-03B-HMI_MTP700";
    private const string Far = "PLF-06A-HMI_MTP700";

    /// <summary>What the window needs from TIA Portal, on a reading of the project; it can be told to refuse and to fail.</summary>
    internal sealed class FakeHmiEngine : IHmiEngine
    {
        public List<OpenProject> Projects { get; } = new();
        public HmiReading Reading = HmiTestData.Project();
        public bool Modified;
        public WindowException? FailOnRead;
        public WindowRefusedException? RefuseCopy;
        public WindowRefusedException? RefuseUndo;

        /// <summary>Runs while the reading waits for its first result (a TIA Portal that does not answer yet).</summary>
        public Action? DuringRead { get; set; }

        /// <summary>Panels the copy reports as put back, with the reason.</summary>
        public Dictionary<string, string> PutBack { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Panels the copy reports as NOT put back completely: something of the copy is still on them.</summary>
        public HashSet<string> LeftPartly { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Answers the stop question of the copy; null when the question goes to the window.</summary>
        public bool? StopAnswer;

        public List<HmiPlan> Copied { get; } = new();
        public List<(HmiPlan Plan, IReadOnlyList<string> Hmis)> Undone { get; } = new();
        public List<string> Log { get; } = new();
        public int Searches;
        public int Reads;

        public IReadOnlyList<OpenProject> FindProjects()
        {
            Searches++;
            return Projects;
        }

        public HmiReading Read(string projectPath, string readingsFolder, Action<HmiProgress> progress)
        {
            Reads++;
            if (FailOnRead != null) throw FailOnRead;
            DuringRead?.Invoke();
            for (var i = 0; i < Reading.Hmis.Count; i++)
                progress(new HmiProgress { Hmi = Reading.Hmis[i].Name, Index = i + 1, Total = Reading.Hmis.Count });
            Reading.IsModified = Modified;
            return Reading;
        }

        public bool HasUnsavedChanges(string projectPath) => Modified;

        public HmiCopyReport Copy(HmiPlan plan, IReadOnlyList<string> hmis, HmiPlanStore store, Action<string> log, Action<HmiStep> step, Func<bool> stop)
        {
            Copied.Add(plan);
            log("Reading the panels again, to check that nothing changed since the reading ...");
            step(new HmiStep { Phase = HmiCopyPhase.Checking, Hmi = hmis[0], Index = 1, Total = hmis.Count });
            if (RefuseCopy != null) throw RefuseCopy;
            var report = new HmiCopyReport { PlanId = plan.PlanId, ProjectPath = plan.ProjectPath, PlansFolder = store.Root };
            for (var i = 0; i < hmis.Count; i++)
            {
                var hmi = hmis[i];
                var target = plan.Targets.Single(t => t.Hmi == hmi);
                step(new HmiStep { Phase = HmiCopyPhase.Making, Hmi = hmi, Index = i + 1, Total = hmis.Count });
                // Like the real engine: the journal is on disk before anything is written.
                var journal = HmiJournal.For(plan, target);
                journal.StartedUtc = "2026-11-27T10:00:00Z";
                store.SaveJournal(journal);
                foreach (var entry in journal.Entries) entry.Done = true;
                var putBack = PutBack.ContainsKey(hmi);
                // Like the real engine: a panel that could not be put back completely gets no "put back at": its journal still says what is on the panel, so it can be undone.
                if (putBack && !LeftPartly.Contains(hmi)) journal.PutBackUtc = "2026-11-27T10:00:05Z";
                else if (!putBack) journal.SyncedUtc = "2026-11-27T10:00:05Z";
                store.SaveJournal(journal);
                log(hmi + ": " + (putBack ? "put back: " + PutBack[hmi] : target.Operations.Count + " tags as their source"));
                report.Panels.Add(new HmiPanelResult
                {
                    Hmi = hmi, State = putBack ? HmiPanelState.PutBack : HmiPanelState.Updated, Message = putBack ? PutBack[hmi] : "",
                    PutBackCompletely = !LeftPartly.Contains(hmi),
                    Created = target.Operations.Count(o => o.Create), Changed = target.Operations.Count(o => !o.Create)
                });
                step(new HmiStep { Phase = HmiCopyPhase.Done, Hmi = hmi, Index = i + 1, Total = hmis.Count, Outcome = putBack ? HmiPanelState.PutBack : HmiPanelState.Updated });
                if ((StopAnswer ?? stop()) && i < hmis.Count - 1)
                {
                    foreach (var left in hmis.Skip(i + 1))
                        report.Panels.Add(new HmiPanelResult { Hmi = left, State = HmiPanelState.Stopped, Message = "stopped on request: nothing was written to this panel." });
                    report.StoppedReason = "Stopped after " + hmi + ", as it was asked.";
                    break;
                }
            }
            return report;
        }

        public HmiCopyReport Undo(HmiPlan plan, IReadOnlyList<string> hmis, HmiPlanStore store, Action<string> log, Action<HmiStep> step)
        {
            Undone.Add((plan, hmis));
            var report = new HmiCopyReport { PlanId = plan.PlanId, ProjectPath = plan.ProjectPath, PlansFolder = store.Root };
            if (RefuseUndo != null) throw RefuseUndo;
            for (var i = 0; i < hmis.Count; i++)
            {
                var journal = store.LoadJournal(plan.PlanId, hmis[i]);
                journal.UndoneUtc = "2026-11-27T10:10:00Z";
                store.SaveJournal(journal);
                report.Panels.Add(new HmiPanelResult { Hmi = hmis[i], State = HmiPanelState.Undone });
                step(new HmiStep { Phase = HmiCopyPhase.Done, Hmi = hmis[i], Index = i + 1, Total = hmis.Count, Outcome = HmiPanelState.Undone });
            }
            return report;
        }
    }

    internal sealed class Rig : IDisposable
    {
        private readonly TempDir _dir = new();
        // The flow remembers the project in MergeFolders (connect once); the rig swaps the static Root so the
        // tests never write the memory of the real worker folder.
        private readonly string _rootBefore = MergeFolders.Root;
        internal readonly FakeHmiEngine Engine = new();
        internal readonly HmiFlow Flow;

        internal Rig(bool modified = false, TiaMergeConfig? config = null)
        {
            MergeFolders.Root = Path.Combine(_dir.Path, "rollout");
            Engine.Projects.Add(new OpenProject(1, @"C:\Program Files\Siemens\Automation\Portal V18\Siemens.Automation.Portal.exe", true, Project));
            Engine.Modified = modified;
            var serial = 0;
            Flow = new HmiFlow(Engine, config ?? Settings(), StateDir, () => "20261127-" + (100000 + ++serial));
            Flow.Pause = () => { };
        }

        internal static TiaMergeConfig Settings() => new() { ProjectPath = Project, Families = { WindowRulesTests.Family() } };
        internal string StateDir => Path.Combine(_dir.Path, "state");
        public void Dispose()
        {
            MergeFolders.Root = _rootBefore;
            _dir.Dispose();
        }
    }

    /// <summary>Search takes the settings of the found project (the delegate the service hands the flow), so a
    /// project that was set up before can be rolled out on without the settings being named up front.</summary>
    [Fact]
    public void Search_takes_the_settings_of_the_found_project()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "settings-of-the-project.json");
        new TiaMergeConfig { ProjectPath = Project, Families = { WindowRulesTests.Family() } }.Save(file);

        var flow = new HmiFlow(new FakeHmiEngine { Projects = { new OpenProject(1, @"C:\Program Files\Siemens\Automation\Portal V18\Siemens.Automation.Portal.exe", true, Project) } }, new TiaMergeConfig(), Path.Combine(dir.Path, "state"), () => "20261204-100000")
        {
            FindSettingsFile = name => name.Contains("Test") ? file : null,
            Pause = () => { },
        };
        flow.Search();

        Assert.Equal(Project, flow.Config.ProjectPath);
        Assert.Equal("Test.ap18", flow.SettingsProjectName);
    }

    /// <summary>Without a delegate the flow keeps its empty settings: nothing is invented.</summary>
    [Fact]
    public void Search_without_a_delegate_keeps_the_empty_settings()
    {
        using var dir = new TempDir();
        var flow = new HmiFlow(new FakeHmiEngine { Projects = { new OpenProject(1, @"C:\Program Files\Siemens\Automation\Portal V18\Siemens.Automation.Portal.exe", true, Project) } }, new TiaMergeConfig(), Path.Combine(dir.Path, "state"), () => "20261204-100001")
        {
            Pause = () => { },
        };
        flow.Search();

        Assert.Equal("", flow.Config.ProjectPath);
    }

    /// <summary>Selecting another project takes its settings, the way the PLC window does.</summary>
    [Fact]
    public void SelectProject_takes_the_settings_of_the_chosen_project()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "settings-of-the-project.json");
        new TiaMergeConfig { ProjectPath = Project, Families = { WindowRulesTests.Family() } }.Save(file);

        var flow = new HmiFlow(new FakeHmiEngine
        {
            Projects =
            {
                new OpenProject(1, @"C:\Program Files\Siemens\Automation\Portal V18\Siemens.Automation.Portal.exe", true, @"D:\Other\Second.ap18"),
                new OpenProject(2, @"C:\Program Files\Siemens\Automation\Portal V18\Siemens.Automation.Portal.exe", true, Project),
            },
        }, new TiaMergeConfig(), Path.Combine(dir.Path, "state"), () => "20261204-100002")
        {
            FindSettingsFile = path => SuperTia.Merge.Model.BaselineReuse.SameProject(path, Project) ? file : null,
            Pause = () => { },
        };
        flow.Search();
        var chosen = flow.ProjectChoices.First(p => p.ProjectName == "Test.ap18");
        flow.SelectProject(chosen);

        Assert.Equal(Project, flow.Config.ProjectPath);
        Assert.Equal("Test.ap18", flow.SettingsProjectName);
    }

    /// <summary>The sync of the service hands the bootstrap settings over before every hmi action; that must not
    /// wipe the settings the flow found for its project.</summary>
    [Fact]
    public void UseSettings_with_an_empty_config_keeps_the_taken_settings()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "settings-of-the-project.json");
        new TiaMergeConfig { ProjectPath = Project, Families = { WindowRulesTests.Family() } }.Save(file);

        var flow = new HmiFlow(new FakeHmiEngine { Projects = { new OpenProject(1, @"C:\Program Files\Siemens\Automation\Portal V18\Siemens.Automation.Portal.exe", true, Project) } }, new TiaMergeConfig(), Path.Combine(dir.Path, "state"), () => "20261204-100003")
        {
            FindSettingsFile = name => name.Contains("Test") ? file : null,
            Pause = () => { },
        };
        flow.Search();
        Assert.Equal(Project, flow.Config.ProjectPath);

        flow.UseSettings(new TiaMergeConfig());

        Assert.Equal(Project, flow.Config.ProjectPath);
    }

    /// <summary>Search, read, and go to "What will change".</summary>
    private static HmiFlow ToReview(Rig rig)
    {
        rig.Flow.Search();
        rig.Flow.Read();
        Assert.Equal(WindowState.Pick, rig.Flow.State);
        rig.Flow.Next();
        Assert.Equal(WindowState.Review, rig.Flow.State);
        return rig.Flow;
    }

    private static HmiTargetRow Row(HmiFlow flow, string hmi) => flow.Targets.Single(t => t.Hmi == hmi);

    private static HmiTagRow TagRow(HmiFlow flow, string name) => flow.Tags.Single(t => t.Name == name);

    // ---- start and reading -------------------------------------------------------------------------------

    [Fact]
    public void The_open_project_is_found_without_connecting()
    {
        using var rig = new Rig();

        rig.Flow.Search();

        Assert.Equal(WindowState.Start, rig.Flow.State);
        Assert.Equal(Project, rig.Flow.Project!.ProjectPath);
        Assert.Equal(0, rig.Engine.Reads);
        Assert.False(rig.Flow.IsBusy);
    }

    [Fact]
    public void Without_settings_for_this_project_reading_is_switched_off()
    {
        using var rig = new Rig(config: new TiaMergeConfig { ProjectPath = @"D:\Other.ap18" });
        rig.Flow.Search();

        Assert.Contains("not set up", rig.Flow.ReadRefusal);
        rig.Flow.Read();
        Assert.Equal(0, rig.Engine.Reads);
        Assert.Equal(WindowState.Start, rig.Flow.State);
    }

    [Fact]
    public void With_no_project_open_the_window_says_so()
    {
        using var rig = new Rig();
        rig.Engine.Projects.Clear();

        rig.Flow.Search();

        Assert.Contains("No TIA Portal is running", rig.Flow.Notice);
        Assert.Equal("No project is open in TIA Portal.", rig.Flow.ReadRefusal);
    }

    [Fact]
    public void Reading_reads_every_panel_and_says_which_one()
    {
        using var rig = new Rig();
        var seen = new List<string>();
        rig.Flow.Changed += () => { if (rig.Flow.Progress != null) seen.Add(rig.Flow.Progress.Hmi); };
        rig.Flow.Search();

        rig.Flow.Read();

        Assert.Equal(1, rig.Engine.Reads);
        Assert.Equal(4, rig.Flow.Reading!.Hmis.Count);
        Assert.NotNull(rig.Flow.ReadAt);
        Assert.Equal(WindowState.Pick, rig.Flow.State);
        Assert.Equal(new[] { Source, Other, Target, Far }, rig.Flow.ReadingDone);
        Assert.Contains(Target, seen);
    }

    [Fact]
    public void After_the_reading_the_panels_that_differ_are_listed_and_the_one_with_the_most_extra_tags_is_chosen()
    {
        using var rig = new Rig();
        rig.Flow.Search();
        rig.Flow.Read();

        Assert.Equal(new[] { Source, Other }, rig.Flow.Candidates.Select(c => c.Hmi));
        Assert.Equal(Source, rig.Flow.Source!.Hmi);
        Assert.Equal(1, rig.Flow.Source.Extra);
        Assert.False(rig.Flow.ProjectModified);
    }

    [Fact]
    public void The_panel_with_the_most_tags_the_others_lack_comes_first()
    {
        using var rig = new Rig();
        // 06A gets three tags no other panel has: it is chosen before 01A, whatever its name.
        var panel = rig.Engine.Reading.Find(Far)!;
        foreach (var name in new[] { "TAG_X", "TAG_Y", "TAG_Z" }) panel.Tags.Add(HmiTestData.Tag(name, "06A"));
        rig.Flow.Search();
        rig.Flow.Read();

        Assert.Equal(Far, rig.Flow.Source!.Hmi);
        Assert.Equal(3, rig.Flow.Source.Extra);
    }

    [Fact]
    public void When_all_panels_are_the_same_the_window_says_so()
    {
        using var rig = new Rig();
        foreach (var cell in new[] { "01A", "02A" })
            rig.Engine.Reading.Find("PLF-" + cell + "-HMI_MTP700")!.Tags.RemoveAll(t => t.Name == "T_INTERNAL");
        rig.Flow.Search();

        rig.Flow.Read();

        Assert.Equal(WindowState.Start, rig.Flow.State);
        Assert.Contains("All HMIs have the same tags", rig.Flow.Notice);
        Assert.Empty(rig.Flow.Candidates);
    }

    [Fact]
    public void A_reading_that_fails_leaves_the_window_at_the_start_with_the_reason()
    {
        using var rig = new Rig();
        rig.Engine.FailOnRead = new WindowException("Reading stopped: boom. Nothing was changed in the project.");
        rig.Flow.Search();

        rig.Flow.Read();

        Assert.Equal(WindowState.Start, rig.Flow.State);
        Assert.Contains("boom", rig.Flow.Error);
        Assert.Null(rig.Flow.Reading);
    }

    [Fact]
    public void Only_five_readings_are_kept()
    {
        using var rig = new Rig();
        for (var day = 20; day <= 26; day++)
            HmiTestData.Project().Save(Path.Combine(HmiReadingStore.Root(rig.StateDir), "202611" + day + "-100000-000"));
        rig.Flow.Search();

        rig.Flow.Read();

        Assert.Equal(5, Directory.GetDirectories(HmiReadingStore.Root(rig.StateDir)).Length);
    }

    [Fact]
    public void Another_panel_can_be_chosen_and_Back_goes_a_step_back()
    {
        using var rig = new Rig();
        rig.Flow.Search();
        rig.Flow.Read();
        rig.Flow.Pick(Other);
        Assert.Equal(Other, rig.Flow.Source!.Hmi);
        rig.Flow.Pick("PLF-99Z-HMI_MTP700");
        Assert.Equal(Other, rig.Flow.Source!.Hmi);

        rig.Flow.Next();
        Assert.Equal(Other, rig.Flow.Plan!.Source);
        rig.Flow.Back();
        Assert.Equal(WindowState.Pick, rig.Flow.State);
        rig.Flow.Back();
        Assert.Equal(WindowState.Start, rig.Flow.State);
    }

    [Fact]
    public void Read_again_takes_a_new_reading_and_comes_back_to_the_choice()
    {
        using var rig = new Rig();
        var flow = ToReview(rig);

        flow.ReadAgain();

        Assert.Equal(2, rig.Engine.Reads);
        Assert.Equal(WindowState.Pick, flow.State);
    }

    [Fact]
    public void The_copy_kind_is_kept_for_the_project()
    {
        using var rig = new Rig();

        rig.Flow.SetCopyKind(WindowSettings.CopyKinds.Hmi);

        Assert.Equal(WindowSettings.CopyKinds.Hmi, WindowSettings.Load(rig.StateDir).CopyKind);
        Assert.Equal(WindowSettings.CopyKinds.Hmi, rig.Flow.CopyKind);
    }

    [Fact]
    public void What_the_plc_window_always_leaves_out_stays_in_the_file_when_the_hmi_window_saves_its_choice()
    {
        // Both windows keep what they remember in the same file.
        using var dir = new TempDir();
        var stateDir = Path.Combine(dir.Path, "state");
        var before = new WindowSettings { UntickedFamilies = { "carrousel" } };
        before.SetLeftOutFrom("PLF-08A-PLC", new[] { "FC_MYC" });
        Assert.True(before.Save(stateDir));
        var engine = new FakeHmiEngine { Projects = { new OpenProject(1, @"C:\Program Files\Siemens\Automation\Portal V18\Siemens.Automation.Portal.exe", true, Project) } };
        var flow = new HmiFlow(engine, Rig.Settings(), stateDir, () => "20261127-100001");
        flow.Pause = () => { };

        flow.SetCopyKind(WindowSettings.CopyKinds.Hmi);

        var after = WindowSettings.Load(stateDir);
        Assert.Equal(WindowSettings.CopyKinds.Hmi, after.CopyKind);
        Assert.False(after.IsTicked("carrousel"));
        Assert.Equal(new[] { "FC_MYC" }, after.LeftOutFrom("PLF-08A-PLC"));
    }

    // ---- what will change --------------------------------------------------------------------------------

    [Fact]
    public void The_review_lists_every_other_panel_with_what_will_be_made_and_changed()
    {
        using var rig = new Rig();
        rig.Engine.Reading.Find(Target)!.Tags.Single(t => t.Name == "TAG_B").AcquisitionCycle = "T1s";
        rig.Engine.Reading.Find(Far)!.Tags.Single(t => t.Name == "TAG_B").AcquisitionCycle = "T1s";

        var flow = ToReview(rig);

        Assert.Equal(Source, flow.Plan!.Source);
        Assert.Equal(new[] { Other, Target, Far }, flow.Targets.Select(t => t.Hmi));
        Assert.Equal(0, Row(flow, Other).Made);
        Assert.Equal(0, Row(flow, Other).Changed);
        Assert.False(Row(flow, Other).Ticked);
        Assert.Equal(1, Row(flow, Target).Made);
        Assert.Equal(1, Row(flow, Target).Changed);
        Assert.Equal(2, flow.Tags.Count);
        Assert.Equal(2, TagRow(flow, "T_INTERNAL").Made);
        Assert.Equal(2, TagRow(flow, "TAG_B").Changed);
        Assert.Contains("T1s", TagRow(flow, "TAG_B").Text);
        Assert.Contains("T100ms", TagRow(flow, "TAG_B").Text);
    }

    [Fact]
    public void The_review_says_which_connections_and_PLCs_the_tags_of_a_panel_use()
    {
        var flow = ToReview(new Rig());

        Assert.Equal(new[] { "HMI_PLF_03B_MTP700 (PLF-03B-PLC)", "HMI_PLF_03B CARROU_MTP (PLF_03B_PLC_CARROUSEL)" }, Row(flow, Target).ConnectionsUsed);
    }

    [Fact]
    public void A_panel_with_a_version_of_its_own_is_not_ticked_and_its_tag_is_not_ticked()
    {
        using var rig = new Rig();
        rig.Engine.Reading.Find(Target)!.Tags.Single(t => t.Name == "TAG_C").Comment["de-DE"] = "anders";
        var flow = ToReview(rig);

        var tag = TagRow(flow, "TAG_C");
        Assert.True(tag.OwnVersion);
        Assert.False(tag.Ticked);
        // The panel is still ticked for what can be copied to it: the internal tag.
        Assert.True(Row(flow, Target).Ticked);
        Assert.Equal(new[] { "T_INTERNAL" }, Row(flow, Target).CopiedNames);
    }

    [Fact]
    public void A_panel_with_an_unmatched_connection_is_not_ticked_and_says_what_is_not_copied()
    {
        using var rig = new Rig();
        rig.Engine.Reading.Find(Target)!.Connections.RemoveAt(1);
        var flow = ToReview(rig);

        var row = Row(flow, Target);
        Assert.False(row.Ticked);
        Assert.Equal(new[] { "TAG_A" }, row.NotCopied);
        Assert.Equal(new[] { "HMI_PLF_01A CARROU_MTP" }, row.Unmatched);
        Assert.Equal(new[] { Far }, flow.TickedTargets);
    }

    [Fact]
    public void A_tag_can_be_unticked_and_ticked_again_for_every_panel()
    {
        var flow = ToReview(new Rig());
        Assert.Equal(2, flow.TickedTargets.Count);

        flow.ToggleTag("T_INTERNAL", false);

        Assert.False(TagRow(flow, "T_INTERNAL").Ticked);
        Assert.Equal(0, Row(flow, Target).Made);
        Assert.Empty(flow.TickedTargets);
        Assert.Contains("Tick", flow.CopyRefusal);
        flow.ToggleTag("T_INTERNAL", true);
        Assert.Equal(2, flow.TickedTargets.Count);
        Assert.Null(flow.CopyRefusal);
    }

    [Fact]
    public void A_panel_can_be_unticked()
    {
        var flow = ToReview(new Rig());

        flow.ToggleTarget(Target, false);

        Assert.Equal(new[] { Far }, flow.TickedTargets);
        Assert.Equal("Copy to 1 panel?", flow.CopyConfirmation().Title);
        flow.ToggleTarget(Target, true);
        Assert.Equal(2, flow.TickedTargets.Count);
    }

    [Fact]
    public void Copy_is_switched_off_in_a_project_that_is_not_saved_and_on_again_after_the_check()
    {
        using var rig = new Rig(modified: true);
        var flow = ToReview(rig);
        Assert.Contains("not saved", flow.CopyRefusal);
        Assert.False(flow.CanCopy);

        rig.Engine.Modified = false;
        flow.CheckSaved();

        Assert.Null(flow.CopyRefusal);
        Assert.True(flow.CanCopy);
        Assert.Equal("Copy to 2 panels?", flow.CopyConfirmation().Title);
    }

    [Fact]
    public void Ticks_do_not_survive_a_new_plan()
    {
        using var rig = new Rig();
        var flow = ToReview(rig);
        flow.ToggleTag("T_INTERNAL", false);

        flow.Back();
        flow.ReadAgain();
        flow.Next();

        Assert.True(TagRow(flow, "T_INTERNAL").Ticked);
    }

    // ---- copying -----------------------------------------------------------------------------------------

    [Fact]
    public void Nothing_is_copied_before_the_confirmation()
    {
        using var rig = new Rig();
        var flow = ToReview(rig);

        Assert.Empty(rig.Engine.Copied);
        Assert.Equal("Copy to 2 panels?", flow.CopyConfirmation().Title);
        Assert.Contains(Source, flow.CopyConfirmation().Text);
        Assert.Contains("2 panels", flow.CopyConfirmation().Text);
        Assert.True(flow.CanCopy);
        Assert.Empty(rig.Engine.Copied);
    }

    [Fact]
    public void The_copy_gives_the_engine_exactly_the_ticked_panels_and_tags()
    {
        using var rig = new Rig();
        var flow = ToReview(rig);
        flow.ToggleTarget(Target, false);

        Assert.True(flow.ConfirmCopy());

        var plan = rig.Engine.Copied.Single();
        Assert.Equal(new[] { Far }, plan.Targets.Select(t => t.Hmi));
        Assert.Equal(Source, plan.Source);
        Assert.Equal("T_INTERNAL", plan.Targets[0].Operations.Single().Name);
        Assert.Equal(HmiTagInfo.Internal, plan.Targets[0].Operations[0].Wanted.Connection);
        Assert.Equal(WindowState.Result, flow.State);
        Assert.False(flow.IsBusy);
    }

    [Fact]
    public void The_plan_the_engine_gets_has_everything_of_the_review_plan_but_the_unticked_operations()
    {
        using var rig = new Rig();
        var flow = ToReview(rig);
        flow.ToggleTarget(Target, false);

        Assert.True(flow.ConfirmCopy());

        // Before the engine writes, it checks every panel against what the plan says of it. So the plan it gets
        // must be the plan of the review with only the ticked operations. (Once a field was left out here, and
        // on the project copy every copy was refused as "changed since the reading".)
        var given = rig.Engine.Copied.Single();
        var made = flow.Plan!;
        var wrong = new List<string>();
        foreach (var name in new[] { "PlanId", "ProjectPath", "Source", "ReadingDir", "CreatedUtc" })
            if (!Equals(typeof(HmiPlan).GetProperty(name)!.GetValue(made), typeof(HmiPlan).GetProperty(name)!.GetValue(given)))
                wrong.Add(name + " of the plan");
        foreach (var target in given.Targets)
        {
            var full = made.Targets.Single(t => t.Hmi == target.Hmi);
            foreach (var property in typeof(HmiPlanTarget).GetProperties().Where(p => p.Name != "Operations" && p.Name != "TickedByDefault"))
                if (JsonSerializer.Serialize(property.GetValue(full)) != JsonSerializer.Serialize(property.GetValue(target)))
                    wrong.Add(target.Hmi + "." + property.Name + ": " + JsonSerializer.Serialize(property.GetValue(target)) + " instead of "
                        + JsonSerializer.Serialize(property.GetValue(full)));
            // What the check before the writing needs, said in so many words.
            var panel = flow.Reading!.Find(target.Hmi)!;
            if (target.ConnectionsFingerprint != HmiFingerprint.Connections(panel)) wrong.Add(target.Hmi + ": the connections fingerprint is not the one of the reading");
            if (target.Fingerprint != HmiFingerprint.Of(panel)) wrong.Add(target.Hmi + ": the fingerprint is not the one of the reading");
        }
        Assert.Empty(wrong);
    }

    [Fact]
    public void A_plan_is_carried_out_once()
    {
        using var rig = new Rig();
        var flow = ToReview(rig);

        Assert.True(flow.ConfirmCopy());

        // The result is on the screen; the same plan cannot run a second time from there.
        Assert.False(flow.ConfirmCopy());

        Assert.Equal(WindowState.Result, flow.State);
        Assert.Single(rig.Engine.Copied);
        Assert.Equal("2 panels updated and checked", flow.Summary!.Title);
        Assert.False(flow.IsBusy);
    }

    [Fact]
    public void An_unsaved_project_is_refused_before_anything_is_written()
    {
        using var rig = new Rig();
        var flow = ToReview(rig);
        rig.Engine.RefuseCopy = new WindowRefusedException(new[] { "The project has changes that are not saved." }, RefusalReason.UnsavedProject);

        Assert.False(flow.ConfirmCopy());

        Assert.Equal(WindowState.Review, flow.State);
        Assert.Contains("not saved", flow.Error);
        // The plan is on disk, but no journal: nothing was written to a panel.
        foreach (var file in Directory.GetFiles(flow.Store.Root, "*.json", SearchOption.AllDirectories)) Assert.EndsWith("plan.json", file);
    }

    [Fact]
    public void A_stale_reading_is_refused_and_says_to_read_again()
    {
        using var rig = new Rig();
        var flow = ToReview(rig);
        rig.Engine.RefuseCopy = new WindowRefusedException(new[] { "PLF-03B-HMI_MTP700 changed since the reading. Read the HMIs again." }, RefusalReason.Stale);

        Assert.False(flow.ConfirmCopy());

        Assert.Equal(WindowState.Review, flow.State);
        Assert.Contains("changed since the reading", flow.Error);
    }

    [Fact]
    public void A_panel_that_was_put_back_is_in_the_result_with_the_reason()
    {
        using var rig = new Rig();
        rig.Engine.PutBack[Target] = "The controller tag T was not found.";
        var flow = ToReview(rig);

        Assert.True(flow.ConfirmCopy());

        Assert.Equal("1 panel updated and checked, 1 put back", flow.Summary!.Title);
        Assert.Contains(flow.ResultLines(), line => line.Contains(Target) && line.Contains("was not found"));
        Assert.Contains(flow.ResultLines(), line => line.Contains("NOT saved"));
        Assert.True(flow.CanUndoLast);
    }

    [Fact]
    public void Stop_after_this_panel_stops_between_two_panels()
    {
        using var rig = new Rig();
        var flow = ToReview(rig);
        var done = 0;
        flow.Changed += () => { if (flow.Step?.Phase == HmiCopyPhase.Done && done++ == 0) flow.StopAfterThisHmi(); };

        Assert.True(flow.ConfirmCopy());

        // The panels come in the order of the reading: 03B first, then 06A.
        Assert.Contains(flow.ResultLines(), line => line.Contains(Far) && line.Contains("not touched"));
        Assert.Equal(1, flow.Done);
        Assert.False(flow.StopAsked);
    }

    [Fact]
    public void The_plan_and_the_journals_are_on_disk_after_the_copy()
    {
        using var rig = new Rig();
        var flow = ToReview(rig);

        Assert.True(flow.ConfirmCopy());

        var plan = rig.Engine.Copied.Single();
        Assert.Equal(Source, flow.Store.LoadPlan(plan.PlanId).Source);
        Assert.True(flow.Store.HasJournal(plan.PlanId, Target));
        Assert.True(flow.Store.HasJournal(plan.PlanId, Far));
        Assert.Equal(flow.Store.Root, flow.Summary!.PlansFolder);
    }

    [Fact]
    public void What_the_engine_said_is_kept_in_the_log()
    {
        using var rig = new Rig();
        var flow = ToReview(rig);

        flow.ConfirmCopy();

        Assert.Contains(flow.RunLog, line => line.Contains(Target) && line.Contains("tags as their source"));
    }

    [Fact]
    public void While_a_job_runs_nothing_can_be_clicked()
    {
        using var rig = new Rig();
        var flow = ToReview(rig);
        flow.Changed += () =>
        {
            if (!flow.IsBusy) return;
            flow.ToggleTarget(Target, false);
            flow.Read();
            flow.ShowUndo();
            flow.Back();
        };

        flow.ConfirmCopy();

        Assert.Equal(2, rig.Engine.Copied.Single().Targets.Count);
        Assert.Equal(WindowState.Result, flow.State);
    }

    // ---- undo --------------------------------------------------------------------------------------------

    [Fact]
    public void Undo_this_copy_undoes_every_panel_of_it()
    {
        using var rig = new Rig();
        var flow = ToReview(rig);
        flow.ConfirmCopy();

        Assert.Equal("Undo this copy?", flow.UndoLastConfirmation().Title);
        Assert.True(flow.UndoLast());

        Assert.Equal(new[] { Target, Far }, rig.Engine.Undone.Single().Hmis);
        Assert.Contains(flow.ResultLines(), line => line.Contains("2 panels put back as they were"));
        Assert.False(flow.CanUndoLast);
    }

    [Fact]
    public void Earlier_copies_are_listed_and_their_panels_can_be_unticked()
    {
        using var rig = new Rig();
        var flow = ToReview(rig);
        flow.ConfirmCopy();
        flow.NewCopy();
        Assert.Equal(WindowState.Start, flow.State);

        flow.ShowUndo();

        var record = Assert.Single(flow.HistoryOfProject);
        Assert.Equal(Source, record.Source);
        Assert.Equal(record.PlanId, flow.SelectedRecord!.PlanId);
        Assert.Equal(new[] { Target, Far }, flow.TickedUndoHmis);
        flow.ToggleUndoHmi(Target, false);
        Assert.Equal(new[] { Far }, flow.TickedUndoHmis);
        Assert.True(flow.CanUndo);
        Assert.Equal("Undo 1 panel?", flow.UndoConfirmation().Title);

        Assert.True(flow.ConfirmUndo());

        Assert.Equal(new[] { Far }, rig.Engine.Undone.Last().Hmis);
    }

    [Fact]
    public void Undo_of_a_copy_that_was_undone_already_is_switched_off()
    {
        using var rig = new Rig();
        var flow = ToReview(rig);
        flow.ConfirmCopy();
        flow.UndoLast();

        flow.ShowUndo();

        Assert.Single(flow.HistoryOfProject);
        Assert.Empty(flow.TickedUndoHmis);
        Assert.False(flow.CanUndo);
        Assert.False(flow.ConfirmUndo());
        Assert.Single(rig.Engine.Undone);
    }

    [Fact]
    public void A_refused_undo_leaves_the_reason_and_the_list()
    {
        using var rig = new Rig();
        var flow = ToReview(rig);
        flow.ConfirmCopy();
        rig.Engine.RefuseUndo = new WindowRefusedException("TIA Portal did not let Super Tia connect.");
        flow.ShowUndo();

        Assert.False(flow.ConfirmUndo());

        Assert.Equal(WindowState.Undo, flow.State);
        Assert.Contains("did not let", flow.Error);
    }

    // ---- what the review before the merge found ------------------------------------------------------------

    [Fact]
    public void Stop_can_be_asked_from_the_thread_of_the_window_while_the_copy_runs()
    {
        using var rig = new Rig();
        var flow = ToReview(rig);
        // The window sets the flag on its own thread while the job runs on the thread of the engine.
        var asked = 0;
        flow.Changed += () =>
        {
            if (flow.Step?.Phase != HmiCopyPhase.Making || asked++ != 0) return;
            Task.Run(() => flow.StopAfterThisHmi()).Wait();
        };

        Assert.True(flow.ConfirmCopy());

        Assert.Equal(1, flow.Done);
        Assert.False(flow.StopAsked);
    }

    [Fact]
    public void A_refused_undo_from_the_result_stays_on_the_result_with_the_reason()
    {
        using var rig = new Rig();
        var flow = ToReview(rig);
        Assert.True(flow.ConfirmCopy());
        rig.Engine.RefuseUndo = new WindowRefusedException("This project is not open in TIA Portal any more.");

        Assert.False(flow.UndoLast());

        Assert.Equal(WindowState.Result, flow.State);
        Assert.Contains("not open in TIA Portal", flow.Error);
        Assert.Equal("2 panels updated and checked", flow.Summary!.Title);
        Assert.True(flow.CanUndoLast);
    }

    [Fact]
    public void An_undo_counts_its_own_panels_and_its_log_starts_empty()
    {
        using var rig = new Rig();
        var flow = ToReview(rig);
        Assert.True(flow.ConfirmCopy());
        Assert.Contains(flow.RunLog, line => line.Contains("tags as their source"));
        flow.NewCopy();
        flow.ShowUndo();
        var totals = new List<int>();
        var copyLinesSeen = false;
        flow.Changed += () =>
        {
            if (flow.Step == null) return;
            totals.Add(flow.JobTotal);
            if (flow.RunLog.Any(line => line.Contains("tags as their source"))) copyLinesSeen = true;
        };

        Assert.True(flow.ConfirmUndo());

        Assert.Equal(new[] { 2 }, totals.Distinct());
        Assert.False(copyLinesSeen);
        Assert.Equal("2 panels put back as they were", flow.Summary!.Title);
    }

    [Fact]
    public void A_panel_that_could_not_be_put_back_completely_is_said_so_and_can_be_undone_later()
    {
        using var rig = new Rig();
        rig.Engine.PutBack[Target] = "The tag T is used by a screen of the panel.";
        rig.Engine.LeftPartly.Add(Target);
        var flow = ToReview(rig);

        Assert.True(flow.ConfirmCopy());

        Assert.Equal("1 panel updated and checked, 1 panel left partly changed", flow.Summary!.Title);
        Assert.Contains(flow.ResultLines(), line => line.StartsWith(Target + ": NOT put back completely. The tag T is used by a screen of the panel."));
        Assert.Contains(flow.ResultLines(), line => line.Contains("'Undo an earlier copy'"));
        Assert.True(flow.Summary.HasAlarm);
        flow.NewCopy();
        flow.ShowUndo();
        Assert.Equal(new[] { Target, Far }, flow.TickedUndoHmis);
    }

    /// <summary>A copy of TAG_F to PLF-03B that was interrupted after the copy wrote to the panel.</summary>
    private static HmiJournal InterruptedCopy(HmiFlow flow, bool wroteSomething)
    {
        var plan = HmiPlanBuilder.Build(HmiTestData.Project(), Source, "20261127-100000");
        flow.Store.SavePlan(plan);
        var journal = HmiJournal.For(plan, plan.Targets.Single(t => t.Hmi == Target));
        journal.StartedUtc = "2026-11-27T10:00:00Z";
        journal.Entries[0].Done = wroteSomething;
        flow.Store.SaveJournal(journal);
        return journal;
    }

    [Fact]
    public void An_interrupted_copy_is_in_the_list_and_can_be_undone()
    {
        using var rig = new Rig();
        var journal = InterruptedCopy(rig.Flow, wroteSomething: true);

        rig.Flow.ShowUndo();

        Assert.Equal(journal.PlanId, rig.Flow.SelectedRecord!.PlanId);
        Assert.Equal(new[] { Target }, rig.Flow.TickedUndoHmis);
        Assert.True(rig.Flow.CanUndo);
        Assert.True(rig.Flow.ConfirmUndo());
        Assert.Equal("1 panel put back as they were", rig.Flow.Summary!.Title);
    }

    [Fact]
    public void The_start_screen_names_an_interrupted_copy_only_when_it_wrote_something()
    {
        using var rig = new Rig();
        var journal = InterruptedCopy(rig.Flow, wroteSomething: false);
        rig.Flow.Search();
        Assert.DoesNotContain("was interrupted", rig.Flow.Notice);

        journal.Entries[0].Done = true;
        rig.Flow.Store.SaveJournal(journal);
        rig.Flow.Search();

        Assert.StartsWith("The copy of HMI tags of", rig.Flow.Notice);
        Assert.Contains("was interrupted", rig.Flow.Notice);
    }
}