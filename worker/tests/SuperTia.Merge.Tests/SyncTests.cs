using SuperTia.Merge.Exports;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;
using SuperTia.Merge.Reports;

namespace SuperTia.Merge.Tests;

/// <summary>Targets are always taken within the family of the source, and never the source itself.</summary>
public class PlcTargetsTests
{
    /// <summary>A snapshot with two platform cells and a carrousel PLC.</summary>
    private sealed class Project : IDisposable
    {
        private readonly TempDir _dir = new();

        public Project()
        {
            // The device name of the second PLC differs from its software name, as it does for PLCs that were copied.
            var copied = PlcSpec.Create("PLF-02B-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"));
            copied.Device = "PLF-99Z-PLC_1";
            var root = SnapshotBuilder.Build(_dir.Path,
                PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")),
                PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")),
                copied,
                PlcSpec.Create("PLF-08A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")),
                PlcSpec.Create("PLF_01A_PLC_CARROUSEL", "carrousel", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")));
            Snapshot = Snapshot.Load(root);
        }

        public Snapshot Snapshot { get; }
        public PlcInfo Source => Snapshot.Plcs.Single(p => p.Plc == "PLF-01A-PLC");

        public void Dispose() => _dir.Dispose();
    }

    [Fact]
    public void All_means_every_other_plc_of_the_sources_family()
    {
        using var project = new Project();

        var targets = PlcTargets.Resolve("all", project.Snapshot, "platform", project.Source);

        Assert.Equal(new[] { "PLF-02A-PLC", "PLF-02B-PLC", "PLF-08A-PLC" }, targets.Select(t => t.Plc));
    }

    [Fact]
    public void A_list_is_resolved_by_name_device_or_cell_code_without_duplicates_and_without_the_source()
    {
        using var project = new Project();

        var targets = PlcTargets.Resolve("8a, PLF-02A-PLC, PLF-99Z-PLC_1, 02A, PLF-01A-PLC", project.Snapshot, "platform", project.Source);

        Assert.Equal(new[] { "PLF-08A-PLC", "PLF-02A-PLC", "PLF-02B-PLC" }, targets.Select(t => t.Plc));
    }

    [Fact]
    public void An_unknown_plc_and_a_plc_of_another_family_are_usage_errors()
    {
        using var project = new Project();

        var unknown = Assert.Throws<UsageException>(() => PlcTargets.Resolve("PLF-05A-PLC", project.Snapshot, "platform", project.Source));
        Assert.Contains("No PLC of the family 'platform'", unknown.Message);
        var other = Assert.Throws<UsageException>(() => PlcTargets.Resolve("PLF_01A_PLC_CARROUSEL", project.Snapshot, "platform", project.Source));
        Assert.Contains("does not belong to the family 'platform'", other.Message);
        var onlySource = Assert.Throws<UsageException>(() => PlcTargets.Resolve("PLF-01A-PLC", project.Snapshot, "platform", project.Source));
        Assert.Contains("names no PLC", onlySource.Message);
        Assert.Throws<UsageException>(() => PlcTargets.Resolve("", project.Snapshot, "platform", project.Source));
    }

    [Fact]
    public void NameMessage_names_the_candidates()
    {
        var plcs = new[] { new PlcInfo { Plc = "PLF-02A-PLC", Family = "platform" }, new PlcInfo { Plc = "PLF-02A-PLC_1", Family = "platform" } };

        Assert.Equal("No PLC matches the source 'X'.", PlcTargets.NameMessage("source", "X", Array.Empty<PlcInfo>()));
        Assert.Equal("The source 'X' is ambiguous: PLF-02A-PLC (platform), PLF-02A-PLC_1 (platform). Use the full PLC name or add --family.",
            PlcTargets.NameMessage("source", "X", plcs));
    }
}

/// <summary>The backup journal is what a rollback needs; it must survive the round trip through the file exactly.</summary>
public class BackupJournalTests
{
    private static BackupJournal Journal(string plc) => new()
    {
        PlanId = "20261126-100000",
        Plc = plc,
        ProjectPath = @"D:\Proj\Test.ap18",
        CreatedUtc = "2026-11-26T10:00:00Z",
        SyncedUtc = "2026-11-26T10:01:00Z",
        CreatedContainers =
        {
            new CreatedContainer("BlockGroup", "", "NEW_GROUP"),
            new CreatedContainer("TagTable", "", "NEW_TAGS")
        },
        Entries =
        {
            new BackupEntry
            {
                Kind = PlanOperationKind.ImportBlock, Name = "FC_TEST", File = "blocks/01-FC_TEST.xml", HashBefore = new string('a', 64),
                HashAfter = new string('b', 64), GroupPath = "COMM_LOGGING_CHR", ModifiedBefore = "2026-11-25 14:30:15"
            },
            new BackupEntry
            {
                Kind = PlanOperationKind.UpsertTag, Name = "START", Table = "Default tag table", DataTypeBefore = "Bool", AddressBefore = "%I0.0",
                CommentBefore = { new CommentText("en-US", "Start knop") }, AddressAfter = "%I0.1", CommentAfter = { new CommentText("en-US", "Startknop") }
            },
            new BackupEntry { Kind = PlanOperationKind.UpsertConstant, Name = "MAX_HOOGTE", Table = "Default tag table", Created = true, ValueAfter = "2000" }
        }
    };

    [Fact]
    public void A_journal_round_trips()
    {
        using var dir = new TempDir();
        var folder = BackupJournal.Folder(dir.Path, "20261126-100000", "PLF-02A-PLC");
        Journal("PLF-02A-PLC").Save(folder);
        Journal("PLF-03B-PLC").Save(BackupJournal.Folder(dir.Path, "20261126-100000", "PLF-03B-PLC"));

        var loaded = BackupJournal.Load(folder);

        Assert.Equal("PLF-02A-PLC", loaded.Plc);
        Assert.Equal(@"D:\Proj\Test.ap18", loaded.ProjectPath);
        Assert.Equal("2026-11-26T10:01:00Z", loaded.SyncedUtc);
        Assert.False(loaded.WasRolledBack);
        Assert.Equal(new[] { "BlockGroup", "TagTable" }, loaded.CreatedContainers.Select(c => c.Kind));
        Assert.Equal(new[] { "FC_TEST", "START", "MAX_HOOGTE" }, loaded.Entries.Select(e => e.Name));
        Assert.Equal("blocks/01-FC_TEST.xml", loaded.Entries[0].File);
        // The date the block had before the sync: a rollback gives it back.
        Assert.Equal("2026-11-25 14:30:15", loaded.Entries[0].ModifiedBefore);
        var tag = loaded.Entries[1];
        Assert.Equal("%I0.0", tag.AddressBefore);
        Assert.Equal(new[] { "en-US", "Startknop" }, new[] { tag.CommentAfter[0].Culture, tag.CommentAfter[0].Text });
        Assert.True(loaded.Entries[2].Created);
        Assert.Equal("MAX_HOOGTE", loaded.Entries[2].NameInTarget);
        Assert.Equal("Fc_Test", new BackupEntry { Name = "FC_TEST", TargetName = "Fc_Test" }.NameInTarget);

        var all = BackupJournal.LoadAll(dir.Path, "20261126-100000");
        Assert.Equal(new[] { "PLF-02A-PLC", "PLF-03B-PLC" }, all.Select(j => j.Plc));
        Assert.Empty(BackupJournal.LoadAll(dir.Path, "20261127-000000"));
    }

    [Fact]
    public void A_rollback_that_was_started_and_did_not_finish_is_known_from_the_journal()
    {
        var journal = Journal("PLF-02A-PLC");
        Assert.False(journal.RollbackInterrupted);

        // Written before the first write of a rollback, so that the next one knows to continue instead of guarding.
        journal.RollbackStartedUtc = "2026-11-26T11:00:00Z";
        Assert.True(journal.RollbackInterrupted);

        journal.RolledBackUtc = "2026-11-26T11:00:30Z";
        Assert.False(journal.RollbackInterrupted);
        Assert.True(journal.WasRolledBack);
    }

    [Fact]
    public void A_missing_journal_is_reported_as_such()
    {
        using var dir = new TempDir();

        Assert.Throws<FileNotFoundException>(() => BackupJournal.Load(Path.Combine(dir.Path, "nowhere")));
    }

    [Fact]
    public void The_folder_of_a_plc_is_a_valid_file_name()
    {
        Assert.Equal(Path.Combine("state", "backups", "20261126-100000", "PLF-02A-PLC"), BackupJournal.Folder(Path.Combine("state", "backups"), "20261126-100000", "PLF-02A-PLC"));
        Assert.Equal("A_B", BackupJournal.SafeName("A:B"));
    }
}

/// <summary>The report of a sync says per PLC what happened, and never forgets that the project is not saved.</summary>
public class SyncReportTextTests
{
    private const string Title = "Super Tia sync of plan 20261126-100000";

    private static SyncReport Report(params SyncPlcResult[] plcs) => new() { PlanId = "20261126-100000", ProjectPath = @"D:\Proj\Test.ap18", Plcs = plcs.ToList() };

    [Fact]
    public void A_synced_plc_lists_its_operations_the_compile_result_and_the_backup()
    {
        var report = Report(new SyncPlcResult
        {
            Plc = "PLF-02A-PLC", State = PlcSyncState.Succeeded, Done = { "replace FC_TEST", "create STOP" },
            ErrorsAfter = 0, Warnings = 2, Verified = true, InstanceDbsUpdated = { "FB_TEST_DB" }, BackupDir = @"D:\state\backups\20261126-100000\PLF-02A-PLC"
        });

        var lines = SyncReportText.ToConsoleLines(report, Title);

        Assert.Contains("PLF-02A-PLC: synced. 2 operation(s), 0 compile error(s), 2 warning(s); every object is as its source.", lines);
        Assert.Contains("  operations: replace FC_TEST, create STOP", lines);
        Assert.Contains("  instance DBs updated by the compile: FB_TEST_DB", lines);
        Assert.Contains("  backup: D:\\state\\backups\\20261126-100000\\PLF-02A-PLC", lines);
        Assert.Equal("The project is NOT saved. Check the PLCs in TIA Portal and save there; or close the project without saving, which undoes everything.", lines[^1]);
        Assert.True(report.AllSucceeded);
    }

    [Fact]
    public void A_rolled_back_plc_says_why_and_lists_the_errors_the_change_added()
    {
        var report = Report(new SyncPlcResult
        {
            Plc = "PLF-02A-PLC", State = PlcSyncState.RolledBack,
            Message = "the change was undone, because the change added 2 compile errors.",
            NewErrors = { "PLF-02A-PLC: The tag 'X' does not exist.", "PLF-02B-PLC: The tag 'Y' does not exist." },
            Differences = { "FC_TEST is not as its source" }
        });

        var lines = SyncReportText.ToConsoleLines(report, Title);

        Assert.Contains("PLF-02A-PLC: rolled back. the change was undone, because the change added 2 compile errors.", lines);
        Assert.Contains("  compile errors the change added (2):", lines);
        Assert.Contains("    PLF-02A-PLC: The tag 'X' does not exist.", lines);
        Assert.Contains("  not as the source (1):", lines);
        Assert.False(report.AllSucceeded);
    }

    [Fact]
    public void A_failed_rollback_stops_the_report_and_a_run_that_stopped_says_so()
    {
        var report = Report(
            new SyncPlcResult { Plc = "PLF-02A-PLC", State = PlcSyncState.RollbackFailed, Message = "Close the project in TIA Portal without saving." },
            new SyncPlcResult { Plc = "PLF-03B-PLC", State = PlcSyncState.Stopped, Message = "not touched." });
        report.StoppedReason = "The rollback of PLF-02A-PLC did not complete.";

        var text = string.Join("\n", SyncReportText.ToConsoleLines(report, Title));

        Assert.Contains("PLF-02A-PLC: ROLLBACK FAILED. Close the project in TIA Portal without saving.", text);
        Assert.Contains("PLF-03B-PLC: stopped. not touched.", text);
        Assert.Contains("STOPPED: The rollback of PLF-02A-PLC did not complete.", text);
        Assert.StartsWith("# " + Title, SyncReportText.ToMarkdown(report, Title));
    }

    [Fact]
    public void A_plc_that_was_not_verified_says_so_and_a_failed_plc_says_why()
    {
        var unverified = Report(new SyncPlcResult { Plc = "PLF-02A-PLC", State = PlcSyncState.Succeeded, Done = { "replace FC_TEST" }, Verified = false });
        Assert.Contains(SyncReportText.ToConsoleLines(unverified, Title), l => l.Contains("not verified against the source (compile is switched off)"));

        var failed = Report(new SyncPlcResult { Plc = "PLF-02A-PLC", State = PlcSyncState.Failed, Message = "boom." });
        Assert.Contains(SyncReportText.ToConsoleLines(failed, Title), l => l == "PLF-02A-PLC: failed. boom.");
        Assert.False(failed.AllSucceeded);

        // Errors the target already had are not shown as the change's.
        var before = Report(new SyncPlcResult { Plc = "PLF-02A-PLC", State = PlcSyncState.Succeeded, Done = { "replace FC_TEST" }, ErrorsBefore = 3, Verified = true });
        var text = string.Join("\n", SyncReportText.ToConsoleLines(before, Title));
        Assert.Contains("the target had 3 compile error(s) before the change", text);
        Assert.DoesNotContain("compile errors the change added", text);
    }
}

/// <summary>Tag comments are read in every language, so that sync can write them language by language.</summary>
public class TagCommentTests
{
    private static TagSet Table() =>
        TagSet.Read(new[] { new TableSource { Name = "ALGEMEEN", Path = Fixtures.File("tags_comments.xml") } });

    [Fact]
    public void Every_language_of_a_comment_is_kept_next_to_the_one_the_reports_show()
    {
        var tag = Table().Tags["TIMER_STILSTAND"];

        // The report shows the English text; the other languages are kept for the sync.
        Assert.Equal("Stop after standstill", tag.Comment);
        Assert.Equal(new[] { "en-US", "de-DE", "nl-NL" }, tag.Comments.Select(c => c.Key));
        Assert.Equal("Stop nach Stillstand", tag.Comments[1].Value);
        // A text with line breaks stays on one line, as everywhere in TiaMerge.
        Assert.Equal("Stop na stilstand tweede regel", tag.Comments[2].Value);
    }

    [Fact]
    public void The_reported_comment_is_the_first_one_that_is_not_empty()
    {
        var tag = Table().Tags["TIMER_ALLEEN_DUITS"];

        Assert.Equal("Nur Deutsch", tag.Comment);
        Assert.Equal("", tag.Comments[0].Value);
    }

    [Fact]
    public void A_tag_without_a_comment_has_no_comment_languages()
    {
        var tags = TagSet.Read(new[] { new TableSource { Name = "Default tag table", Path = Fixtures.File("tags_a.xml") } });

        Assert.Empty(tags.Tags["TIMER_STOP"].Comments);
        Assert.Equal("", tags.Tags["TIMER_STOP"].Comment);
        Assert.Equal(new[] { "en-US" }, tags.Tags["START"].Comments.Select(c => c.Key));
    }
}
