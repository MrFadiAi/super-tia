using SuperTia.Merge.Config;
using SuperTia.Merge.Window;

namespace SuperTia.Merge.Tests;

/// <summary>
/// Part 3 of the course of the window with a fake TIA Portal: objects that are always left out when copying
/// from a PLC ("Always leave this out from PLF-08A-PLC").
/// </summary>
public partial class WindowFlowTests
{
    private const string Ob1 = "HOOFDPROGRAMMA";

    /// <summary>
    /// A window whose settings file, loaded from a file, already says what is always left out from PLCs.
    /// The fake engine checks nothing and writes nothing: a test looks at the plan it was given.
    /// </summary>
    internal sealed class RuledRig : IDisposable
    {
        private readonly TempDir _settings = new();
        public Rig Rig { get; }
        public string StateDir { get; }
        public FakeEngine Engine => Rig.Engine;

        public RuledRig(Func<string, string> project, params (string Plc, string[] Objects)[] rules)
        {
            var file = Path.Combine(_settings.Path, "tiamerge.json");
            Config().Save(file);
            var config = TiaMergeConfig.Load(file);
            StateDir = config.ResolveStateDir();
            var settings = new WindowSettings();
            foreach (var (plc, objects) in rules) settings.AlwaysLeftOut[plc] = objects.ToList();
            if (!settings.Save(StateDir)) throw new InvalidOperationException("The settings of the test could not be written to " + StateDir);
            Rig = new Rig(config, project);
        }

        public void Dispose()
        {
            Rig.Dispose();
            _settings.Dispose();
        }
    }

    [Fact]
    public void A_rule_leaves_the_object_out_of_the_review_and_of_the_plan_of_the_copy()
    {
        using var rig = new RuledRig(WithChange, ("PLF-01A-PLC", new[] { Ob1 }));
        var flow = ToReview(rig.Rig);

        // Ticked off by itself, and the window can say why.
        Assert.False(flow.IsTicked(Ob1));
        Assert.True(flow.IsAlwaysLeftOut(Ob1));
        Assert.Equal(new[] { Ob1 }, flow.LeftOutByRule);
        Assert.Equal(new[] { Heartbeat, "DB_SETTINGS", "START", "STOP", "MAX_HOOGTE", "MIN_HOOGTE", "FC_MYC" }, flow.TickedObjects);
        Assert.DoesNotContain(flow.Overview!.Plan.Targets.SelectMany(t => t.Operations), o => o.Name == Ob1);

        flow.SetValueChecked(true);
        Assert.True(flow.ConfirmCopy(), flow.CopyRefusal + " / " + flow.Error);

        // The plan the engine got: the object is in no target, the rest is, and the plan names it as left out.
        var plan = Assert.Single(rig.Engine.Copied);
        Assert.Equal(new[] { "PLF-02A-PLC", "PLF-02B-PLC" }, plan.TargetPlcs);
        Assert.DoesNotContain(plan.Targets.SelectMany(t => t.Operations), o => o.Name == Ob1);
        Assert.Contains(plan.Targets.SelectMany(t => t.Operations), o => o.Name == Heartbeat);
        Assert.Contains(plan.Targets.SelectMany(t => t.NotInScope), n => n == Ob1);
    }

    [Fact]
    public void A_rule_for_another_plc_does_nothing()
    {
        // The rules are for 08A and for a PLC that is not read; he copies from 01A.
        using var rig = new RuledRig(WithChange, ("PLF-08A-PLC", new[] { Ob1, "FC_MYC" }), ("PLF-99Z-PLC", new[] { "DB_SETTINGS" }));
        var flow = ToReview(rig.Rig);

        Assert.True(flow.IsTicked(Ob1));
        Assert.True(flow.IsTicked("DB_SETTINGS"));
        Assert.False(flow.IsAlwaysLeftOut(Ob1));
        Assert.Empty(flow.LeftOutByRule);
        // 08A is a target: FC_MYC goes to it when he ticks it, whatever the rule for 08A says.
        flow.ToggleTarget("PLF-08A-PLC", true);
        Assert.Contains(flow.Overview!.Plan.Targets.Single(t => t.Plc == "PLF-08A-PLC").Operations, o => o.Name == "FC_MYC");

        // Copying from 08A itself: its own rule holds there.
        flow.Back();
        flow.Pick("PLF-08A-PLC");
        flow.Next();
        Assert.Equal("PLF-08A-PLC", flow.Source!.Plc);
        // FC_MYC would not be ticked without a rule either, HOOFDPROGRAMMA would: both are named, in the order of the
        // list, so the rule of 08A counts.
        Assert.Equal(new[] { "FC_MYC", Ob1 }, flow.LeftOutByRule);
        Assert.True(flow.IsAlwaysLeftOut("FC_MYC"));
    }

    [Fact]
    public void A_rule_for_an_object_the_plc_does_not_have_does_no_harm()
    {
        using var rig = new RuledRig(WithChange, ("PLF-01A-PLC", new[] { "FC_GHOST" }));
        var flow = ToReview(rig.Rig);

        Assert.Equal(new[] { Heartbeat, Ob1, "DB_SETTINGS", "START", "STOP", "MAX_HOOGTE", "MIN_HOOGTE", "FC_MYC" }, flow.TickedObjects);
        Assert.Empty(flow.LeftOutByRule);
        // A rule counts for the objects of the list only.
        Assert.False(flow.IsAlwaysLeftOut("FC_GHOST"));
    }

    [Fact]
    public void A_rule_counts_whatever_the_letter_case_and_the_plan_names_the_object_as_the_list_does()
    {
        // The file was edited by hand: the PLC and its objects in another letter case than TIA Portal spells them.
        using var rig = new RuledRig(WithChange, ("plf-01a-plc", new[] { "hoofdprogramma", "DB_settings" }));
        var flow = ToReview(rig.Rig);

        // The list keeps its own spelling: that is what the window shows.
        Assert.Equal(new[] { Ob1, "DB_SETTINGS" }, flow.LeftOutByRule);
        Assert.False(flow.IsTicked(Ob1));
        Assert.False(flow.IsTicked("DB_SETTINGS"));

        // And what goes into the plan.
        flow.SetValueChecked(true);
        Assert.True(flow.ConfirmCopy(), flow.CopyRefusal + " / " + flow.Error);
        var plan = Assert.Single(rig.Engine.Copied);
        Assert.DoesNotContain(plan.Only, n => n == Ob1);
        Assert.Contains(plan.Targets.SelectMany(t => t.NotInScope), n => n == Ob1);
    }

    [Fact]
    public void The_rules_follow_the_plc_with_the_change_also_when_the_plc_of_before_had_rules()
    {
        // Each PLC has a rule of its own, for an object the other PLC has too.
        using var rig = new RuledRig(WithChange, ("PLF-01A-PLC", new[] { Ob1 }), ("PLF-08A-PLC", new[] { "DB_SETTINGS" }));
        var flow = ToReview(rig.Rig);
        Assert.Equal(new[] { Ob1 }, flow.LeftOutByRule);

        flow.Back();
        flow.Pick("PLF-08A-PLC");
        flow.Next();

        // Nothing of the rule of 01A is left: only the rule of 08A counts now.
        Assert.False(flow.IsAlwaysLeftOut(Ob1));
        Assert.True(flow.IsTicked(Ob1));
        Assert.Equal(new[] { "DB_SETTINGS" }, flow.LeftOutByRule);
    }

    [Fact]
    public void A_tick_he_gives_a_ruled_out_object_counts_for_that_copy_only()
    {
        using var rig = new RuledRig(WithChange, ("PLF-01A-PLC", new[] { Ob1 }));
        var flow = ToReview(rig.Rig);

        flow.ToggleObject(Ob1, true);
        Assert.Equal(new[] { Heartbeat, Ob1, "DB_SETTINGS", "START", "STOP", "MAX_HOOGTE", "MIN_HOOGTE", "FC_MYC" }, flow.TickedObjects);
        Assert.Empty(flow.LeftOutByRule);
        Assert.True(flow.IsAlwaysLeftOut(Ob1));

        // Back and Next again: the rule holds.
        flow.Back();
        flow.Next();
        Assert.False(flow.IsTicked(Ob1));

        // Read again makes the screen new too.
        flow.ToggleObject(Ob1, true);
        flow.ReadAgain();
        Assert.Equal(WindowState.Review, flow.State);
        Assert.False(flow.IsTicked(Ob1));

        // And after a copy in which he ticked it.
        flow.ToggleObject(Ob1, true);
        flow.SetValueChecked(true);
        Assert.True(flow.ConfirmCopy(), flow.CopyRefusal + " / " + flow.Error);
        Assert.Contains(rig.Engine.Copied.Single().Targets.SelectMany(t => t.Operations), o => o.Name == Ob1);
        Assert.Equal(new[] { Ob1 }, WindowSettings.Load(rig.StateDir).LeftOutFrom("PLF-01A-PLC"));
        flow.NewCopy();
        flow.Read();
        flow.Next();
        Assert.False(flow.IsTicked(Ob1));
    }

    [Fact]
    public void Always_leave_this_out_keeps_the_rule_for_the_next_time()
    {
        using var rig = new Rig(WithChange);
        var flow = ToReview(rig);

        flow.AlwaysLeaveOut(Ob1);
        // Twice changes nothing: one rule, not two.
        flow.AlwaysLeaveOut(Ob1);

        Assert.Equal("", flow.Error);
        Assert.False(flow.IsTicked(Ob1));
        Assert.Equal(new[] { Ob1 }, flow.LeftOutByRule);
        Assert.Equal(new[] { Ob1 }, WindowSettings.Load(rig.StateDir).LeftOutFrom("PLF-01A-PLC"));
        // The plan on the screen has no operation for it any more.
        Assert.DoesNotContain(flow.Overview!.Plan.Targets.SelectMany(t => t.Operations), o => o.Name == Ob1);

        // The window is started again with the same state folder.
        var again = new WindowFlow(rig.Engine, Config(), rig.StateDir, () => "20261126-100009");
        again.Pause = () => { };
        again.Search();
        again.Read();
        again.Next();

        Assert.Equal(WindowState.Review, again.State);
        Assert.False(again.IsTicked(Ob1));
        Assert.True(again.IsAlwaysLeftOut(Ob1));
    }

    [Fact]
    public void When_the_settings_file_cannot_be_written_the_rule_counts_for_that_run()
    {
        using var rig = new Rig(WithChange);
        var logged = new List<string>();
        var flow = new WindowFlow(rig.Engine, Config(), rig.StateDir, () => PlanId, logged.Add);
        flow.Pause = () => { };
        flow.Search();
        flow.Read();
        // A folder where the settings file must come: nothing can be saved there.
        Directory.CreateDirectory(Path.Combine(rig.StateDir, WindowSettings.FileName));
        flow.Next();

        flow.AlwaysLeaveOut(Ob1);

        Assert.Equal("", flow.Error);
        Assert.False(flow.IsTicked(Ob1));
        // The log names the change, so that he can see what counts for this run only.
        Assert.Equal("the rule to leave " + Ob1 + " out from PLF-01A-PLC could not be saved: it counts for this run only", Assert.Single(logged.Where(line => line.Contains("could not be saved"))));
        Assert.True(flow.IsAlwaysLeftOut(Ob1));
        // It lasts for the run: Back and Next again the object is still ticked off.
        flow.Back();
        flow.Next();
        Assert.False(flow.IsTicked(Ob1));
        Assert.True(flow.IsAlwaysLeftOut(Ob1));
    }

    [Fact]
    public void A_dropped_rule_that_cannot_be_saved_is_gone_for_that_run_and_comes_back_at_the_next_start()
    {
        using var rig = new RuledRig(WithChange, ("PLF-01A-PLC", new[] { Ob1 }));
        var logged = new List<string>();
        var flow = new WindowFlow(rig.Engine, Config(), rig.StateDir, () => PlanId, logged.Add);
        flow.Pause = () => { };
        flow.Search();
        flow.Read();
        // The settings file cannot be written: a folder lies where it must come. The file with the rule made place for it.
        var file = Path.Combine(rig.StateDir, WindowSettings.FileName);
        var before = File.ReadAllText(file);
        File.Delete(file);
        Directory.CreateDirectory(file);
        flow.Next();

        flow.CopyAgainFromNowOn(Ob1);

        // Gone for this run, and the log says which change that is.
        Assert.Equal("", flow.Error);
        Assert.True(flow.IsTicked(Ob1));
        Assert.Equal("that " + Ob1 + " is copied again from PLF-01A-PLC could not be saved: it counts for this run only", Assert.Single(logged.Where(line => line.Contains("could not be saved"))));
        flow.Back();
        flow.Next();
        Assert.True(flow.IsTicked(Ob1));

        // The window is started again after the file can be written once more: the rule is back.
        Directory.Delete(file);
        File.WriteAllText(file, before);
        var again = new WindowFlow(rig.Engine, Config(), rig.StateDir, () => "20261126-100010");
        again.Pause = () => { };
        again.Search();
        again.Read();
        again.Next();
        Assert.False(again.IsTicked(Ob1));
    }

    [Fact]
    public void Copy_it_again_from_now_on_removes_the_rule_and_ticks_the_object_again()
    {
        using var rig = new RuledRig(WithChange, ("PLF-01A-PLC", new[] { Ob1, "DB_SETTINGS" }));
        var flow = ToReview(rig.Rig);

        flow.CopyAgainFromNowOn(Ob1);

        Assert.Equal("", flow.Error);
        Assert.False(flow.IsAlwaysLeftOut(Ob1));
        Assert.True(flow.IsTicked(Ob1));
        // And the plan on the screen has it again.
        Assert.Contains(flow.Overview!.Plan.Targets.SelectMany(t => t.Operations), o => o.Name == Ob1);
        Assert.Equal(new[] { "DB_SETTINGS" }, flow.LeftOutByRule);
        Assert.Equal(new[] { "DB_SETTINGS" }, WindowSettings.Load(rig.StateDir).LeftOutFrom("PLF-01A-PLC"));

        // The last rule of the PLC gone: the PLC is no longer in the file, and nothing is left out by a rule.
        flow.CopyAgainFromNowOn("DB_SETTINGS");
        Assert.Empty(WindowSettings.Load(rig.StateDir).AlwaysLeftOut);
        Assert.Empty(flow.LeftOutByRule);
        Assert.True(flow.IsTicked("DB_SETTINGS"));
    }

    [Fact]
    public void A_rule_for_one_plc_leaves_the_rules_of_other_plcs_in_the_file()
    {
        // Rules for the PLC with the change, for a target, and for a PLC that is not read.
        using var rig = new RuledRig(WithChange, ("PLF-01A-PLC", new[] { Ob1 }), ("PLF-08A-PLC", new[] { "DB_SETTINGS" }), ("PLF-99Z-PLC", new[] { "FC_GHOST" }));
        var flow = ToReview(rig.Rig);

        flow.AlwaysLeaveOut("FC_MYC");
        var made = WindowSettings.Load(rig.StateDir);
        Assert.Equal(new[] { Ob1, "FC_MYC" }, made.LeftOutFrom("PLF-01A-PLC"));
        Assert.Equal(new[] { "DB_SETTINGS" }, made.LeftOutFrom("PLF-08A-PLC"));
        Assert.Equal(new[] { "FC_GHOST" }, made.LeftOutFrom("PLF-99Z-PLC"));

        flow.CopyAgainFromNowOn(Ob1);
        var dropped = WindowSettings.Load(rig.StateDir);
        Assert.Equal(new[] { "FC_MYC" }, dropped.LeftOutFrom("PLF-01A-PLC"));
        Assert.Equal(new[] { "DB_SETTINGS" }, dropped.LeftOutFrom("PLF-08A-PLC"));
        Assert.Equal(new[] { "FC_GHOST" }, dropped.LeftOutFrom("PLF-99Z-PLC"));
    }

    [Fact]
    public void Copy_it_again_from_now_on_leaves_the_reasons_of_the_window_to_tick_off_untouched()
    {
        // HOOFDPROGRAMMA is on three PLCs because somebody made the change by hand there: the window does
        // not tick it by itself, with a rule or without.
        using var rig = new RuledRig(Staged, ("PLF-01A-PLC", new[] { Ob1 }));
        var flow = ToReview(rig.Rig);

        flow.CopyAgainFromNowOn(Ob1);

        Assert.False(flow.IsAlwaysLeftOut(Ob1));
        Assert.False(flow.IsTicked(Ob1));
        Assert.Contains(Ob1, flow.MinorityObjects);
    }

    [Fact]
    public void Always_leave_this_out_is_only_for_an_object_of_the_list()
    {
        using var rig = new Rig(WithChange);
        var flow = ToReview(rig);

        flow.AlwaysLeaveOut("FC_GHOST");
        // A protected object is never in the list, so it cannot get a rule either.
        flow.AlwaysLeaveOut("DB_LIJN");

        Assert.Equal("", flow.Error);
        Assert.False(flow.IsAlwaysLeftOut("FC_GHOST"));
        Assert.False(flow.IsAlwaysLeftOut("DB_LIJN"));
        Assert.Empty(WindowSettings.Load(rig.StateDir).AlwaysLeftOut);
    }

    [Fact]
    public void The_question_before_the_copy_names_what_a_rule_leaves_out()
    {
        // Three objects: the list reads "a, b and c", like every list of the window.
        using var rig = new RuledRig(WithChange, ("PLF-01A-PLC", new[] { Ob1, "FC_MYC", "DB_SETTINGS" }));
        var flow = ToReview(rig.Rig);
        flow.SetValueChecked(true);

        Assert.Contains("Always left out from PLF-01A-PLC: HOOFDPROGRAMMA, DB_SETTINGS and FC_MYC.", flow.CopyConfirmation().Text);

        // Ticked for this copy: the line is gone.
        flow.ToggleObject(Ob1, true);
        flow.ToggleObject("FC_MYC", true);
        flow.ToggleObject("DB_SETTINGS", true);
        Assert.DoesNotContain("Always left out", flow.CopyConfirmation().Text);
    }

    [Fact]
    public void The_question_before_the_copy_names_what_a_rule_leaves_out_after_the_plcs_that_are_not_ticked()
    {
        // FC_MYC is still copied, so 08A and 08B keep their own version and are not ticked.
        using var rig = new RuledRig(WithChange, ("PLF-01A-PLC", new[] { Ob1 }));
        var flow = ToReview(rig.Rig);
        flow.SetValueChecked(true);

        Assert.Contains("are not ticked and get nothing: PLF-08A-PLC and PLF-08B-PLC.\nAlways left out from PLF-01A-PLC: HOOFDPROGRAMMA.",
            flow.CopyConfirmation().Text);
    }

    [Fact]
    public void The_question_before_the_copy_says_nothing_about_rules_when_there_are_none()
    {
        using var rig = new Rig(WithChange);
        var flow = ToReview(rig);
        // An object he unticked by hand is left out of this copy only: the question does not call it "always".
        flow.ToggleObject(Ob1, false);
        flow.SetValueChecked(true);

        Assert.DoesNotContain("Always left out", flow.CopyConfirmation().Text);
    }

    [Fact]
    public void An_object_that_a_copied_object_needs_cannot_be_left_out_by_a_rule()
    {
        using var rig = new RuledRig(CallerAndTimer, ("PLF-01A-PLC", new[] { "FB_TIM" }));
        var flow = ToReview(rig.Rig);

        // As when he unticks it by hand: the window says what is missing and keeps Copy off.
        Assert.False(flow.IsTicked("FB_TIM"));
        Assert.Equal("Solve the problems above first.", flow.CopyRefusal);
        Assert.Equal("FC_CALLER uses FB_TIM, which is not copied.", Assert.Single(flow.Overview!.MissingDependencies));
        Assert.False(flow.ConfirmCopy());
        Assert.Empty(rig.Engine.Copied);

        // He ticks what is needed for this copy: then it goes, and the rule stays.
        flow.ToggleObject("FB_TIM", true);
        Assert.True(flow.CanCopy, flow.CopyRefusal);
        Assert.True(flow.ConfirmCopy(), flow.CopyRefusal + " / " + flow.Error);
        Assert.Contains(rig.Engine.Copied.Single().Targets.SelectMany(t => t.Operations), o => o.Name == "FB_TIM");
        Assert.Equal(new[] { "FB_TIM" }, WindowSettings.Load(rig.StateDir).LeftOutFrom("PLF-01A-PLC"));
    }

    [Fact]
    public void While_a_short_job_runs_on_what_will_change_the_copy_button_is_switched_off()
    {
        using var rig = new Rig(WithChange);
        var flow = ToReview(rig);
        flow.SetValueChecked(true);
        Assert.True(flow.CanCopy);
        // What the window reads each time the flow says that something changed: at the start and at the end of the job.
        var read = new List<string?>();
        flow.Changed += () => read.Add(flow.CopyRefusal);

        // The job is the rule action itself.
        flow.AlwaysLeaveOut("FC_MYC");

        Assert.Equal("One moment ...", read.First());
        Assert.Null(read.Last());
    }

    [Fact]
    public void The_other_savers_of_the_plc_window_keep_what_they_do_not_change()
    {
        // The window is started with a rule, in its settings file.
        using var rig = new RuledRig(WithChange, ("PLF-08A-PLC", new[] { "FC_MYC" }));

        // Each saver is read back at once: a saver after it would write the rest again from memory and hide the loss.
        rig.Rig.Flow.SetCopyKind(WindowSettings.CopyKinds.Hmi);
        var afterSwitch = WindowSettings.Load(rig.StateDir);
        Assert.Equal(WindowSettings.CopyKinds.Hmi, afterSwitch.CopyKind);
        Assert.Equal(new[] { "FC_MYC" }, afterSwitch.LeftOutFrom("PLF-08A-PLC"));

        rig.Rig.Flow.TickFamily("platform", false);
        var afterTick = WindowSettings.Load(rig.StateDir);
        Assert.False(afterTick.IsTicked("platform"));
        Assert.Equal(WindowSettings.CopyKinds.Hmi, afterTick.CopyKind);
        Assert.Equal(new[] { "FC_MYC" }, afterTick.LeftOutFrom("PLF-08A-PLC"));

        rig.Rig.Flow.SetCopyKind(WindowSettings.CopyKinds.Plcs);
        var after = WindowSettings.Load(rig.StateDir);
        Assert.Equal(WindowSettings.CopyKinds.Plcs, after.CopyKind);
        Assert.False(after.IsTicked("platform"));
        Assert.Equal(new[] { "FC_MYC" }, after.LeftOutFrom("PLF-08A-PLC"));
    }
}
