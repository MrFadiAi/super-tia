using System.Text.Json;
using SuperTia.McpServer.Merge;
using SuperTia.McpServer.Trust;
using Xunit;

namespace SuperTia.Tests;

/// <summary>
/// <c>supertia merge</c>: TiaMerge's command line with the same options and exit codes, handed to the roll-out engine
/// of the worker. The worker is a fake that answers like MergeRouter does.
/// </summary>
public class MergeCommandLineTests
{
    private sealed class FakeCall : IMergeCall
    {
        /// <summary>Answers in order per action; the last one repeats.</summary>
        public Dictionary<string, Queue<string>> Answers { get; } = new(StringComparer.Ordinal);

        public List<(string Action, string Args, int? Version)> Calls { get; } = new();

        public void Will(string action, params string[] replies)
        {
            Answers[action] = new Queue<string>(replies);
        }

        public Task<string> CallAsync(string action, string argsJson, int? tiaVersion)
        {
            Calls.Add((action, argsJson, tiaVersion));
            var queue = Answers.GetValueOrDefault(action);
            return Task.FromResult(queue == null ? "{}" : queue.Count > 1 ? queue.Dequeue() : queue.Peek());
        }
    }

    private static JsonElement ArgsOf(FakeCall call, string action)
        => JsonDocument.Parse(call.Calls.First(c => c.Action == action).Args).RootElement;

    // ------------------------------------------------------------------ the words

    [Fact]
    public void TiaMerge_s_Commands_And_Options_Become_The_Action_And_Its_Arguments()
    {
        var list = MergeCommandLine.Parse(["list"]);
        Assert.Equal("cli.list", list.Action);
        Assert.Empty(list.Arguments);
        Assert.Null(list.TiaVersion);

        var plan = MergeCommandLine.Parse(["plan", "--source", "PLF-01A-PLC", "--targets=PLF-02A-PLC,all", "--skip-same", "--only", "FC_*,OB1"]);
        Assert.Equal("cli.plan", plan.Action);
        Assert.Empty(plan.Problems);
        Assert.Equal("PLF-01A-PLC", plan.Arguments["source"]);
        Assert.Equal("PLF-02A-PLC,all", plan.Arguments["targets"]);
        Assert.Equal(true, plan.Arguments["skipSame"]); // the flag
        Assert.Equal("FC_*,OB1", plan.Arguments["only"]);

        Assert.Equal("D:\\plans\\p.json", MergeCommandLine.Parse(["sync", "--plan", "D:\\plans\\p.json", "--yes"]).Arguments["planFile"]);
        Assert.Equal(true, MergeCommandLine.Parse(["sync", "--plan=x", "--yes", "--no-compile"]).Arguments["noCompile"]);
        Assert.Equal(true, MergeCommandLine.Parse(["rollback", "--plan", "20261203-100000", "--all", "--yes", "--force"]).Arguments["all"]);
        Assert.Equal(new List<object?> { "platform=PLF-*PLC", "cells=CEL_*" }, MergeCommandLine.Parse(["init", "--family", "platform=PLF-*PLC", "--family", "cells=CEL_*"]).Arguments["family"]);
        Assert.Equal("platform:FC_MYC", MergeCommandLine.Parse(["init", "--family", "a=b", "--protect", "platform:FC_MYC"]).Arguments["protect"]);
    }

    [Fact]
    public void The_Project_And_The_Version_Are_For_Every_Command()
    {
        var request = MergeCommandLine.Parse(["diff", "--project", @"D:\Proj\Test.ap18", "--tia-version", "18", "--wait", "30"]);

        Assert.Equal(@"D:\Proj\Test.ap18", request.ProjectPath);
        Assert.Equal(@"D:\Proj\Test.ap18", request.Arguments["projectPath"]); // the engine selects the project by it
        Assert.Equal(18, request.TiaVersion);
        Assert.Equal(30, request.WaitSeconds);
    }

    [Fact]
    public void Any_Action_Of_The_Engine_Is_Reachable()
    {
        var status = MergeCommandLine.Parse(["action", "win.status"]);
        Assert.Equal("win.status", status.Action);
        Assert.Empty(status.Problems);

        var toggle = MergeCommandLine.Parse(["action", "win.toggle_target", "--plc", "PLF-02A-PLC", "--on", "true"]);
        Assert.Equal("PLF-02A-PLC", toggle.Arguments["plc"]);
        Assert.Equal(true, toggle.Arguments["on"]);

        var job = MergeCommandLine.Parse(["action", "job.status", "--id", "3", "--after", "12"]);
        Assert.Equal(3, job.Arguments["id"]);
        Assert.Equal(12, job.Arguments["after"]);
        Assert.Empty(job.Problems);
    }

    [Fact]
    public void What_Is_Wrong_Is_Said_And_Nothing_Runs()
    {
        Assert.Equal("Unknown merge command 'copy'.", MergeCommandLine.Parse(["copy"]).Problems[0]);
        var option = MergeCommandLine.Parse(["list", "--source", "X"]);
        Assert.Contains("Unknown option --source for list.", option.Problems);
        Assert.Contains("--tia-version needs 16, 18 or 21.", MergeCommandLine.Parse(["list", "--tia-version", "17"]).Problems);
        Assert.Contains("Unexpected word 'X': options start with --.", MergeCommandLine.Parse(["plan", "X"]).Problems);
        Assert.Contains(MergeCommandLine.Parse(["action", "nope"]).Problems, problem => problem.StartsWith("Unknown merge command", StringComparison.Ordinal));
        Assert.Equal("", MergeCommandLine.Parse([]).Problems[0]); // no words: the help
        Assert.Equal("", MergeCommandLine.Parse(["--help"]).Problems[0]);
    }

    // ------------------------------------------------------------------ running

    [Fact]
    public async Task A_Command_s_Lines_Come_As_The_Engine_Reports_Them_And_The_Code_Is_TiaMerge_s()
    {
        var call = new FakeCall();
        call.Will("cli.list", "{\"job\":{\"id\":\"1\",\"state\":\"running\"},\"poll\":\"job.status\",\"cursor\":0}");
        call.Will("job.status",
            "{\"lines\":[\"TIA Portal V18, project Test\",\"PLF-01A-PLC  platform  5 blocks\"],\"cursor\":2,\"state\":\"running\"}",
            "{\"lines\":[\"PLF-08A-PLC  platform  4 blocks\"],\"cursor\":3,\"state\":\"done\",\"result\":{\"code\":0,\"output\":[]}}");
        var output = new StringWriter();
        var error = new StringWriter();

        var code = await MergeCommandLine.Run(MergeCommandLine.Parse(["list", "--tia-version", "18"]), call, output, error);

        Assert.Equal(0, code);
        Assert.Equal("TIA Portal V18, project Test" + Environment.NewLine + "PLF-01A-PLC  platform  5 blocks" + Environment.NewLine
            + "PLF-08A-PLC  platform  4 blocks" + Environment.NewLine, output.ToString());
        Assert.Equal("", error.ToString());
        // The status is asked with the cursor of the answer before, and on the same version.
        Assert.Equal("{\"id\":\"1\",\"after\":0}", call.Calls[1].Args);
        Assert.Equal("{\"id\":\"1\",\"after\":2}", call.Calls[2].Args);
        Assert.All(call.Calls, c => Assert.Equal(18, c.Version));
    }

    [Fact]
    public async Task The_Codes_Of_TiaMerge_Come_Out_Of_The_Command()
    {
        foreach (var (state, result, expected) in new[] {
            ("done", "\"result\":{\"code\":1}", 1), ("done", "\"result\":{\"code\":2,\"refused\":true}", 2), ("done", "\"result\":{\"code\":4}", 4),
            ("stopped", "\"result\":{\"code\":0}", 0), ("failed", "\"error\":\"TIA Portal did not answer\"", 3) })
        {
            var call = new FakeCall();
            call.Will("cli.diff", "{\"job\":{\"id\":\"7\"}}");
            call.Will("job.status", "{\"lines\":[],\"cursor\":0,\"state\":" + JsonSerializer.Serialize(state) + "," + result + "}");
            var error = new StringWriter();

            Assert.Equal(expected, await MergeCommandLine.Run(MergeCommandLine.Parse(["diff", "--tia-version", "21"]), call, new StringWriter(), error));
            Assert.Equal(state == "failed" ? 1 : 0, error.ToString().Split('\n').Count(l => l.Length > 0));
        }
    }

    [Fact]
    public async Task A_Job_That_Failed_Prints_Its_Error_And_The_Lines_Of_A_Refusal()
    {
        var call = new FakeCall();
        call.Will("cli.sync", "{\"job\":{\"id\":\"2\"}}");
        call.Will("job.status", "{\"lines\":[],\"cursor\":0,\"state\":\"failed\",\"error\":\"The project has changes that are not saved.\","
            + "\"refusal\":{\"reason\":\"unsavedProject\",\"lines\":[\"Save it there (Ctrl+S), then try again.\"]}}");
        var error = new StringWriter();

        var code = await MergeCommandLine.Run(MergeCommandLine.Parse(["sync", "--plan", "p.json", "--yes"]), call, new StringWriter(), error);

        Assert.Equal(3, code);
        Assert.Contains("error: The project has changes that are not saved.", error.ToString());
        Assert.Contains("Save it there (Ctrl+S), then try again.", error.ToString());
        Assert.Equal("{\"planFile\":\"p.json\",\"yes\":true}", call.Calls[0].Args);
    }

    [Fact]
    public async Task A_Short_Action_Prints_Its_JSON_And_An_Error_Is_An_Error()
    {
        var call = new FakeCall();
        call.Will("win.status", "{\"state\":\"Pick\",\"canShowGrid\":true}");
        var output = new StringWriter();
        Assert.Equal(0, await MergeCommandLine.Run(MergeCommandLine.Parse(["action", "win.status"]), call, output, new StringWriter()));
        Assert.Contains("\"state\": \"Pick\"", output.ToString());

        call.Will("win.next", "Error: The project is not open in TIA Portal.");
        var error = new StringWriter();
        Assert.Equal(3, await MergeCommandLine.Run(MergeCommandLine.Parse(["action", "win.next"]), call, new StringWriter(), error));
        Assert.Contains("Error: The project is not open", error.ToString());
    }

    [Fact]
    public async Task With_Wait_A_Reading_That_Is_Not_Done_Gives_Its_Job_Id_A_Copy_Runs_To_The_End()
    {
        var running = "{\"lines\":[\"reading ...\"],\"cursor\":1,\"state\":\"running\"}";
        var call = new FakeCall();
        call.Will("cli.snapshot", "{\"job\":{\"id\":\"5\"}}");
        call.Will("job.status", running);
        var error = new StringWriter();

        Assert.Equal(0, await MergeCommandLine.Run(MergeCommandLine.Parse(["snapshot", "--wait", "1"]), call, new StringWriter(), error));
        Assert.Contains("job 5", error.ToString());
        Assert.Contains("supertia merge action job.status --id 5", error.ToString());

        // A copy never stops with the command line: its worker lives in this process.
        var copy = new FakeCall();
        copy.Will("win.copy", "{\"job\":{\"id\":\"6\"}}");
        copy.Will("job.status", running, "{\"lines\":[],\"cursor\":1,\"state\":\"done\",\"result\":{\"written\":true}}");
        var copyError = new StringWriter();
        Assert.Equal(0, await MergeCommandLine.Run(MergeCommandLine.Parse(["action", "win.copy", "--wait", "1", "--yes", "true"]), copy, new StringWriter(), copyError));
        Assert.Equal("", copyError.ToString());
    }

    [Fact]
    public async Task Wrong_Words_Print_The_Help_And_Exit_With_4_And_Nothing_Runs()
    {
        var call = new FakeCall();
        var output = new StringWriter();
        var error = new StringWriter();

        Assert.Equal(4, await MergeCommandLine.Run(MergeCommandLine.Parse(["copy"]), call, output, error));
        Assert.Contains("Unknown merge command 'copy'.", error.ToString());
        Assert.Contains("supertia merge <command> [options]", error.ToString());
        Assert.Equal(0, await MergeCommandLine.Run(MergeCommandLine.Parse(["--help"]), call, output, error));
        Assert.Contains("supertia merge <command> [options]", output.ToString());
        Assert.Empty(call.Calls);
    }
}

/// <summary>Which TIA Portal version a command runs in: the one that has the project open.</summary>
public class MergeHostTests
{
    private const string Search = "{{\"state\":\"Start\",\"project\":{{\"projectPath\":{0}}},\"projects\":[{{\"projectPath\":{0}}}]}}";

    private sealed class FakeCall(params (int Version, string Project)[] open) : IMergeCall
    {
        public List<int> Asked { get; } = new();

        public Task<string> CallAsync(string action, string argsJson, int? tiaVersion)
        {
            Asked.Add(tiaVersion!.Value);
            var project = open.FirstOrDefault(o => o.Version == tiaVersion.Value).Project;
            return Task.FromResult(project == null ? "{\"state\":\"Start\",\"project\":null}" : string.Format(Search, JsonSerializer.Serialize(project)));
        }
    }

    [Fact]
    public async Task The_Version_With_The_Open_Project_Is_Taken_And_Others_Are_Named()
    {
        var one = new FakeCall((16, ""), (18, @"D:\Proj\Test.ap18"), (21, ""));
        Assert.Equal(18, (await MergeHost.ResolveVersion(one, [16, 18, 21], null)).Version);
        Assert.Equal(new[] { 16, 18, 21 }, one.Asked);

        var none = new FakeCall((18, ""), (21, ""));
        Assert.Contains("No TIA Portal has a project open", (await MergeHost.ResolveVersion(none, [18, 21], null)).Problem);

        var two = new FakeCall((16, @"D:\Proj\Old.ap16"), (21, @"D:\New\Test.ap21"));
        var problem = (await MergeHost.ResolveVersion(two, [16, 21], null)).Problem;
        Assert.Contains("Several TIA Portal versions have a project open", problem);
        Assert.Contains("V16 D:\\Proj\\Old.ap16", problem);
        Assert.Contains("V21 D:\\New\\Test.ap21", problem);
    }

    [Fact]
    public void With_A_Project_The_Version_Is_The_One_That_Has_It_Open()
    {
        var fake = new FakeCall((16, @"D:\Proj\Test.ap16"), (21, @"D:\Proj\Test.ap21"));

        // The same file whatever its letters and slashes are.
        Assert.Equal(21, MergeHost.ResolveVersion(fake, [16, 21], @"d:/proj/test.ap21").Result.Version);
        Assert.Equal(16, MergeHost.ResolveVersion(fake, [16, 21], @"D:\Proj\Test.ap16").Result.Version);
        Assert.Contains("is not open in TIA Portal", MergeHost.ResolveVersion(fake, [16, 21], @"D:\Proj\Other.ap21").Result.Problem);
    }

    private sealed class UntrustedCall(int[] refusing) : IMergeCall
    {
        public Task<string> CallAsync(string action, string argsJson, int? tiaVersion)
        {
            // What the host answers for a TIA Portal that would ask (see TrustQuestion); a version that trusts has no project open.
            var major = tiaVersion!.Value;
            return Task.FromResult(refusing.Contains(major) ? "Error: " + TrustQuestion.Text(major) : "{\"state\":\"Start\",\"project\":null}");
        }
    }

    [Fact]
    public async Task When_No_Version_Trusts_Super_Tia_The_Command_Says_That_And_Not_That_No_Project_Would_Be_Open()
    {
        var all = new UntrustedCall([16, 18, 21]);

        var found = await MergeHost.ResolveVersion(all, [16, 18, 21], null);

        Assert.Null(found.Version);
        Assert.Equal(TrustQuestion.Text(), found.Problem);
    }

    [Fact]
    public async Task A_Version_That_Does_Not_Trust_Super_Tia_Is_Named_When_No_Project_Was_Found()
    {
        var some = new UntrustedCall([21]);

        var found = await MergeHost.ResolveVersion(some, [18, 21], null);

        Assert.Contains("No TIA Portal has a project open", found.Problem);
        Assert.Contains("TIA Portal V21 was not read: it does not trust Super Tia yet", found.Problem);
    }

    [Fact]
    public void The_Sentence_For_Every_Version_Names_No_Version()
    {
        Assert.DoesNotContain("V16", TrustQuestion.Text());
        Assert.Contains("Approve in TIA Portal", TrustQuestion.Text());
        Assert.True(TrustQuestion.IsRefusal("Error: " + TrustQuestion.Text(18), 18));
        Assert.False(TrustQuestion.IsRefusal("Error: " + TrustQuestion.Text(18), 21));
        Assert.False(TrustQuestion.IsRefusal("Error: The TIA Openness worker did not respond within 600 s.", 18));
    }

    [Fact]
    public void The_Answers_Of_The_Worker_Are_Read()
    {
        Assert.Equal(new[] { 16, 18, 21 }, MergeHost.Installed("{\"installedVersions\":[{\"majorVersion\":16,\"displayName\":\"V16\"},{\"majorVersion\":18},{\"majorVersion\":21}],\"preferredVersion\":21}", new StringWriter()));
        Assert.Empty(MergeHost.Installed("Error: none", new StringWriter()));
        Assert.Equal(new[] { @"D:\Proj\Test.ap18" }, MergeHost.OpenProjects("{\"project\":{\"projectPath\":\"D:\\\\Proj\\\\Test.ap18\"},\"projects\":[{\"projectPath\":\"D:\\\\Proj\\\\Test.ap18\"},{\"projectPath\":\"\"}],\"projectChoices\":[{\"projectPath\":\"d:\\\\proj\\\\Test.ap18\"}]}"));
        Assert.Empty(MergeHost.OpenProjects("Error: no worker"));
    }
}
