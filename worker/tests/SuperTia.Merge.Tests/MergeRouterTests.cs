using System.Text.Json;
using SuperTia.Merge.Service;

namespace SuperTia.Merge.Tests;

/// <summary>
/// The dispatcher's routing and the job runner, with a fake engine: a short action runs on the engine thread, a
/// job returns an id at once and reports its lines and result, stop between two PLCs, a refusal, a failure, and a
/// second request that waits for the running job.
/// </summary>
public class MergeRouterTests
{
    private sealed class Host : IDisposable
    {
        public MergeJobRegistry Jobs { get; } = new();
        public MergeEngineThread Engine { get; } = new("test engine");
        public MergeRouter Router { get; }
        public int EngineThreadId;
        public int Calls;

        public Host()
        {
            Router = new MergeRouter(Jobs, Engine, () => "D:\\Proj\\Test.ap18");
            Router.Register("win.status", (a, j) => { EngineThreadId = Environment.CurrentManagedThreadId; Calls++; return MergeJson.Model(("state", "Start"), ("plc", a.String("plc"))); });
            Router.Register("win.pick", (a, j) => MergeJson.Model(("picked", a.String("plc"))));
            Router.Register("win.copy", (a, j) =>
            {
                EngineThreadId = Environment.CurrentManagedThreadId;
                j!.Stopper = () => { j.SetStoppedOnRequest(); };
                MergeJobRegistry.Say("PLF-02A-PLC: copied");
                MergeJobRegistry.Say("PLF-02B-PLC: copied");
                return MergeJson.Model(("state", "Result"), ("yes", a.Bool("yes")));
            });
            Router.Register("cli.sync", (a, j) => MergeJson.Model(("code", 0)));
        }

        public JsonElement Json(MergeReply reply)
        {
            Assert.True(reply.Success, reply.Error);
            return JsonDocument.Parse(reply.Payload!).RootElement.Clone();
        }

        public JsonElement Status(string id, int after = 0) => Json(Router.Dispatch("job.status", MergeJson.Serialize(new { id, after })));

        /// <summary>Waits until the job is no longer running; the final status.</summary>
        public JsonElement WaitFor(string id)
        {
            for (var i = 0; i < 500; i++)
            {
                var status = Status(id);
                if (status.GetProperty("state").GetString() != "running") return status;
                Thread.Sleep(20);
            }
            throw new TimeoutException("job " + id + " did not end");
        }

        public string JobId(MergeReply reply) => Json(reply).GetProperty("job").GetProperty("id").GetString()!;

        public void Dispose() => Engine.Dispose();
    }

    private static readonly TimeSpan Short = TimeSpan.FromSeconds(10);

    [Fact]
    public void An_unknown_action_is_refused_with_the_known_ones_and_no_action_too()
    {
        using var host = new Host();

        var unknown = host.Router.Dispatch("win.nothing", "{}");
        var none = host.Router.Dispatch(null, "{}");

        Assert.False(unknown.Success);
        Assert.Contains("Unknown roll-out action 'win.nothing'.", unknown.Error);
        Assert.Contains("win.copy", unknown.Error);
        Assert.False(none.Success);
    }

    [Fact]
    public void A_known_action_without_a_handler_says_it_is_not_available_in_this_build()
    {
        using var host = new Host();

        var reply = host.Router.Dispatch("hmi.read", "{}");

        Assert.False(reply.Success);
        Assert.Contains("not available in this build", reply.Error);
    }

    [Fact]
    public void A_short_action_runs_on_the_engine_thread_and_gives_its_result()
    {
        using var host = new Host();

        var json = host.Json(host.Router.Dispatch("win.status", @"{""plc"": ""PLF-01A-PLC""}"));

        Assert.Equal("Start", json.GetProperty("state").GetString());
        Assert.Equal("PLF-01A-PLC", json.GetProperty("plc").GetString());
        Assert.NotEqual(Environment.CurrentManagedThreadId, host.EngineThreadId);
        Assert.Equal(1, host.Calls);
    }

    [Fact]
    public void A_job_returns_its_id_at_once_then_reports_lines_and_its_result()
    {
        using var host = new Host();

        var started = host.Router.Dispatch("win.copy", @"{""yes"": true}");
        var id = host.JobId(started);
        Assert.Equal("1", id);
        Assert.Equal("running", host.Json(started).GetProperty("job").GetProperty("state").GetString());
        Assert.Equal("win.copy", host.Json(started).GetProperty("job").GetProperty("action").GetString());
        Assert.Equal("D:\\Proj\\Test.ap18", host.Json(started).GetProperty("job").GetProperty("projectPath").GetString());

        var status = host.WaitFor(id);

        Assert.Equal("done", status.GetProperty("state").GetString());
        Assert.Equal(new[] { "PLF-02A-PLC: copied", "PLF-02B-PLC: copied" }, status.GetProperty("lines").EnumerateArray().Select(l => l.GetString()).ToArray());
        Assert.Equal(2, status.GetProperty("cursor").GetInt32());
        Assert.Equal("Result", status.GetProperty("result").GetProperty("state").GetString());
        Assert.Null(status.GetProperty("error").GetString());
        Assert.NotEqual(Environment.CurrentManagedThreadId, host.EngineThreadId);
    }

    [Fact]
    public void The_lines_after_a_cursor_are_only_the_new_ones()
    {
        using var host = new Host();
        var id = host.JobId(host.Router.Dispatch("win.copy", @"{""yes"": true}"));
        host.WaitFor(id);

        var first = host.Status(id);
        var rest = host.Status(id, first.GetProperty("cursor").GetInt32());

        Assert.Empty(rest.GetProperty("lines").EnumerateArray());
        Assert.Equal(first.GetProperty("cursor").GetInt32(), rest.GetProperty("cursor").GetInt32());
        Assert.Equal("done", rest.GetProperty("state").GetString());
    }

    [Fact]
    public void Job_stop_stops_a_running_job_after_its_plc_through_the_stopper()
    {
        using var gate = new ManualResetEventSlim(false);
        using var host = new Host();
        host.Router.Register("cli.sync", (a, j) =>
        {
            j!.Stopper = () => { j.SetStoppedOnRequest(); gate.Set(); };
            MergeJobRegistry.Say("PLF-02A-PLC: copied");
            gate.Wait(Short);
            return MergeJson.Model(("code", 0));
        });
        var id = host.JobId(host.Router.Dispatch("cli.sync", "{}"));
        for (var i = 0; i < 500 && host.Status(id).GetProperty("lines").GetArrayLength() == 0; i++) Thread.Sleep(10);

        var stop = host.Json(host.Router.Dispatch("job.stop", MergeJson.Serialize(new { id })));

        Assert.True(stop.GetProperty("stopped").GetBoolean());
        var final = host.WaitFor(id);
        Assert.Equal("stopped", final.GetProperty("state").GetString());
        Assert.True(final.GetProperty("stoppedOnRequest").GetBoolean());
    }

    [Fact]
    public void Job_stop_cancels_a_job_that_did_not_start_yet_and_says_so_for_one_that_ended()
    {
        using var gate = new ManualResetEventSlim(false);
        using var host = new Host();
        var ran = 0;
        host.Router.Register("cli.sync", (a, j) => { Interlocked.Increment(ref ran); gate.Wait(Short); return MergeJson.Model(("code", 0)); });
        var first = host.JobId(host.Router.Dispatch("cli.sync", "{}"));
        var second = host.JobId(host.Router.Dispatch("cli.sync", "{}"));
        Assert.Equal("2", second);

        var cancelled = host.Json(host.Router.Dispatch("job.stop", MergeJson.Serialize(new { id = second })));

        Assert.True(cancelled.GetProperty("stopped").GetBoolean());
        Assert.Contains("cancelled", cancelled.GetProperty("reason").GetString());
        Assert.Equal("stopped", host.Status(second).GetProperty("state").GetString());
        gate.Set();
        host.WaitFor(first);
        Thread.Sleep(50);
        Assert.Equal(1, Volatile.Read(ref ran));
        var again = host.Json(host.Router.Dispatch("job.stop", MergeJson.Serialize(new { id = first })));
        Assert.False(again.GetProperty("stopped").GetBoolean());
        Assert.Contains("ended already", again.GetProperty("reason").GetString());
    }

    [Fact]
    public void Job_stop_of_an_unknown_job_says_so_and_job_list_names_the_jobs()
    {
        using var host = new Host();

        var unknown = host.Json(host.Router.Dispatch("job.stop", MergeJson.Serialize(new { id = "99" })));
        Assert.False(unknown.GetProperty("stopped").GetBoolean());
        Assert.Contains("No job", unknown.GetProperty("reason").GetString());

        var id = host.JobId(host.Router.Dispatch("cli.sync", "{}"));
        host.WaitFor(id);
        var list = host.Json(host.Router.Dispatch("job.list", "{}"));
        var job = list.GetProperty("jobs").EnumerateArray().Single();
        Assert.Equal(id, job.GetProperty("id").GetString());
        Assert.Equal("cli.sync", job.GetProperty("action").GetString());
        Assert.Equal("done", job.GetProperty("state").GetString());
        Assert.Equal("unknown", host.Status("99").GetProperty("state").GetString());
    }

    [Fact]
    public async Task A_second_request_waits_until_the_running_job_is_finished()
    {
        using var gate = new ManualResetEventSlim(false);
        using var host = new Host();
        host.Router.Register("cli.sync", (a, j) => { gate.Wait(Short); return MergeJson.Model(("code", 0)); });
        var id = host.JobId(host.Router.Dispatch("cli.sync", "{}"));
        // The job is posted to the engine thread: it runs from the moment that thread takes it.
        for (var i = 0; i < 500 && !host.Router.IsJobRunning; i++) Thread.Sleep(10);
        Assert.True(host.Router.IsJobRunning);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var waiting = Task.Run(() => host.Router.Dispatch("win.status", "{}"));
        Thread.Sleep(150);
        Assert.False(waiting.IsCompleted);
        gate.Set();
        var json = host.Json(await waiting);
        Assert.Equal("Start", json.GetProperty("state").GetString());
        Assert.True(clock.Elapsed > TimeSpan.FromMilliseconds(100));

        // While the job ran, the questions about it were answered at once.
        Assert.Equal("done", host.WaitFor(id).GetProperty("state").GetString());
        Assert.False(host.Router.IsJobRunning);
    }

    [Fact]
    public void A_refusal_ends_the_job_as_failed_with_the_reason_and_the_screen()
    {
        using var host = new Host();
        host.Router.Register("cli.sync", (a, j) => throw new MergeJobFailedException("The project has unsaved changes. Save it in TIA Portal first.",
            MergeJson.Model(("state", "Review"), ("error", "The project has unsaved changes. Save it in TIA Portal first.")), new MergeRefusal("unsavedProject", new[] { "The project has unsaved changes. Save it in TIA Portal first." })));

        var id = host.JobId(host.Router.Dispatch("cli.sync", "{}"));
        var final = host.WaitFor(id);

        Assert.Equal("failed", final.GetProperty("state").GetString());
        Assert.Equal("unsavedProject", final.GetProperty("refusal").GetProperty("reason").GetString());
        Assert.Equal("The project has unsaved changes. Save it in TIA Portal first.", final.GetProperty("error").GetString());
        Assert.Equal("Review", final.GetProperty("result").GetProperty("state").GetString());
    }

    [Fact]
    public void A_failure_never_ends_the_worker_and_the_next_request_still_works()
    {
        using var host = new Host();
        host.Router.Register("cli.sync", (a, j) => throw new InvalidOperationException("boom", new Exception("inner")));
        var id = host.JobId(host.Router.Dispatch("cli.sync", "{}"));
        var final = host.WaitFor(id);

        Assert.Equal("failed", final.GetProperty("state").GetString());
        Assert.Equal("boom <- inner", final.GetProperty("error").GetString());

        var json = host.Json(host.Router.Dispatch("win.status", "{}"));
        Assert.Equal("Start", json.GetProperty("state").GetString());
    }

    [Fact]
    public void A_copy_of_the_window_without_yes_is_refused_at_once_and_starts_no_job()
    {
        using var host = new Host();

        var reply = host.Router.Dispatch("win.copy", "{}");
        var yes = host.Router.Dispatch("win.copy", @"{""yes"": false}");

        Assert.False(reply.Success);
        Assert.Contains("needs yes = true", reply.Error);
        Assert.Contains("win.copy_confirmation", reply.Error);
        Assert.False(yes.Success);
        Assert.Empty(host.Jobs.All());
        var cli = host.Router.Dispatch("cli.sync", "{}");
        Assert.True(cli.Success);
    }

    [Fact]
    public void A_failing_short_action_is_an_error_and_the_engine_goes_on()
    {
        using var host = new Host();
        host.Router.Register("win.pick", (a, j) => throw new MergeJobFailedException("not now", null));

        var reply = host.Router.Dispatch("win.pick", "{}");

        Assert.False(reply.Success);
        Assert.Equal("not now", reply.Error);
        Assert.True(host.Json(host.Router.Dispatch("win.status", "{}")).TryGetProperty("state", out _));
    }

    [Fact]
    public void The_project_of_a_job_is_the_projectPath_argument_or_the_current_project()
    {
        using var host = new Host();
        var id = host.JobId(host.Router.Dispatch("cli.sync", @"{""projectPath"": ""D:\\Other\\X.ap18""}"));
        host.WaitFor(id);
        Assert.Equal("D:\\Other\\X.ap18", host.Jobs.Find(id)!.ProjectPath);
        var current = host.JobId(host.Router.Dispatch("cli.sync", "{}"));
        host.WaitFor(current);
        Assert.Equal("D:\\Proj\\Test.ap18", host.Jobs.Find(current)!.ProjectPath);
    }

    [Fact]
    public async Task A_status_read_is_answered_at_once_while_a_job_of_its_window_runs()
    {
        using var gate = new ManualResetEventSlim(false);
        using var host = new Host();
        host.Router.RegisterStatusScreen("win.status", () => MergeJson.Model(("state", "Reading"), ("isBusy", true), ("jobId", "7")));
        host.Router.Register("win.read", (a, j) => { host.EngineThreadId = Environment.CurrentManagedThreadId; gate.Wait(Short); return MergeJson.Model(("state", "Pick")); });
        var id = host.JobId(host.Router.Dispatch("win.read", "{}"));
        for (var i = 0; i < 500 && !host.Router.IsJobRunning; i++) Thread.Sleep(10);
        Thread.Sleep(100); // the running-job marker is set just after the busy flag

        // The probe is answered while the job still runs: the snapshot, not the queued full screen.
        var json = host.Json(await Task.Run(() => host.Router.Dispatch("win.status", "{}")).WaitAsync(Short));
        Assert.Equal("Reading", json.GetProperty("state").GetString());
        Assert.Equal("7", json.GetProperty("jobId").GetString());
        Assert.Equal(0, host.Calls); // the full-screen handler never ran

        gate.Set();
        Assert.Equal("done", host.WaitFor(id).GetProperty("state").GetString());
        var full = host.Json(host.Router.Dispatch("win.status", "{}"));
        Assert.Equal("Start", full.GetProperty("state").GetString());
        Assert.Equal(1, host.Calls);
    }

    [Fact]
    public async Task A_status_read_still_queues_while_a_cli_job_runs()
    {
        using var gate = new ManualResetEventSlim(false);
        using var host = new Host();
        host.Router.RegisterStatusScreen("win.status", () => MergeJson.Model(("state", "Reading")));
        host.Router.Register("cli.sync", (a, j) => { gate.Wait(Short); return MergeJson.Model(("code", 0)); });
        var id = host.JobId(host.Router.Dispatch("cli.sync", "{}"));
        for (var i = 0; i < 500 && !host.Router.IsJobRunning; i++) Thread.Sleep(10);
        Thread.Sleep(100); // the running-job marker is set just after the busy flag

        // The window flow rests during a cli.* job: the status read queues behind it, as before.
        var probe = Task.Run(() => host.Router.Dispatch("win.status", "{}"));
        Thread.Sleep(150);
        Assert.False(probe.IsCompleted);

        gate.Set();
        Assert.Equal("Start", host.Json(await probe.WaitAsync(Short)).GetProperty("state").GetString());
    }

}
