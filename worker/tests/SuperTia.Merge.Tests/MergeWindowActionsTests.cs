using System.Text.Json;
using SuperTia.Merge;
using SuperTia.Merge.Config;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;
using SuperTia.Merge.Service;
using SuperTia.Merge.Window;

namespace SuperTia.Merge.Tests;

/// <summary>
/// The win.* actions over the flow, with the fake TIA Portal of the window tests: the screen models the actions
/// return, a copy with and without yes, a refusal, a stop between two PLCs, and the settings of a new project in
/// their own folder. In the "merge-folders" collection: it swaps the static MergeFolders.Root and must not run
/// in parallel with the other classes that swap the same static.
/// </summary>
[Collection("merge-folders")]
public class MergeWindowActionsTests
{
    private const string Project = @"D:\Proj\Test.ap18";

    internal sealed class Rig : IDisposable
    {
        public TempDir Dir { get; } = new();
        public WindowFlowTests.FakeEngine Engine { get; } = new();
        public MergeEngineRecorder Refusals { get; }
        public WindowFlow Flow { get; }
        public MergeJobRegistry Jobs { get; } = new();
        public MergeEngineThread EngineThread { get; } = new("test window");
        public MergeRouter Router { get; }
        public string StateDir => Path.Combine(Dir.Path, "state");

        public Rig(Func<string, string> project, bool modified = false, SuperTia.Contracts.MachineWriteLock? writeLock = null)
        {
            var snapshot = project(Dir.Path);
            Engine.SnapshotOf = () => Snapshot.Load(snapshot);
            Engine.Modified = modified;
            Engine.Projects.Add(WindowFlowTests.Portal(1, Project));
            Refusals = new MergeEngineRecorder(Engine);
            var serial = 0;
            // The engine's lines go to the job (job.status gives them), as the service wires it.
            Flow = new WindowFlow(Refusals, WindowFlowTests.Config(), StateDir, () => "20261126-" + (100000 + ++serial), Jobs.Line) { Pause = () => { } };
            Router = new MergeRouter(Jobs, EngineThread, () => Flow.Project?.ProjectPath, writeLock);
            WindowActions.Register(Router, () => Flow, () => StateDir, Refusals);
        }

        /// <summary>Dispatches an action as the worker does; the JSON of the answer.</summary>
        public JsonElement Call(string action, string? args = null)
        {
            var reply = Router.Dispatch(action, args ?? "{}");
            Assert.True(reply.Success, action + ": " + reply.Error);
            return JsonDocument.Parse(reply.Payload!).RootElement.Clone();
        }

        /// <summary>Dispatches a job action, waits for it, and gives the final job.status.</summary>
        public JsonElement Job(string action, string? args = null)
        {
            var started = Call(action, args);
            var id = started.GetProperty("job").GetProperty("id").GetString()!;
            return Wait(id);
        }

        /// <summary>Search, read (a job), go to the review and tick "I checked the values that will change", as the user does before a copy.</summary>
        public JsonElement Review()
        {
            Call("win.search");
            Job("win.read");
            var review = Call("win.next");
            Assert.True(review.GetProperty("needsValueCheck").GetBoolean(), "the fixture changes start values: the review needs the value check");
            Assert.False(review.GetProperty("canCopy").GetBoolean());
            var ticked = Call("win.set_value_checked", @"{""on"": true}");
            Assert.True(ticked.GetProperty("canCopy").GetBoolean(), ticked.GetRawText().Substring(0, 300));
            return ticked;
        }

        public JsonElement Wait(string id)
        {
            for (var i = 0; i < 1000; i++)
            {
                var status = Call("job.status", MergeJson.Serialize(new { id }));
                if (status.GetProperty("state").GetString() != "running") return status;
                Thread.Sleep(20);
            }
            throw new TimeoutException("job " + id + " did not end");
        }

        public void Dispose()
        {
            EngineThread.Dispose();
            Dir.Dispose();
        }
    }

    [Fact]
    public void Search_gives_the_start_screen_and_status_gives_it_again()
    {
        using var rig = new Rig(WindowFlowTests.WithChange);

        var start = rig.Call("win.search");
        var status = rig.Call("win.status");

        Assert.Equal("Start", start.GetProperty("state").GetString());
        Assert.Equal(Project, start.GetProperty("project").GetProperty("projectPath").GetString());
        Assert.Equal(1, start.GetProperty("projects").GetArrayLength());
        Assert.StartsWith("Settings: 1 PLC group (platform)", start.GetProperty("settingsText").GetString());
        Assert.False(start.GetProperty("settingsNeeded").GetBoolean());
        Assert.Null(start.GetProperty("readRefusal").GetString());
        Assert.Equal("Start", status.GetProperty("state").GetString());
        Assert.Equal(1, rig.Engine.Searches);
    }

    [Fact]
    public void Read_is_a_job_that_ends_on_which_PLC_has_the_change()
    {
        using var rig = new Rig(WindowFlowTests.WithChange);

        rig.Call("win.search");
        var final = rig.Job("win.read");

        Assert.Equal("done", final.GetProperty("state").GetString());
        var pick = final.GetProperty("result");
        Assert.Equal("Pick", pick.GetProperty("state").GetString());
        Assert.Equal(new[] { "PLF-01A-PLC", "PLF-08A-PLC", "PLF-08B-PLC" }, pick.GetProperty("candidates").EnumerateArray().Select(c => c.GetProperty("plc").GetString()).ToArray());
        Assert.Equal("PLF-01A-PLC", pick.GetProperty("source").GetProperty("plc").GetString());
        Assert.Equal(5, pick.GetProperty("groupPlcs").GetArrayLength());
        Assert.True(pick.GetProperty("canShowGrid").GetBoolean());
        Assert.Equal(5, rig.Engine.ProgressCalls);
    }

    [Fact]
    public void Next_gives_the_review_with_objects_and_targets_and_the_copy_question()
    {
        using var rig = new Rig(WindowFlowTests.WithChange);
        rig.Call("win.search");
        rig.Job("win.read");

        var review = rig.Call("win.next");
        Assert.Equal("Review", review.GetProperty("state").GetString());
        // Start values change in this project: Copy stays off until "I checked the values that will change" is ticked.
        Assert.True(review.GetProperty("needsValueCheck").GetBoolean());
        Assert.False(review.GetProperty("canCopy").GetBoolean());
        Assert.Equal("Tick 'I checked the values that will change' first.", review.GetProperty("copyRefusal").GetString());
        Assert.NotEmpty(review.GetProperty("valueChanges").EnumerateArray());
        var checkedValues = rig.Call("win.set_value_checked", @"{""on"": true}");
        Assert.True(checkedValues.GetProperty("valueChecked").GetBoolean());
        Assert.True(checkedValues.GetProperty("canCopy").GetBoolean());
        review = checkedValues;
        Assert.True(review.GetProperty("objects").EnumerateArray().All(o => o.GetProperty("ticked").GetBoolean()));
        Assert.Contains(review.GetProperty("objects").EnumerateArray(), o => o.GetProperty("name").GetString() == "FC_HEARTBEAT_LOGGING_CHR");
        var rows = review.GetProperty("targetRows").EnumerateArray().ToDictionary(r => r.GetProperty("plc").GetString()!, r => r);
        Assert.True(rows["PLF-02A-PLC"].GetProperty("ticked").GetBoolean());
        Assert.False(rows["PLF-08A-PLC"].GetProperty("ticked").GetBoolean());
        Assert.Equal(new[] { "FC_MYC" }, rows["PLF-08A-PLC"].GetProperty("ownVersion").EnumerateArray().Select(v => v.GetString()).ToArray());
        Assert.Equal(2, review.GetProperty("targetCount").GetInt32());
        Assert.True(review.GetProperty("canCopy").GetBoolean());
        var question = rig.Call("win.copy_confirmation");
        Assert.Equal("Copy to 2 PLCs?", question.GetProperty("confirmation").GetProperty("title").GetString());
        Assert.Equal("Copy to 2 PLCs", question.GetProperty("confirmation").GetProperty("yesButton").GetString());
        Assert.False(question.GetProperty("written").GetBoolean());
    }

    [Fact]
    public void Ticks_come_back_in_the_review()
    {
        using var rig = new Rig(WindowFlowTests.WithChange);
        rig.Review();

        var unticked = rig.Call("win.toggle_object", @"{""name"": ""FC_HEARTBEAT_LOGGING_CHR"", ""on"": false}");
        var ticked = rig.Call("win.toggle_target", @"{""plc"": ""PLF-08A-PLC"", ""on"": true}");

        Assert.False(unticked.GetProperty("objects").EnumerateArray().Single(o => o.GetProperty("name").GetString() == "FC_HEARTBEAT_LOGGING_CHR").GetProperty("ticked").GetBoolean());
        Assert.True(ticked.GetProperty("targetRows").EnumerateArray().Single(r => r.GetProperty("plc").GetString() == "PLF-08A-PLC").GetProperty("ticked").GetBoolean());
        Assert.Equal(3, ticked.GetProperty("targetCount").GetInt32());
    }

    [Fact]
    public void Copy_without_yes_writes_nothing_and_gives_the_question()
    {
        using var rig = new Rig(WindowFlowTests.WithChange);
        rig.Review();
        var jobsBefore = rig.Jobs.All().Count;

        var reply = rig.Router.Dispatch("win.copy", "{}");

        Assert.False(reply.Success);
        Assert.Contains("needs yes = true", reply.Error);
        Assert.Contains("win.copy_confirmation", reply.Error);
        Assert.Empty(rig.Engine.Copied);
        Assert.Equal(jobsBefore, rig.Jobs.All().Count); // a refused copy starts no job
    }

    [Fact]
    public void Copy_with_yes_is_a_job_that_ends_in_the_result_screen()
    {
        using var rig = new Rig(WindowFlowTests.WithChange);
        rig.Review();

        var final = rig.Job("win.copy", @"{""yes"": true}");

        Assert.Equal("done", final.GetProperty("state").GetString());
        var result = final.GetProperty("result");
        Assert.True(result.GetProperty("written").GetBoolean());
        Assert.Equal("Result", result.GetProperty("state").GetString());
        Assert.Equal("2 PLCs updated and checked", result.GetProperty("summary").GetProperty("title").GetString());
        Assert.False(result.GetProperty("lastWasUndo").GetBoolean());
        Assert.True(result.GetProperty("canUndoLast").GetBoolean());
        Assert.Contains(CopySummary.NotSavedLine, result.GetProperty("resultLines").EnumerateArray().Select(l => l.GetString()));
        Assert.Contains(final.GetProperty("lines").EnumerateArray(), l => l.GetString()!.StartsWith("PLF-02A-PLC: synced"));
        Assert.Single(rig.Engine.Copied);
        Assert.Equal(2, rig.Engine.Copied[0].Targets.Count);
    }

    [Fact]
    public void A_copy_into_a_project_that_is_not_saved_is_refused_and_the_job_says_why()
    {
        using var rig = new Rig(WindowFlowTests.WithChange);
        rig.Review();
        rig.Engine.RefuseCopy = new WindowRefusedException("The project has changes that are not saved in TIA Portal. Save it there (Ctrl+S), then try again. Nothing was written.", RefusalReason.UnsavedProject);

        var final = rig.Job("win.copy", @"{""yes"": true}");

        Assert.Equal("failed", final.GetProperty("state").GetString());
        Assert.Equal("unsavedProject", final.GetProperty("refusal").GetProperty("reason").GetString());
        Assert.StartsWith("The project has changes that are not saved", final.GetProperty("error").GetString());
        var review = final.GetProperty("result");
        Assert.Equal("Review", review.GetProperty("state").GetString());
        Assert.False(review.GetProperty("written").GetBoolean());
        Assert.Equal("unsavedProject", review.GetProperty("refusal").GetProperty("reason").GetString());
    }

    [Fact]
    public void Job_stop_stops_the_copy_after_the_PLC_it_works_on()
    {
        using var rig = new Rig(WindowFlowTests.WithChange);
        rig.Review();
        rig.Engine.DuringCopy = () => rig.Call("job.stop", MergeJson.Serialize(new { id = MergeJobRegistry.Current!.Id }));

        var final = rig.Job("win.copy", @"{""yes"": true}");

        Assert.Equal("stopped", final.GetProperty("state").GetString());
        Assert.True(final.GetProperty("stoppedOnRequest").GetBoolean());
        var result = final.GetProperty("result");
        Assert.Equal("Result", result.GetProperty("state").GetString());
        Assert.Equal(new[] { "PLF-02B-PLC" }, result.GetProperty("summary").GetProperty("notTouched").EnumerateArray().Select(p => p.GetString()).ToArray());
        Assert.Contains("Stopped as you asked. 1 PLC was not touched: PLF-02B-PLC.", result.GetProperty("resultLines").EnumerateArray().Select(l => l.GetString()));
    }

    [Fact]
    public void Undo_of_the_copy_just_made_is_a_job_and_history_lists_the_copy()
    {
        using var rig = new Rig(WindowFlowTests.WithChange);
        rig.Review();
        rig.Job("win.copy", @"{""yes"": true}");

        var question = rig.Call("win.undo_last_confirmation");
        var final = rig.Job("win.undo_last", @"{""yes"": true}");
        var history = rig.Call("win.history");

        Assert.Equal("Undo this copy?", question.GetProperty("confirmation").GetProperty("title").GetString());
        Assert.Equal("done", final.GetProperty("state").GetString());
        Assert.Equal("Result", final.GetProperty("result").GetProperty("state").GetString());
        Assert.True(final.GetProperty("result").GetProperty("lastWasUndo").GetBoolean());
        Assert.Equal("2 PLCs put back as they were", final.GetProperty("result").GetProperty("summary").GetProperty("title").GetString());
        Assert.Single(rig.Engine.Undone);
        Assert.Single(history.GetProperty("history").EnumerateArray());
        Assert.False(history.GetProperty("history")[0].GetProperty("canRollback").GetBoolean());
    }

    [Fact]
    public void The_grid_and_the_earlier_copies_are_screens_too()
    {
        using var rig = new Rig(WindowFlowTests.WithChange);
        rig.Call("win.search");
        rig.Job("win.read");

        var grid = rig.Call("win.show_grid");
        var square = rig.Call("win.grid_square", @"{""row"": 0, ""plc"": ""PLF-01A-PLC""}");

        Assert.Equal("Grid", grid.GetProperty("state").GetString());
        Assert.Equal("platform", grid.GetProperty("gridGroup").GetString());
        Assert.Equal(5, grid.GetProperty("gridColumns").GetArrayLength());
        Assert.True(grid.GetProperty("gridRows").GetArrayLength() > 0);
        Assert.Equal("Grid", square.GetProperty("state").GetString());
        Assert.NotEmpty(square.GetProperty("gridDetail").EnumerateArray());
        var back = rig.Call("win.back");
        Assert.Equal("Pick", back.GetProperty("state").GetString());
        var undo = rig.Call("win.show_undo");
        Assert.Equal("Undo", undo.GetProperty("state").GetString());
        Assert.Empty(undo.GetProperty("history").EnumerateArray());
    }

    [Fact]
    public void A_reading_that_fails_ends_the_job_as_failed_with_the_reason()
    {
        using var rig = new Rig(WindowFlowTests.WithChange);
        rig.Call("win.search");
        rig.Engine.FailOnRead = new WindowException("TIA Portal did not let Super Tia connect. Nothing was changed. Click Read the PLCs again.");

        var final = rig.Job("win.read");

        Assert.Equal("failed", final.GetProperty("state").GetString());
        Assert.StartsWith("TIA Portal did not let Super Tia connect", final.GetProperty("error").GetString());
        Assert.Equal("Start", final.GetProperty("result").GetProperty("state").GetString());
        Assert.Null(final.GetProperty("refusal").GetString());
    }

    [Fact]
    public void A_project_that_is_not_set_up_gets_its_settings_in_its_own_folder_and_step_two_after_the_reading()
    {
        var before = MergeFolders.Root;
        using var dir = new TempDir();
        MergeFolders.Root = Path.Combine(dir.Path, "rollout");
        try
        {
            using var rig = new Rig(WindowFlowTests.WithChange);
            var serial = 0;
            var flow = new WindowFlow(rig.Refusals, new TiaMergeConfig(), MergeFolders.BootstrapStateDir, () => "20261203-" + (100000 + ++serial))
            {
                FindSettingsFile = MergeFolders.SettingsFileOfProjectFileName,
                FoldersForProject = MergeFolders.FoldersFor,
                SettingsFolder = MergeFolders.Root,
                Pause = () => { }
            };
            var router = new MergeRouter(rig.Jobs, rig.EngineThread, () => flow.Project?.ProjectPath);
            WindowActions.Register(router, () => flow, () => flow.Config.ConfigFilePath.Length > 0 ? flow.Config.ResolveStateDir() : MergeFolders.BootstrapStateDir, rig.Refusals);
            JsonElement Call(string action, string? args = null)
            {
                var reply = router.Dispatch(action, args ?? "{}");
                Assert.True(reply.Success, action + ": " + reply.Error);
                return JsonDocument.Parse(reply.Payload!).RootElement.Clone();
            }
            JsonElement Job(string action, string? args = null)
            {
                var id = Call(action, args).GetProperty("job").GetProperty("id").GetString()!;
                for (var i = 0; i < 1000; i++)
                {
                    var status = Call("job.status", MergeJson.Serialize(new { id }));
                    if (status.GetProperty("state").GetString() != "running") return status;
                    Thread.Sleep(20);
                }
                throw new TimeoutException();
            }

            var start = Call("win.search");
            Assert.True(start.GetProperty("settingsNeeded").GetBoolean());
            Assert.Equal("This project is not set up for Super Tia yet: the settings are for no project.", start.GetProperty("readRefusal").GetString());

            var settings = Job("win.open_settings");
            Assert.Equal("done", settings.GetProperty("state").GetString());
            var screen = settings.GetProperty("result");
            Assert.Equal("Settings", screen.GetProperty("state").GetString());
            Assert.Equal("NewProject", screen.GetProperty("settingsOpenedAs").GetString());
            Assert.Single(screen.GetProperty("groups").EnumerateArray());
            Assert.Equal(new[] { "PLF-01A-PLC", "PLF-02A-PLC", "PLF-02B-PLC", "PLF-08A-PLC", "PLF-08B-PLC" }, screen.GetProperty("groups")[0].GetProperty("plcs").EnumerateArray().Select(p => p.GetString()).ToArray());
            var file = MergeFolders.SettingsFile(Project);
            Assert.Equal(file, screen.GetProperty("settingsFileToWrite").GetString());
            Assert.False(File.Exists(file));

            var saved = Job("win.save_groups");

            Assert.Equal("done", saved.GetProperty("state").GetString());
            var step2 = saved.GetProperty("result");
            Assert.Equal("Settings", step2.GetProperty("state").GetString());
            Assert.Equal("OwnValues", step2.GetProperty("settingsOpenedAs").GetString());
            Assert.True(File.Exists(file));
            var config = TiaMergeConfig.Load(file);
            Assert.Equal(Project, config.ProjectPath);
            Assert.Equal("state", config.StateDir);
            Assert.Equal(Path.Combine(MergeFolders.ProjectFolder(Project), "state"), config.ResolveStateDir());
            Assert.Equal("PLC", config.Families[0].Name);
            // The first reading went to the project's own state folder (the fake engine only notes the folder; the real
            // one writes its snapshots below it), and what the window remembers lies there too.
            Assert.Equal(Path.Combine(config.ResolveStateDir(), "snapshots"), rig.Engine.ReadingsFolder);
            Assert.Equal(Path.Combine(config.ResolveStateDir(), "snapshots"), Path.GetDirectoryName(rig.Engine.ReadDir));
            Assert.True(File.Exists(Path.Combine(config.ResolveStateDir(), "window-settings.json")));
            Assert.Equal(Path.Combine(MergeFolders.ProjectFolder(Project), "state"), step2.GetProperty("stateDir").GetString());

            var own = Call("win.save_own_values");
            Assert.Equal("Pick", own.GetProperty("state").GetString());
            Assert.Single(TiaMergeConfig.Load(file).Families);
        }
        finally
        {
            MergeFolders.Root = before;
        }
    }
}
