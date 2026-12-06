using SuperTia.McpServer.Tools;
using Xunit;

namespace SuperTia.Tests;

/// <summary>
/// TiaMerge's window searched for the project of TIA Portal when it opened. An agent that starts with merge_status
/// got the screen of a window that never opened, "No project is open in TIA Portal.", although TIA Portal had one:
/// the first call now plays the search when the screen says that nothing was searched yet.
/// </summary>
public class MergeToolSupportTests
{
    [Fact]
    public void The_Screen_Of_A_Window_That_Was_Not_Opened_Knows_No_Project()
    {
        const string unopened = """
            {"state":"Start","isBusy":false,"project":null,"projects":[],"projectOpen":false,"readRefusal":"No project is open in TIA Portal."}
            """;

        Assert.True(MergeToolSupport.KnowsNoProject(unopened));
    }

    [Fact]
    public void A_Screen_That_Knows_A_Project_Or_Is_Busy_Is_Left_As_It_Is()
    {
        Assert.False(MergeToolSupport.KnowsNoProject("""{"state":"Start","projectOpen":true}"""));
        Assert.False(MergeToolSupport.KnowsNoProject("""{"state":"Reading","isBusy":true,"projectOpen":false}"""));
        Assert.False(MergeToolSupport.KnowsNoProject("""{"state":"Review","projectOpen":true}"""));
    }

    [Fact]
    public void A_Search_That_Found_Projects_To_Choose_From_Is_Not_Made_Again()
    {
        // Searched: TIA Portal has projects open and the window waits for the person to pick one.
        const string choices = """{"state":"Start","projectOpen":false,"projects":[{"path":"D:\\x.ap18"}]}""";

        Assert.False(MergeToolSupport.KnowsNoProject(choices));
    }

    [Fact]
    public void What_Is_No_Screen_Is_Left_As_It_Is()
    {
        Assert.False(MergeToolSupport.KnowsNoProject("Error: TIA Portal V21 does not trust Super Tia yet."));
        Assert.False(MergeToolSupport.KnowsNoProject("{}"));
        Assert.False(MergeToolSupport.KnowsNoProject("[1,2]"));
        Assert.False(MergeToolSupport.KnowsNoProject("""{"state":"Start","projectOpen":"false"}"""));
    }
}
