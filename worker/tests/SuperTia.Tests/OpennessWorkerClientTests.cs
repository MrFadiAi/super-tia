using System;
using System.IO;
using SuperTia.Contracts;
using SuperTia.McpServer.Trust;
using SuperTia.McpServer.Worker;
using Xunit;

namespace SuperTia.Tests;

/// <summary>
/// Unit tests for the persistent-worker client's PURE, version-routing logic. OpennessWorkerClient
/// is link-compiled into this assembly (it is Siemens-free), so its internal helpers are testable.
/// These cover the highest-risk untested path: mapping a TIA version to the correct worker exe
/// (a wrong mapping = e.g. a V16 call crashing the V21 worker) and resolving the requested version.
/// </summary>
public class OpennessWorkerClientTests
{
    // -------------------------------------------------- WorkerIdentityForVersion

    [Theory]
    [InlineData(null, "SuperTia.Worker.exe", "v21")]      // auto-detect
    [InlineData(21, "SuperTia.Worker.exe", "v21")]         // V21+ -> V21 assembly
    [InlineData(22, "SuperTia.Worker.exe", "v21")]         // future V22 -> V21 assembly
    [InlineData(16, "SuperTia.Worker.exe", "v16")]         // V16 -> V16 assembly
    [InlineData(17, "SuperTia.Worker.exe", "v18")]         // V17 -> V18 assembly
    [InlineData(18, "SuperTia.Worker.exe", "v18")]         // V18 -> V18 assembly
    [InlineData(19, "SuperTia.Worker.exe", "v18")]         // V19 -> V18 assembly
    [InlineData(20, "SuperTia.Worker.exe", "v18")]         // V20 -> V18 assembly
    public void WorkerIdentityForVersion_Maps_Version_Correctly(int? version, string expectedExe, string expectedDir)
    {
        var (exe, dir) = OpennessWorkerClient.WorkerIdentityForVersion(version);
        Assert.Equal(expectedExe, exe);
        Assert.Equal(expectedDir, dir);
    }

    // -------------------------------------------------- ResolveTiaVersion

    [Fact]
    public void ResolveTiaVersion_Explicit_Request_Wins()
    {
        Assert.Equal(21, OpennessWorkerClient.ResolveTiaVersion(21));
        Assert.Equal(16, OpennessWorkerClient.ResolveTiaVersion(16));
    }

    [Fact]
    public void ResolveTiaVersion_Reads_Version_File_When_Not_Requested()
    {
        var path = Path.Combine(Path.GetTempPath(), "tia-ver-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(path, "  18  "); // trim + parse
        var prev = Environment.GetEnvironmentVariable("TIA_VERSION_FILE");
        try
        {
            Environment.SetEnvironmentVariable("TIA_VERSION_FILE", path);
            Assert.Equal(18, OpennessWorkerClient.ResolveTiaVersion(null));
        }
        finally
        {
            Environment.SetEnvironmentVariable("TIA_VERSION_FILE", prev);
            File.Delete(path);
        }
    }

    [Fact]
    public void ResolveTiaVersion_Missing_File_Falls_Back_To_Auto()
    {
        var prev = Environment.GetEnvironmentVariable("TIA_VERSION_FILE");
        try
        {
            Environment.SetEnvironmentVariable("TIA_VERSION_FILE", Path.Combine(Path.GetTempPath(), "does-not-exist-" + Guid.NewGuid().ToString("N")));
            Assert.Equal(0, OpennessWorkerClient.ResolveTiaVersion(null)); // 0 = auto-detect
        }
        finally
        {
            Environment.SetEnvironmentVariable("TIA_VERSION_FILE", prev);
        }
    }

    [Fact]
    public void ResolveTiaVersion_No_Env_Var_Falls_Back_To_Auto()
    {
        var prev = Environment.GetEnvironmentVariable("TIA_VERSION_FILE");
        try
        {
            Environment.SetEnvironmentVariable("TIA_VERSION_FILE", null);
            Assert.Equal(0, OpennessWorkerClient.ResolveTiaVersion(null));
        }
        finally
        {
            Environment.SetEnvironmentVariable("TIA_VERSION_FILE", prev);
        }
    }

    [Fact]
    public void ResolveTiaVersion_Unparseable_File_Falls_Back_To_Auto()
    {
        var path = Path.Combine(Path.GetTempPath(), "tia-ver-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(path, "V21"); // not a bare integer
        var prev = Environment.GetEnvironmentVariable("TIA_VERSION_FILE");
        try
        {
            Environment.SetEnvironmentVariable("TIA_VERSION_FILE", path);
            Assert.Equal(0, OpennessWorkerClient.ResolveTiaVersion(null));
        }
        finally
        {
            Environment.SetEnvironmentVariable("TIA_VERSION_FILE", prev);
            File.Delete(path);
        }
    }

    // -------------------------------------------------- EvaluateStatus (worker_status tool)

    private static IReadOnlyList<(bool HasWorker, bool IsDead, bool HasExited, int TiaVersion)> Workers(
        params (int Version, bool Dead, bool Exited)[] entries) =>
        entries.Select(entry => (true, entry.Dead, entry.Exited, entry.Version)).ToList();

    [Fact]
    public void EvaluateStatus_NoWorker_Is_NotAlive_NotStarted()
    {
        var s = OpennessWorkerClient.EvaluateStatus(Workers());
        Assert.False(s.IsAlive);
        Assert.False(s.EverStarted);
        Assert.Equal(0, s.TiaVersion);
    }

    [Fact]
    public void EvaluateStatus_LiveWorker_Reports_Version()
    {
        var s = OpennessWorkerClient.EvaluateStatus(Workers((21, false, false)));
        Assert.True(s.IsAlive);
        Assert.True(s.EverStarted);
        Assert.Equal(21, s.TiaVersion);
    }

    [Fact]
    public void EvaluateStatus_TwoLiveWorkers_Reports_NoSingleVersion()
    {
        var s = OpennessWorkerClient.EvaluateStatus(Workers((21, false, false), (18, false, false)));
        Assert.True(s.IsAlive);
        Assert.True(s.EverStarted);
        Assert.Equal(0, s.TiaVersion); // several alive: the tool leaves the version out
    }

    [Theory]
    [InlineData(true, false)]  // flagged dead
    [InlineData(false, true)]  // process exited
    public void EvaluateStatus_Dead_Or_Exited_Is_NotAlive_But_Started(bool isDead, bool hasExited)
    {
        var s = OpennessWorkerClient.EvaluateStatus(Workers((18, isDead, hasExited)));
        Assert.False(s.IsAlive);
        Assert.True(s.EverStarted); // it was started even if it has since stopped
        Assert.Equal(0, s.TiaVersion); // version not reported when not alive
    }

    [Fact]
    public void GetStatus_With_No_Worker_Started_Reports_NotAlive()
    {
        // The instance method the worker_status MCP tool calls (no TIA interaction).
        var client = new OpennessWorkerClient(new ProjectSessionBinding(null));
        var s = client.GetStatus();
        Assert.False(s.IsAlive);
        Assert.False(s.EverStarted);
    }

    // -------------------------------------------------- TrustRefusal

    // A TIA Portal that does not trust the worker asks before it connects and waits for the answer, for minutes
    // when nobody looks. A call that connects answers at once with what to do; before, it hung until the app
    // gave up asking its server (a minute) and the person saw "Timed out waiting for the server to respond".
    [Theory]
    [InlineData("list_blocks")]
    [InlineData("scan_project")]
    [InlineData("merge")]
    [InlineData("download_plcs")]
    public void A_Version_That_Would_Ask_Answers_At_Once_With_What_To_Do(string method)
    {
        var refusal = OpennessWorkerClient.TrustRefusal(method, askTrust: false, TrustState.Asks, 21);

        Assert.NotNull(refusal);
        Assert.Contains("TIA Portal V21 does not trust Super Tia yet", refusal);
        Assert.Contains("Approve in TIA Portal", refusal);
        Assert.Contains("Yes to all", refusal);
    }

    [Fact]
    public void A_Trusted_Version_A_Call_That_Asked_Unknown_Trust_And_The_Version_Listing_Connect()
    {
        Assert.Null(OpennessWorkerClient.TrustRefusal("list_blocks", askTrust: false, TrustState.Trusted, 21));
        Assert.Null(OpennessWorkerClient.TrustRefusal("list_blocks", askTrust: false, TrustState.NotInstalled, 21));
        Assert.Null(OpennessWorkerClient.TrustRefusal("list_blocks", askTrust: false, null, 21)); // the list could not be read
        Assert.Null(OpennessWorkerClient.TrustRefusal("scan_project", askTrust: true, TrustState.Asks, 21));
        Assert.Null(OpennessWorkerClient.TrustRefusal("get_tia_version", askTrust: false, TrustState.Asks, 21));
    }

    [Fact]
    public void The_Question_Is_Waited_For_Only_As_Long_As_The_App_Listens()
    {
        Assert.InRange(TrustQuestion.Wait, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(55));
        Assert.StartsWith("TIA Portal V18 does not trust Super Tia yet", TrustQuestion.Text(18));
    }
}
