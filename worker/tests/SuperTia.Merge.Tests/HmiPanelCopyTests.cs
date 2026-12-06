using SuperTia.Merge.Hmi;

namespace SuperTia.Merge.Tests;

/// <summary>
/// What the copy and the undo do on one panel, with a panel that behaves like TIA Portal: it holds its tags by
/// name and can be told where TIA Portal refuses a tag or stops answering. The plan changes TAG_B on the target
/// (another cycle) and makes T_INTERNAL there, in that order.
/// </summary>
public class HmiPanelCopyTests
{
    private const string Source = "PLF-01A-HMI_MTP700";
    private const string Target = "PLF-03B-HMI_MTP700";
    private const string PlanId = "20261127-100000";

    /// <summary>A panel as TIA Portal is one: tags by name, and places where it refuses or stops answering.</summary>
    internal sealed class FakePanel : IHmiPanel
    {
        internal readonly Dictionary<string, HmiTagInfo> Tags = new(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string, string> TablesOf = new(StringComparer.OrdinalIgnoreCase);
        internal readonly HashSet<string> Tables = new(StringComparer.OrdinalIgnoreCase) { "Default tag table" };

        /// <summary>Tags whose PLC tag TIA Portal refuses, with what it says.</summary>
        internal readonly Dictionary<string, string> Refuses = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Tags on which TIA Portal stops answering for good.</summary>
        internal readonly HashSet<string> DiesOn = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Tags TIA Portal does not let go (a screen of the panel uses the tag).</summary>
        internal readonly HashSet<string> RefusesToDelete = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Tags TIA Portal refuses to change on the way back, after the copy wrote them.</summary>
        internal readonly HashSet<string> RefusesToChangeAgain = new(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, int> _changes = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Tag tables TIA Portal does not remove.</summary>
        internal readonly HashSet<string> RefusesToRemoveTable = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>A tag TIA Portal refuses to make at all.</summary>
        internal string? RefusesToMake;

        /// <summary>Properties the panel does not set although it says nothing (for the read-back).</summary>
        internal readonly HashSet<string> Leaves = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Every call in order.</summary>
        internal readonly List<string> Calls = new();

        internal bool Dead;

        internal static FakePanel With(IEnumerable<HmiTagInfo> tags)
        {
            var panel = new FakePanel();
            foreach (var tag in tags) panel.Tags[tag.Name] = tag.Clone();
            return panel;
        }

        public bool HasTagTable(string name)
        {
            Guard();
            return Tables.Contains(name);
        }

        public bool TagTableIsEmpty(string name)
        {
            Guard();
            return !TablesOf.Values.Contains(name, StringComparer.OrdinalIgnoreCase);
        }

        public void CreateTagTable(string name)
        {
            Guard();
            Tables.Add(name);
            Calls.Add("table " + name);
        }

        public void DeleteTagTable(string name)
        {
            Guard();
            if (RefusesToRemoveTable.Contains(name)) throw new HmiPanelException("Error when calling method 'Delete' of type 'HmiTagTable'.\n\nThe table cannot be removed now.");
            Tables.Remove(name);
            Calls.Add("-table " + name);
        }

        public HmiTagInfo? FindTag(string name)
        {
            Guard();
            return Tags.TryGetValue(name, out var tag) ? tag.Clone() : null;
        }

        public void CreateTag(string name, string table)
        {
            Guard();
            if (RefusesToMake == name) throw new HmiPanelException("Error when calling method 'Create' of type 'HmiTagComposition'.\n\nThe name is not allowed.");
            // As V18: a new tag is an internal Int tag in its table.
            Tags[name] = new HmiTagInfo
            {
                Name = name, Table = table, DataType = "Int", AccessMode = "SymbolicAccess", Connection = HmiTagInfo.Internal, PlcTag = "",
                Scope = "System", AcquisitionMode = "CyclicOnUse", AcquisitionCycle = "T100ms", MaxLength = "2", TagType = "Simple"
            };
            TablesOf[name] = table;
            Calls.Add("make " + name);
        }

        public void MakeLike(string name, HmiTagInfo wanted)
        {
            Guard();
            Calls.Add("like " + name);
            if (DiesOn.Contains(name))
            {
                Dead = true;
                throw new HmiPanelException("TIA Portal stopped answering.", portalGone: true);
            }
            // As V18: the connection first, then the access mode, then the PLC tag, which it may refuse.
            var tag = Tags[name];
            tag.Connection = wanted.Connection;
            if (!wanted.IsInternal) tag.AccessMode = wanted.AccessMode;
            if (Refuses.TryGetValue(name, out var said)) throw new HmiPanelException("Error when calling method 'set_PlcTag' of type 'HmiTag'.\n\n" + said);
            // The first change is the copy's own; the second is on the way back.
            _changes[name] = _changes.GetValueOrDefault(name) + 1;
            if (RefusesToChangeAgain.Contains(name) && _changes[name] > 1)
                throw new HmiPanelException("Error when calling method 'set_AcquisitionCycle' of type 'HmiTag'.\n\nThe tag cannot be changed now.");
            foreach (var property in HmiTagProperties.Compared(wanted))
                if (!Leaves.Contains(property)) tag.Set(property, wanted.Get(property));
            // An address is set when there is one. An empty address does not go: as V18 when it refuses one.
            if (wanted.Address.Length > 0) tag.Address = wanted.Address;
            tag.Comment.Clear();
            foreach (var pair in wanted.Comment) tag.Comment[pair.Key] = pair.Value;
        }

        public bool HasTag(string name)
        {
            Guard();
            return Tags.ContainsKey(name);
        }

        public void DeleteTag(string name)
        {
            Guard();
            if (RefusesToDelete.Contains(name)) throw new HmiPanelException("Error when calling method 'Delete' of type 'HmiTag'.\n\nThe tag is used by a screen of the panel.");
            Tags.Remove(name);
            TablesOf.Remove(name);
            Calls.Add("delete " + name);
        }

        private void Guard()
        {
            if (Dead) throw new HmiPanelException("Access to a disposed object of type 'HmiSoftware' is not possible.", portalGone: true);
        }
    }

    /// <summary>A journal store whose saves fail from the nth one on.</summary>
    private sealed class BadStore : IHmiJournalStore
    {
        private readonly HmiPlanStore _real;
        private readonly int _failsFrom;
        private int _saves;

        internal BadStore(string stateDir, int failsFrom)
        {
            _real = new HmiPlanStore(stateDir);
            _failsFrom = failsFrom;
        }

        public void SaveJournal(HmiJournal journal)
        {
            if (++_saves >= _failsFrom) throw new IOException("The process cannot access the journal because another process is using it.");
            _real.SaveJournal(journal);
        }
    }

    private static (HmiPlan Plan, HmiPlanTarget Target, List<HmiTagInfo> Tags) Plan(bool address = false)
    {
        var reading = HmiTestData.Project();
        reading.Find(Target)!.Tags.Single(t => t.Name == "TAG_B").AcquisitionCycle = "T1s";
        if (address) reading.Find(Source)!.Tags.Single(t => t.Name == "TAG_B").Address = "TAG_B[1]";
        var plan = HmiPlanBuilder.Build(reading, Source, PlanId);
        return (plan, plan.Targets.Single(t => t.Hmi == Target), reading.Find(Target)!.Tags.Select(t => t.Clone()).ToList());
    }

    private static void Apply(FakePanel panel, HmiPlan plan, HmiPlanTarget target, HmiPlanStore store, List<string>? log = null) =>
        HmiPanelCopy.Apply(panel, plan, target, store, line => log?.Add(line), _ => { });

    // ---- copying ------------------------------------------------------------------------------------------------

    [Fact]
    public void It_makes_and_changes_what_the_plan_says_and_reads_it_back()
    {
        var (plan, target, tags) = Plan();
        var panel = FakePanel.With(tags);
        using var dir = new TempDir();
        var store = new HmiPlanStore(dir.Path);

        Apply(panel, plan, target, store);

        Assert.Equal(new[] { "like TAG_B", "make T_INTERNAL", "like T_INTERNAL" }, panel.Calls);
        Assert.Equal("T100ms", panel.Tags["TAG_B"].AcquisitionCycle);
        // The made internal tag has the data type and the scope of its source (V18 makes an Int tag; the copy makes it the same).
        Assert.Equal("Bool", panel.Tags["T_INTERNAL"].DataType);
        Assert.Equal(HmiTagInfo.Internal, panel.Tags["T_INTERNAL"].Connection);
        var journal = store.LoadJournal(PlanId, Target);
        Assert.All(journal.Entries, entry => Assert.True(entry.Done));
        Assert.True(journal.SyncedUtc.Length > 0);
        Assert.False(journal.CanUndo == false);
    }

    [Fact]
    public void A_tag_table_the_source_uses_and_the_panel_lacks_is_made()
    {
        var (plan, target, tags) = Plan();
        target.Operations.Single(o => o.Create).Wanted.Table = "Extra";
        var panel = FakePanel.With(tags);
        using var dir = new TempDir();
        var store = new HmiPlanStore(dir.Path);

        Apply(panel, plan, target, store);

        Assert.Contains("Extra", panel.Tables);
        Assert.Equal("Extra", panel.Tags["T_INTERNAL"].Table);
        Assert.Equal(new[] { "Extra" }, store.LoadJournal(PlanId, Target).CreatedTables);
    }

    [Fact]
    public void A_tag_that_TIA_Portal_refuses_goes_with_everything_made_before_it_and_the_reason_is_what_TIA_Portal_said()
    {
        // Found by the live run of 2026-11-27 12:05: the refused tag stayed on the panel while the window said
        // the panel was put back as it was.
        var (plan, target, tags) = Plan();
        var panel = FakePanel.With(tags);
        panel.Refuses["T_INTERNAL"] = "The controller tag T_MISSING was not found.";
        var log = new List<string>();
        using var dir = new TempDir();
        var store = new HmiPlanStore(dir.Path);

        var failed = Assert.Throws<HmiPanelFailedException>(() => Apply(panel, plan, target, store, log));

        Assert.Equal("The controller tag T_MISSING was not found.", failed.Message);
        Assert.False(panel.Tags.ContainsKey("T_INTERNAL"));
        Assert.Equal("T1s", panel.Tags["TAG_B"].AcquisitionCycle);
        Assert.Contains("  removed T_INTERNAL", log);
        Assert.Contains("  put back TAG_B", log);
        var journal = store.LoadJournal(PlanId, Target);
        Assert.All(journal.Entries, entry => Assert.False(entry.Done));
        Assert.True(journal.PutBackUtc.Length > 0);
        Assert.False(journal.CanUndo);
        Assert.Contains("nothing of the copy is left", journal.State);
    }

    [Fact]
    public void A_tag_table_the_copy_made_goes_again_when_the_panel_is_put_back()
    {
        var (plan, target, tags) = Plan();
        target.Operations.Single(o => o.Create).Wanted.Table = "Extra";
        var panel = FakePanel.With(tags);
        panel.Refuses["T_INTERNAL"] = "The controller tag T_INTERNAL was not found.";
        var log = new List<string>();
        using var dir = new TempDir();
        var store = new HmiPlanStore(dir.Path);

        Assert.Throws<HmiPanelFailedException>(() => Apply(panel, plan, target, store, log));

        Assert.DoesNotContain("Extra", panel.Tables);
        Assert.Contains("  removed the empty tag table Extra", log);
        Assert.Empty(store.LoadJournal(PlanId, Target).CreatedTables);
    }

    [Fact]
    public void When_a_tag_is_not_as_its_source_after_the_copy_the_panel_is_put_back_and_it_says_which_property()
    {
        var (plan, target, tags) = Plan();
        var panel = FakePanel.With(tags);
        panel.Leaves.Add("AcquisitionCycle");
        using var dir = new TempDir();
        var store = new HmiPlanStore(dir.Path);

        var failed = Assert.Throws<HmiPanelFailedException>(() => Apply(panel, plan, target, store));

        Assert.Equal("The check after the copy found TAG_B: AcquisitionCycle is 'T1s' instead of 'T100ms'.", failed.Message);
        Assert.False(panel.Tags.ContainsKey("T_INTERNAL"));
        Assert.Equal("T1s", panel.Tags["TAG_B"].AcquisitionCycle);
    }

    [Fact]
    public void When_TIA_Portal_refuses_to_make_a_tag_nothing_stays_behind()
    {
        var (plan, target, tags) = Plan();
        var panel = FakePanel.With(tags);
        panel.RefusesToMake = "T_INTERNAL";
        using var dir = new TempDir();
        var store = new HmiPlanStore(dir.Path);

        var failed = Assert.Throws<HmiPanelFailedException>(() => Apply(panel, plan, target, store));

        Assert.Equal("The name is not allowed.", failed.Message);
        Assert.False(panel.Tags.ContainsKey("T_INTERNAL"));
        Assert.Equal("T1s", panel.Tags["TAG_B"].AcquisitionCycle);
    }

    // ---- TIA Portal that stops answering -----------------------------------------------------------------------

    [Fact]
    public void When_TIA_Portal_stops_answering_nothing_more_is_done_and_the_journal_says_what_was_written()
    {
        var (plan, target, tags) = Plan();
        var panel = FakePanel.With(tags);
        panel.DiesOn.Add("T_INTERNAL");
        using var dir = new TempDir();
        var store = new HmiPlanStore(dir.Path);

        var gone = Assert.Throws<HmiPanelException>(() => Apply(panel, plan, target, store));

        Assert.True(gone.PortalGone);
        // Nothing was put back: every call after that would fail too. The last call is the one that died.
        Assert.Equal("like T_INTERNAL", panel.Calls[^1]);
        var journal = store.LoadJournal(PlanId, Target);
        Assert.Equal("", journal.PutBackUtc);
        Assert.Equal("", journal.SyncedUtc);
        Assert.All(journal.Entries, entry => Assert.True(entry.Done));
        Assert.True(journal.CanUndo);
        Assert.Contains("interrupted", journal.State);
    }

    [Fact]
    public void An_interrupted_copy_is_put_back_from_its_journal_when_TIA_Portal_answers_again()
    {
        var (plan, target, tags) = Plan();
        var panel = FakePanel.With(tags);
        panel.DiesOn.Add("T_INTERNAL");
        using var dir = new TempDir();
        var store = new HmiPlanStore(dir.Path);
        Assert.Throws<HmiPanelException>(() => Apply(panel, plan, target, store));

        // TIA Portal is opened again (the panel answers), and the copy is undone from its journal.
        panel.Dead = false;
        var journal = store.LoadJournal(PlanId, Target);
        var log = new List<string>();
        HmiPanelCopy.Undo(panel, target, journal, store, line => log.Add(line));

        Assert.Equal("T1s", panel.Tags["TAG_B"].AcquisitionCycle);
        Assert.False(panel.Tags.ContainsKey("T_INTERNAL"));
        Assert.Contains("  put back TAG_B", log);
        Assert.Contains("  removed T_INTERNAL", log);
        var undone = store.LoadJournal(PlanId, Target);
        Assert.True(undone.UndoneUtc.Length > 0);
        Assert.False(undone.CanUndo);
    }

    [Fact]
    public void When_TIA_Portal_stops_answering_while_the_panel_is_put_back_that_goes_out_and_nothing_else_is_done()
    {
        var (plan, target, tags) = Plan();
        var panel = FakePanel.With(tags);
        panel.Refuses["T_INTERNAL"] = "The controller tag T_INTERNAL was not found.";
        panel.DiesOn.Add("TAG_B");
        using var dir = new TempDir();
        var store = new HmiPlanStore(dir.Path);

        var gone = Assert.Throws<HmiPanelException>(() => Apply(panel, plan, target, store));

        Assert.True(gone.PortalGone);
        Assert.Equal("like TAG_B", panel.Calls[^1]);
        // The journal says what is still on the panel: TAG_B is changed, T_INTERNAL is gone.
        var journal = store.LoadJournal(PlanId, Target);
        Assert.True(journal.Entries.Single(e => e.Name == "TAG_B").Done);
        Assert.False(journal.Entries.Single(e => e.Name == "T_INTERNAL").Done);
        Assert.True(journal.CanUndo);
    }

    // ---- a journal that cannot be written ----------------------------------------------------------------------

    [Fact]
    public void When_the_journal_cannot_be_written_before_the_first_write_nothing_is_written_to_the_panel()
    {
        var (plan, target, tags) = Plan();
        var panel = FakePanel.With(tags);
        using var dir = new TempDir();
        var store = new BadStore(dir.Path, failsFrom: 1);

        Assert.Throws<IOException>(() => HmiPanelCopy.Apply(panel, plan, target, store, _ => { }, _ => { }));

        Assert.Empty(panel.Calls);
        Assert.Equal("T1s", panel.Tags["TAG_B"].AcquisitionCycle);
    }

    [Fact]
    public void When_the_journal_cannot_be_written_during_the_copy_the_panel_is_put_back_and_the_reason_says_so()
    {
        var (plan, target, tags) = Plan();
        var panel = FakePanel.With(tags);
        using var dir = new TempDir();
        // The first save (before the first write) goes; the second, after TAG_B is touched, fails.
        var store = new BadStore(dir.Path, failsFrom: 2);

        var failed = Assert.Throws<HmiPanelFailedException>(() => HmiPanelCopy.Apply(panel, plan, target, store, _ => { }, _ => { }));

        Assert.Equal("The process cannot access the journal because another process is using it."
            + " Its journal could not be updated (The process cannot access the journal because another process is using it).", failed.Message);
        Assert.DoesNotContain("make T_INTERNAL", panel.Calls);
        Assert.Equal("T1s", panel.Tags["TAG_B"].AcquisitionCycle);
    }

    // ---- undo ---------------------------------------------------------------------------------------------------

    [Fact]
    public void The_undo_removes_what_the_copy_made_and_puts_back_what_it_changed()
    {
        var (plan, target, tags) = Plan();
        var panel = FakePanel.With(tags);
        using var dir = new TempDir();
        var store = new HmiPlanStore(dir.Path);
        Apply(panel, plan, target, store);

        HmiPanelCopy.Undo(panel, target, store.LoadJournal(PlanId, Target), store, _ => { });

        Assert.False(panel.Tags.ContainsKey("T_INTERNAL"));
        Assert.Equal(tags.Single(t => t.Name == "TAG_B").Get("AcquisitionCycle"), panel.Tags["TAG_B"].AcquisitionCycle);
        var journal = store.LoadJournal(PlanId, Target);
        Assert.All(journal.Entries, entry => Assert.False(entry.Done));
        Assert.True(journal.UndoneUtc.Length > 0);
    }

    [Fact]
    public void The_undo_reads_back_and_names_a_tag_that_is_not_as_it_was_before_the_copy()
    {
        var (plan, target, tags) = Plan();
        var panel = FakePanel.With(tags);
        using var dir = new TempDir();
        var store = new HmiPlanStore(dir.Path);
        Apply(panel, plan, target, store);
        // The panel no longer sets the cycle (the reason does not matter: the undo must not say it went well).
        panel.Leaves.Add("AcquisitionCycle");

        var failed = Assert.Throws<HmiPanelFailedException>(() => HmiPanelCopy.Undo(panel, target, store.LoadJournal(PlanId, Target), store, _ => { }));

        Assert.Equal("not everything could be put back: TAG_B is not as it was before the copy: AcquisitionCycle is 'T100ms' instead of 'T1s'.", failed.Message);
        // T_INTERNAL is gone; TAG_B keeps its Done, so that a later undo tries it again.
        Assert.False(panel.Tags.ContainsKey("T_INTERNAL"));
        Assert.True(store.LoadJournal(PlanId, Target).Entries.Single(e => e.Name == "TAG_B").Done);
        Assert.Equal("", store.LoadJournal(PlanId, Target).UndoneUtc);
    }

    [Fact]
    public void The_undo_leaves_a_tag_that_was_changed_after_the_copy_and_names_it()
    {
        var (plan, target, tags) = Plan();
        var panel = FakePanel.With(tags);
        using var dir = new TempDir();
        var store = new HmiPlanStore(dir.Path);
        Apply(panel, plan, target, store);
        // Somebody changed the tag in TIA Portal after the copy: neither what the copy wrote nor what was there before.
        panel.Tags["TAG_B"].AcquisitionCycle = "T5s";

        var failed = Assert.Throws<HmiPanelFailedException>(() => HmiPanelCopy.Undo(panel, target, store.LoadJournal(PlanId, Target), store, _ => { }));

        Assert.Equal("not everything could be put back: TAG_B was changed after the copy (AcquisitionCycle).", failed.Message);
        Assert.Equal("T5s", panel.Tags["TAG_B"].AcquisitionCycle);
        Assert.False(panel.Tags.ContainsKey("T_INTERNAL"));
    }

    [Fact]
    public void The_undo_can_be_done_again_after_it_was_interrupted()
    {
        var (plan, target, tags) = Plan();
        var panel = FakePanel.With(tags);
        using var dir = new TempDir();
        var store = new HmiPlanStore(dir.Path);
        Apply(panel, plan, target, store);
        // T_INTERNAL was put back (the copy's last tag first) when the undo was interrupted; TAG_B is still changed.
        var journal = store.LoadJournal(PlanId, Target);
        journal.Entries.Single(e => e.Name == "T_INTERNAL").Done = false;
        panel.Tags.Remove("T_INTERNAL");
        store.SaveJournal(journal);

        HmiPanelCopy.Undo(panel, target, store.LoadJournal(PlanId, Target), store, _ => { });

        Assert.Equal("T1s", panel.Tags["TAG_B"].AcquisitionCycle);
        Assert.False(panel.Tags.ContainsKey("T_INTERNAL"));
        Assert.True(store.LoadJournal(PlanId, Target).UndoneUtc.Length > 0);
    }

    // ---- TIA Portal that refuses on the way back (found by the review before the merge) -------------------------

    [Fact]
    public void A_tag_TIA_Portal_will_not_let_go_on_the_way_back_is_named_and_the_panel_stays_to_be_undone()
    {
        var (plan, target, tags) = Plan();
        var panel = FakePanel.With(tags);
        panel.Refuses["T_INTERNAL"] = "The controller tag T_MISSING was not found.";
        panel.RefusesToDelete.Add("T_INTERNAL");
        var log = new List<string>();
        using var dir = new TempDir();
        var store = new HmiPlanStore(dir.Path);

        var failed = Assert.Throws<HmiPanelFailedException>(() => Apply(panel, plan, target, store, log));

        Assert.False(failed.PutBackCompletely);
        Assert.Equal("The controller tag T_MISSING was not found. The panel could not be put back completely: "
            + "T_INTERNAL could not be put back: The tag is used by a screen of the panel.", failed.Message);
        Assert.Equal("T1s", panel.Tags["TAG_B"].AcquisitionCycle);
        Assert.True(panel.Tags.ContainsKey("T_INTERNAL"));
        // The journal says what is still on the panel, so that the panel can be put back with "Undo an earlier copy".
        var journal = store.LoadJournal(PlanId, Target);
        Assert.Equal("", journal.PutBackUtc);
        Assert.True(journal.Entries.Single(e => e.Name == "T_INTERNAL").Done);
        Assert.False(journal.Entries.Single(e => e.Name == "TAG_B").Done);
        Assert.True(journal.CanUndo);
        Assert.Contains("interrupted", journal.State);
        Assert.Contains("  NOT PUT BACK: T_INTERNAL could not be put back: The tag is used by a screen of the panel.", log);
    }

    [Fact]
    public void A_tag_TIA_Portal_refuses_to_change_on_the_way_back_is_named_and_stays_as_the_copy_left_it()
    {
        var (plan, target, tags) = Plan();
        var panel = FakePanel.With(tags);
        panel.Refuses["T_INTERNAL"] = "The controller tag T_MISSING was not found.";
        panel.RefusesToChangeAgain.Add("TAG_B");
        using var dir = new TempDir();
        var store = new HmiPlanStore(dir.Path);

        var failed = Assert.Throws<HmiPanelFailedException>(() => Apply(panel, plan, target, store));

        Assert.False(failed.PutBackCompletely);
        Assert.Contains("TAG_B could not be put back: The tag cannot be changed now.", failed.Message);
        Assert.Equal("T100ms", panel.Tags["TAG_B"].AcquisitionCycle);
        Assert.False(panel.Tags.ContainsKey("T_INTERNAL"));
        var journal = store.LoadJournal(PlanId, Target);
        Assert.True(journal.Entries.Single(e => e.Name == "TAG_B").Done);
        Assert.Equal("", journal.PutBackUtc);
        Assert.True(journal.CanUndo);
    }

    [Fact]
    public void An_address_the_panel_does_not_let_go_is_named_and_the_panel_stays_to_be_undone()
    {
        // The source tag has a symbolic address and the target tag has none: the copy sets it. On the way back V18
        // refuses an empty address, so the tag keeps it. The undo must not say that the panel is as it was.
        var (plan, target, tags) = Plan(address: true);
        var panel = FakePanel.With(tags);
        panel.Refuses["T_INTERNAL"] = "The controller tag T_MISSING was not found.";
        using var dir = new TempDir();
        var store = new HmiPlanStore(dir.Path);

        var failed = Assert.Throws<HmiPanelFailedException>(() => Apply(panel, plan, target, store));

        Assert.False(failed.PutBackCompletely);
        Assert.Contains("TAG_B is not as it was before the copy: Address is 'TAG_B[1]' instead of empty.", failed.Message);
        Assert.Equal("T1s", panel.Tags["TAG_B"].AcquisitionCycle);
        var journal = store.LoadJournal(PlanId, Target);
        Assert.True(journal.Entries.Single(e => e.Name == "TAG_B").Done);
        Assert.Equal("", journal.PutBackUtc);
        Assert.True(journal.CanUndo);
    }

    [Fact]
    public void The_undo_names_a_tag_TIA_Portal_will_not_let_go_and_keeps_it_as_still_to_do()
    {
        var (plan, target, tags) = Plan();
        var panel = FakePanel.With(tags);
        using var dir = new TempDir();
        var store = new HmiPlanStore(dir.Path);
        Apply(panel, plan, target, store);
        panel.RefusesToDelete.Add("T_INTERNAL");

        var failed = Assert.Throws<HmiPanelFailedException>(() => HmiPanelCopy.Undo(panel, target, store.LoadJournal(PlanId, Target), store, _ => { }));

        Assert.Equal("not everything could be put back: T_INTERNAL could not be put back: The tag is used by a screen of the panel.", failed.Message);
        Assert.False(failed.PutBackCompletely);
        Assert.True(panel.Tags.ContainsKey("T_INTERNAL"));
        Assert.Equal("T1s", panel.Tags["TAG_B"].AcquisitionCycle);
        var journal = store.LoadJournal(PlanId, Target);
        Assert.True(journal.Entries.Single(e => e.Name == "T_INTERNAL").Done);
        Assert.Equal("", journal.UndoneUtc);
        Assert.True(journal.CanUndo);
    }

    // ---- tag tables ------------------------------------------------------------------------------------------------

    [Fact]
    public void A_tag_table_that_is_not_empty_any_more_stays_and_stays_in_the_journal()
    {
        var (plan, target, tags) = Plan();
        target.Operations.Single(o => o.Create).Wanted.Table = "Extra";
        var panel = FakePanel.With(tags);
        using var dir = new TempDir();
        var store = new HmiPlanStore(dir.Path);
        Apply(panel, plan, target, store);
        // Somebody put a tag of their own in the table the copy made.
        panel.Tags["MY_OWN"] = HmiTestData.Tag("MY_OWN", "03B");
        panel.TablesOf["MY_OWN"] = "Extra";

        HmiPanelCopy.Undo(panel, target, store.LoadJournal(PlanId, Target), store, _ => { });

        Assert.Contains("Extra", panel.Tables);
        Assert.True(panel.Tags.ContainsKey("MY_OWN"));
        Assert.Equal(new[] { "Extra" }, store.LoadJournal(PlanId, Target).CreatedTables);
        Assert.False(store.LoadJournal(PlanId, Target).CanUndo);
    }

    [Fact]
    public void A_tag_table_TIA_Portal_will_not_remove_keeps_the_panel_as_still_to_be_undone()
    {
        var (plan, target, tags) = Plan();
        target.Operations.Single(o => o.Create).Wanted.Table = "Extra";
        var panel = FakePanel.With(tags);
        panel.Refuses["T_INTERNAL"] = "The controller tag T_MISSING was not found.";
        panel.RefusesToRemoveTable.Add("Extra");
        using var dir = new TempDir();
        var store = new HmiPlanStore(dir.Path);

        var failed = Assert.Throws<HmiPanelFailedException>(() => Apply(panel, plan, target, store));

        Assert.False(failed.PutBackCompletely);
        Assert.Contains("the tag table Extra could not be removed: The table cannot be removed now.", failed.Message);
        // No tag is left, but the table is: the panel stays in the list until it is put back.
        var journal = store.LoadJournal(PlanId, Target);
        Assert.All(journal.Entries, entry => Assert.False(entry.Done));
        Assert.Equal(new[] { "Extra" }, journal.CreatedTables);
        Assert.Equal("", journal.PutBackUtc);
        Assert.True(journal.CanUndo);
    }
}