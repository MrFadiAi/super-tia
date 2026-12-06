using SuperTia.Merge.Window;

namespace SuperTia.Merge.Tests;

/// <summary>
/// What the window says while TIA Portal gives no first result. On 1 December 2026 the user waited for the question
/// of TIA Portal that never came: TiaMerge was approved, so TIA Portal asked nothing; it was busy saving the project.
/// </summary>
public class WaitingHintTests
{
    [Fact]
    public void A_trusted_program_is_told_that_TIA_Portal_asks_nothing_and_that_it_is_busy()
    {
        var hint = Waiting.Hint(trusted: true);

        Assert.Contains("busy", hint);
        Assert.Contains("asks nothing", hint);
        // The user must not be sent to a question that does not come.
        Assert.DoesNotContain("Click Yes to all", hint);
    }

    [Fact]
    public void A_program_that_is_not_trusted_is_sent_to_the_question_of_TIA_Portal()
    {
        var hint = Waiting.Hint(trusted: false);

        Assert.Contains("Yes to all", hint);
        Assert.DoesNotContain("asks nothing", hint);
    }

    [Fact]
    public void When_it_cannot_be_told_both_are_named()
    {
        var hint = Waiting.Hint(trusted: null);

        Assert.Contains("Yes to all", hint);
        Assert.Contains("busy", hint);
    }

    [Fact]
    public void The_Hints_Name_Super_Tia_Not_The_Tool_The_Roll_Out_Came_From()
    {
        var all = Waiting.Hint(trusted: true) + Waiting.Hint(trusted: false) + Waiting.Hint(trusted: null);

        Assert.Contains("Super Tia", all);
        Assert.DoesNotContain("TiaMerge", all);
    }

    // ---- the PLC window ----------------------------------------------------------------------------------

    [Fact]
    public void While_a_reading_waits_for_its_first_result_the_window_says_after_15_seconds_why_TIA_Portal_is_slow()
    {
        using var rig = new WindowFlowTests.Rig(WindowFlowTests.AllTheSame);
        var flow = rig.Flow;
        flow.Search();
        flow.TrustedByPortal = true;
        string? atStart = null, after14Seconds = null, after16Seconds = null;
        rig.Engine.DuringRead = () =>
        {
            var started = flow.JobStarted!.Value;
            flow.Now = () => started;
            atStart = flow.WaitHint;
            flow.Now = () => started.AddSeconds(14);
            after14Seconds = flow.WaitHint;
            flow.Now = () => started.AddSeconds(16);
            after16Seconds = flow.WaitHint;
        };

        flow.Read();

        Assert.Equal("", atStart);
        Assert.Equal("", after14Seconds);
        Assert.Equal(Waiting.Hint(trusted: true), after16Seconds);
        Assert.Equal("", flow.WaitHint);
    }

    [Fact]
    public void A_program_that_is_not_trusted_keeps_the_hint_of_the_question_also_after_15_seconds()
    {
        using var rig = new WindowFlowTests.Rig(WindowFlowTests.AllTheSame);
        var flow = rig.Flow;
        flow.Search();
        flow.TrustedByPortal = false;
        string? after16Seconds = null;
        rig.Engine.DuringRead = () =>
        {
            var started = flow.JobStarted!.Value;
            flow.Now = () => started.AddSeconds(16);
            after16Seconds = flow.WaitHint;
        };

        flow.Read();

        Assert.Equal(Waiting.Hint(trusted: false), after16Seconds);
    }

    [Fact]
    public void It_is_unknown_until_the_window_looked_whether_TIA_Portal_trusts_this_program()
    {
        using var rig = new WindowFlowTests.Rig(WindowFlowTests.AllTheSame);
        using var hmi = new HmiFlowTests.Rig();

        Assert.Null(rig.Flow.TrustedByPortal);
        Assert.Null(hmi.Flow.TrustedByPortal);
    }

    // ---- the HMI window ----------------------------------------------------------------------------------

    [Fact]
    public void The_HMI_window_says_the_same_while_its_reading_waits()
    {
        using var rig = new HmiFlowTests.Rig();
        var flow = rig.Flow;
        flow.Search();
        flow.TrustedByPortal = true;
        string? after16Seconds = null;
        rig.Engine.DuringRead = () =>
        {
            var started = flow.JobStarted!.Value;
            flow.Now = () => started.AddSeconds(16);
            after16Seconds = flow.WaitHint;
        };

        flow.Read();

        Assert.Equal(Waiting.Hint(trusted: true), after16Seconds);
    }
}
