using System.Text.Json;
using SuperTia.Merge.Hmi;
using SuperTia.Merge.Service;
using SuperTia.Merge.Window;

namespace SuperTia.Merge.Tests;

/// <summary>The hmi.* actions over the HMI flow, with the fake engine of the HMI window tests.</summary>
public class MergeHmiActionsTests
{
    private sealed class Rig : IDisposable
    {
        private readonly TempDir _dir = new();
        public HmiFlowTests.FakeHmiEngine Engine { get; } = new();
        public MergeEngineRecorder Refusals { get; }
        public HmiFlow Flow { get; }
        public MergeJobRegistry Jobs { get; } = new();
        public MergeEngineThread EngineThread { get; } = new("test hmi");
        public MergeRouter Router { get; }
        private int _serial;
        public string StateDir => Path.Combine(_dir.Path, "state");

        public Rig(bool modified = false)
        {
            Engine.Projects.Add(WindowFlowTests.Portal(1, @"D:\Proj\Test.ap18"));
            Engine.Modified = modified;
            Refusals = new MergeEngineRecorder(Engine);
            Flow = new HmiFlow(Refusals, HmiFlowTests.Rig.Settings(), StateDir, () => "20261127-" + (100000 + ++_serial)) { Pause = () => { } };
            Router = new MergeRouter(Jobs, EngineThread, () => Flow.Project?.ProjectPath);
            HmiActions.Register((action, handler) => Router.Register(action, handler), () => Flow, () => StateDir, Refusals);
        }

        public JsonElement Call(string action, string? args = null)
        {
            var reply = Router.Dispatch(action, args ?? "{}");
            Assert.True(reply.Success, action + ": " + reply.Error);
            return JsonDocument.Parse(reply.Payload!).RootElement.Clone();
        }

        public JsonElement Job(string action, string? args = null)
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

        public void Dispose()
        {
            EngineThread.Dispose();
            _dir.Dispose();
        }
    }

    [Fact]
    public void Search_read_and_next_give_the_HMI_screens()
    {
        using var rig = new Rig();

        var start = rig.Call("hmi.search");
        var read = rig.Job("hmi.read");
        var review = rig.Call("hmi.next");

        Assert.Equal("Start", start.GetProperty("state").GetString());
        Assert.Equal("hmi", start.GetProperty("window").GetString());
        var pick = read.GetProperty("result");
        Assert.Equal("Pick", pick.GetProperty("state").GetString());
        Assert.NotEmpty(pick.GetProperty("candidates").EnumerateArray());
        Assert.Equal("Review", review.GetProperty("state").GetString());
        Assert.NotEmpty(review.GetProperty("targets").EnumerateArray());
        Assert.NotEmpty(review.GetProperty("tags").EnumerateArray());
        Assert.True(review.GetProperty("canCopy").GetBoolean());
    }

    [Fact]
    public void Copy_without_yes_writes_nothing_and_with_yes_ends_in_the_result()
    {
        using var rig = new Rig();
        rig.Call("hmi.search");
        rig.Job("hmi.read");
        rig.Call("hmi.next");

        var question = rig.Call("hmi.copy_confirmation");
        Assert.True(question.TryGetProperty("confirmation", out var q), question.GetRawText().Substring(0, 400));
        var notYet = rig.Router.Dispatch("hmi.copy", "{}");
        Assert.StartsWith("Copy to ", question.GetProperty("confirmation").GetProperty("title").GetString());
        Assert.False(notYet.Success);
        Assert.Contains("yes = true", notYet.Error);
        Assert.Empty(rig.Engine.Copied); // nothing was written before the user said yes

        var final = rig.Job("hmi.copy", @"{""yes"": true}");

        Assert.Equal("done", final.GetProperty("state").GetString());
        var result = final.GetProperty("result");
        Assert.True(result.GetProperty("written").GetBoolean());
        Assert.Equal("Result", result.GetProperty("state").GetString());
        Assert.Contains("updated and checked", result.GetProperty("summary").GetProperty("title").GetString());
        Assert.True(result.GetProperty("canUndoLast").GetBoolean());
        Assert.Single(rig.Engine.Copied);
    }

    [Fact]
    public void A_copy_into_a_project_that_is_not_saved_is_refused_and_the_job_says_why()
    {
        using var rig = new Rig();
        rig.Call("hmi.search");
        rig.Job("hmi.read");
        rig.Call("hmi.next");
        rig.Engine.RefuseCopy = new WindowRefusedException("The project has changes that are not saved in TIA Portal. Save it there (Ctrl+S), then try again. Nothing was written.", RefusalReason.UnsavedProject);

        var final = rig.Job("hmi.copy", @"{""yes"": true}");

        Assert.Equal("failed", final.GetProperty("state").GetString());
        Assert.Equal("unsavedProject", final.GetProperty("refusal").GetProperty("reason").GetString());
        Assert.Equal("Review", final.GetProperty("result").GetProperty("state").GetString());
        Assert.False(final.GetProperty("result").GetProperty("written").GetBoolean());
    }

    [Fact]
    public void A_copy_that_stops_after_a_panel_ends_the_job_as_stopped()
    {
        using var rig = new Rig();
        rig.Call("hmi.search");
        rig.Job("hmi.read");
        rig.Call("hmi.next");
        rig.Engine.StopAnswer = true;

        var final = rig.Job("hmi.copy", @"{""yes"": true}");

        Assert.Equal("stopped", final.GetProperty("state").GetString());
        Assert.True(final.GetProperty("stoppedOnRequest").GetBoolean());
        Assert.Contains(final.GetProperty("result").GetProperty("summary").GetProperty("lines").EnumerateArray(), l => l.GetString()!.StartsWith("Stopped after"));
    }

    [Fact]
    public void Undo_of_the_copy_just_made_and_the_history()
    {
        using var rig = new Rig();
        rig.Call("hmi.search");
        rig.Job("hmi.read");
        rig.Call("hmi.next");
        rig.Job("hmi.copy", @"{""yes"": true}");

        var final = rig.Job("hmi.undo_last", @"{""yes"": true}");
        var history = rig.Call("hmi.history");

        Assert.Equal("done", final.GetProperty("state").GetString());
        Assert.Equal("2 panels put back as they were", final.GetProperty("result").GetProperty("summary").GetProperty("title").GetString());
        Assert.Single(rig.Engine.Undone);
        Assert.Single(history.GetProperty("history").EnumerateArray());
    }
}
