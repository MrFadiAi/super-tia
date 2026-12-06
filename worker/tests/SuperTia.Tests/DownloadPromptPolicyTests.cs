using SuperTia.Openness.Openness;
using Xunit;

namespace SuperTia.Tests;

/// <summary>
/// The download-prompt answer table — these decisions run unattended against real CPUs, so
/// the answers are pinned. Table adapted from the MIT-licensed TIA_Portal_Openness_MCP
/// (bulaofen0036-coder), verified against the V21 Openness manual's "Download configurations".
/// </summary>
public class DownloadPromptPolicyTests
{
    private static readonly DownloadPromptOptions Defaults = new();

    [Theory]
    [InlineData("StopModules", "StopAll")]
    [InlineData("StartModules", "StartModule")]
    [InlineData("ConsistentBlocksDownload", "ConsistentDownload")]
    [InlineData("AlarmTextLibrariesDownload", "ConsistentDownload")]
    [InlineData("DifferentTargetConfiguration", "AcceptAll")]
    public void Default_Answers_Match_The_TIA_Dialog_Expectations(string typeName, string selection)
    {
        var decision = DownloadPromptPolicy.Decide(typeName, Defaults);
        Assert.Equal(selection, decision.Selection);
        Assert.True(decision.Answers);
    }

    [Fact]
    public void Stop_Before_Disabled_Answers_NoAction()
    {
        var decision = DownloadPromptPolicy.Decide("StopModules", new DownloadPromptOptions { StopBeforeDownload = false });
        Assert.Equal("NoAction", decision.Selection);
    }

    [Fact]
    public void KeepActualValues_Aborts_A_Reinitialization_Requiring_Download()
    {
        // Live lesson (2026-10-20): the old "NoAction" answer let the download proceed and
        // the user's DBs were reinitialized. keep=true must ABORT, not guess enum semantics.
        var decision = DownloadPromptPolicy.Decide("DataBlockReinitialization", Defaults);
        Assert.True(decision.AbortRequested);
        Assert.Null(decision.Selection);
        Assert.Contains("aborting", decision.Why);
    }

    [Fact]
    public void Reinitialize_Is_Explicit_OptIn()
    {
        var decision = DownloadPromptPolicy.Decide("DataBlockReinitialization", new DownloadPromptOptions { KeepActualValues = false });
        Assert.Equal("StopPlcAndReinitialize", decision.Selection);
    }

    [Fact]
    public void Active_Tests_Are_Not_Cancelled_By_Default_Someone_May_Be_Working()
    {
        var decision = DownloadPromptPolicy.Decide("ActiveTestCanBeAborted", Defaults);
        Assert.Equal("NoAction", decision.Selection);

        var optedIn = DownloadPromptPolicy.Decide("ActiveTestCanBeAborted", new DownloadPromptOptions { AbortActiveTests = true });
        Assert.Equal("AcceptAll", optedIn.Selection);
    }

    [Fact]
    public void User_Management_On_The_CPU_Is_Never_Overwritten()
    {
        var decision = DownloadPromptPolicy.Decide("UserManagementDownload", Defaults);
        Assert.Equal("KeepOnlineUserManagementData", decision.Selection);
    }

    [Fact]
    public void AllBlocks_Download_Left_Unanswered_When_ConsistentOnly()
    {
        var decision = DownloadPromptPolicy.Decide("AllBlocksDownload", Defaults);
        Assert.False(decision.Answers);

        var all = DownloadPromptPolicy.Decide("AllBlocksDownload", new DownloadPromptOptions { ConsistentBlocksOnly = false });
        Assert.Equal("DownloadAllBlocks", all.Selection);
    }

    [Fact]
    public void Unknown_Prompt_Is_Left_Unanswered_With_A_Reason()
    {
        var decision = DownloadPromptPolicy.Decide("SomeFuturePrompt", Defaults);
        Assert.False(decision.Answers);
        Assert.NotEmpty(decision.Why);
    }

    [Fact]
    public void CheckBeforeDownload_Is_The_One_Checkbox_And_Checks_True()
    {
        var decision = DownloadPromptPolicy.Decide("CheckBeforeDownload", Defaults);
        Assert.True(decision.Checked);
        Assert.Null(decision.Selection);
    }
}

public class DownloadRouteScoringTests
{
    [Fact]
    public void Adapter_In_The_CPU_Subnet_Outranks_Alien_Adapters()
    {
        var pc = new[] { "192.168.10.5", "10.3.4.5" };
        var cpu = new[] { "192.168.10.20" };
        Assert.Equal(2, DownloadRouteScoring.ScoreRoute(pc, cpu));
        Assert.Equal(0, DownloadRouteScoring.ScoreRoute(new[] { "172.16.0.1" }, cpu));
    }

    [Fact]
    public void Non_Ipv4_Never_Scores()
    {
        Assert.Equal(0, DownloadRouteScoring.ScoreRoute(new[] { "PLCSIM" }, new[] { "192.168.0.1" }));
    }
}
