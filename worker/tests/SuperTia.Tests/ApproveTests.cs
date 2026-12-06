using SuperTia.McpServer.Diagnostics;
using SuperTia.McpServer.Diagnostics.Checks;
using SuperTia.McpServer.Trust;
using Xunit;

namespace SuperTia.Tests;

/// <summary>
/// "Approve in TIA Portal": the worker starter is put into TIA Portal's allow list for every installed version, with
/// the three things TIA Portal compares (path, modification date in UTC, SHA-256), and a second run changes nothing.
/// The allow list is a fake; what TIA Portal writes was read from this machine's registry.
/// </summary>
public class ApproveTests
{
    private const string Exe = @"D:\Program Files\SuperTia\worker\SuperTia.Worker.exe";
    private static readonly DateTime Written = new DateTime(2026, 12, 1, 7, 11, 32, DateTimeKind.Utc).AddMilliseconds(147).AddTicks(4301);
    private const string Hash = "b4oT8p7Q7vNnnrSwAAAAAAAAAAAAAAAAAAAAAAAAAAA=";

    private sealed class FakeAllowList : IAllowList
    {
        public List<string> Installed { get; } = new() { "16.0", "18.0", "21.0" };

        /// version → exe name → entries, as the registry keeps them.
        public Dictionary<string, Dictionary<string, List<AllowListEntry>>> List { get; } = new(StringComparer.Ordinal);

        public bool RefuseWrites { get; set; }

        public int Writes { get; private set; }

        /// The key of the list that every TIA Portal from V21 on reads in <see cref="List"/>: not a version.
        public const string Shared = "shared";

        public IReadOnlyList<string> Versions() => Installed;

        public IReadOnlyList<AllowListEntry> Entries(string version, string exeName) => Read(version, exeName);

        public void Write(string version, string exeName, AllowListEntry entry) => Put(version, exeName, entry);

        public IReadOnlyList<AllowListEntry> SharedEntries(string exeName) => Read(Shared, exeName);

        public void WriteShared(string exeName, AllowListEntry entry) => Put(Shared, exeName, entry);

        private IReadOnlyList<AllowListEntry> Read(string list, string exeName) =>
            List.TryGetValue(list, out var exes) && exes.TryGetValue(exeName, out var entries) ? entries.ToList() : Array.Empty<AllowListEntry>();

        private void Put(string list, string exeName, AllowListEntry entry)
        {
            if (RefuseWrites) throw new UnauthorizedAccessException("Access is denied.");
            Writes++;
            if (!List.TryGetValue(list, out var exes)) List[list] = exes = new Dictionary<string, List<AllowListEntry>>(StringComparer.OrdinalIgnoreCase);
            if (!exes.TryGetValue(exeName, out var entries)) exes[exeName] = entries = new List<AllowListEntry>();
            entries.RemoveAll(e => e.Name == entry.Name);
            entries.Add(entry);
        }
    }

    private sealed class Files(string hash, DateTimeOffset? written) : IFileSystemProbe
    {
        public bool FileExists(string path) => string.Equals(path, Exe, StringComparison.OrdinalIgnoreCase);

        public bool DirectoryExists(string path) => false;

        public DateTimeOffset? GetLastWriteTimeUtc(string path) => written;

        public string? GetFileVersion(string path) => null;

        public string? ComputeSha256Base64(string path) => hash;

        public IReadOnlyList<string> FindFiles(string root, string searchPattern) => Array.Empty<string>();
    }

    [Fact]
    public void The_Starter_Is_Approved_For_Every_Installed_Version()
    {
        var list = new FakeAllowList();
        var text = new StringWriter();

        var report = ApproveCommand.Write(list, new Files(Hash, Written), Exe, dryRun: false, text);

        Assert.Equal(ApproveCommand.Ok, report.ExitCode);
        var outcome = report.Outcome!;
        Assert.Equal(new ApprovalOutcome(3, 0, 0, false), outcome);
        // The lists V16 and V18 read, and the one list every TIA Portal from V21 on reads.
        var lists = list.Installed.Where(v => !Approval.UsesSharedList(v)).Select(v => list.Entries(v, "SuperTia.Worker.exe"))
            .Append(list.SharedEntries("SuperTia.Worker.exe")).ToList();
        Assert.Equal(3, lists.Count);
        Assert.All(lists, entries => Assert.Equal(new AllowListEntry("Entry", Exe, Hash, "2026/12/01 07:11:32.147"), Assert.Single(entries))); // the file's write time in UTC, as TIA Portal writes it

        var shown = text.ToString();
        Assert.StartsWith("=== Approve in TIA Portal ===", shown);
        Assert.Contains("+ approved: V16", shown);
        Assert.Contains("+ approved: V18", shown);
        Assert.Contains("+ approved: V21 and later", shown);
        Assert.Contains("Done: 3 approved, 0 refreshed, 0 were approved already.", shown);
    }

    [Fact]
    public void A_Second_Run_Changes_Nothing()
    {
        var list = new FakeAllowList();
        ApproveCommand.Write(list, new Files(Hash, Written), Exe, dryRun: false, new StringWriter());
        var writes = list.Writes;

        var text = new StringWriter();
        var outcome = ApproveCommand.Write(list, new Files(Hash, Written), Exe, dryRun: false, text).Outcome;

        Assert.Equal(new ApprovalOutcome(0, 0, 3, false), outcome);
        Assert.Equal(writes, list.Writes);
        Assert.Contains("Nothing to do: every TIA Portal version trusts the worker already.", text.ToString());
    }

    [Fact]
    public void A_Replaced_Starter_Gets_The_Entry_Of_Its_Path_Refreshed_And_Other_Entries_Stay()
    {
        var list = new FakeAllowList();
        list.List["18.0"] = new Dictionary<string, List<AllowListEntry>>(StringComparer.OrdinalIgnoreCase)
        {
            ["SuperTia.Worker.exe"] =
            [
                new("Entry", @"C:\elsewhere\SuperTia.Worker.exe", "OTHERHASH", "2026/06/09 00:07:51.032"),
                new("Entry (1)", Exe, "OLDHASH", "2026/11/26 09:53:37.012"),
                new("Entry (2)", "Extra", null, null),
            ],
        };

        var text = new StringWriter();
        var outcome = ApproveCommand.Write(list, new Files(Hash, Written), Exe, dryRun: false, text).Outcome;

        Assert.Equal(new ApprovalOutcome(2, 1, 0, false), outcome);
        Assert.Contains("~ refreshed: V18", text.ToString());
        var entries = list.Entries("18.0", "SuperTia.Worker.exe");
        Assert.Equal(3, entries.Count);
        Assert.Equal(new AllowListEntry("Entry (1)", Exe, Hash, "2026/12/01 07:11:32.147"), entries.Single(e => e.Name == "Entry (1)"));
        Assert.Equal("OTHERHASH", entries.Single(e => e.Name == "Entry").FileHash); // another program file: not touched
        Assert.Equal(new AllowListEntry("Entry (2)", "Extra", null, null), entries.Single(e => e.Name == "Entry (2)"));
    }

    [Fact]
    public void A_New_Entry_Takes_The_First_Free_Number_Of_The_List()
    {
        var list = new FakeAllowList();
        foreach (var name in new[] { "16.0", "18.0", FakeAllowList.Shared })
        {
            list.List[name] = new Dictionary<string, List<AllowListEntry>>(StringComparer.OrdinalIgnoreCase)
            {
                // The list of this path is full, and "Entry (1)" is missing.
                ["SuperTia.Worker.exe"] =
                [
                    new("Entry", @"C:\old\SuperTia.Worker.exe", "OLD", "2026/06/09 00:07:51.032"),
                    new("Entry (2)", @"C:\older\SuperTia.Worker.exe", "OLDER", "2026/05/09 00:07:51.032"),
                ],
            };
        }

        var outcome = ApproveCommand.Write(list, new Files(Hash, Written), Exe, dryRun: false, new StringWriter()).Outcome;

        Assert.Equal(new ApprovalOutcome(3, 0, 0, false), outcome);
        Assert.Equal(Exe, list.Entries("16.0", "SuperTia.Worker.exe").Single(e => e.Name == "Entry (1)").Path);
        Assert.Equal(Exe, list.Entries("18.0", "SuperTia.Worker.exe").Single(e => e.Name == "Entry (1)").Path);
        Assert.Equal(Exe, list.SharedEntries("SuperTia.Worker.exe").Single(e => e.Name == "Entry (1)").Path);
    }

    [Fact]
    public void The_Same_Content_With_Another_Write_Time_Is_Approved_Again()
    {
        // TIA Portal asks about a file again when only its modification date changed.
        var list = new FakeAllowList();
        ApproveCommand.Write(list, new Files(Hash, Written), Exe, dryRun: false, new StringWriter());
        var rebuilt = Written.AddDays(3);

        var outcome = ApproveCommand.Write(list, new Files(Hash, rebuilt), Exe, dryRun: false, new StringWriter()).Outcome;

        Assert.Equal(new ApprovalOutcome(0, 3, 0, false), outcome);
        Assert.Equal(Approval.DateModified(rebuilt), list.Entries("16.0", "SuperTia.Worker.exe")[0].DateModified);
        Assert.Equal(Approval.DateModified(rebuilt), list.Entries("18.0", "SuperTia.Worker.exe")[0].DateModified);
        Assert.Equal(Approval.DateModified(rebuilt), list.SharedEntries("SuperTia.Worker.exe")[0].DateModified);
    }

    [Fact]
    public void Entries_Are_Numbered_As_TIA_Portal_Numbers_Them()
    {
        Assert.Equal("Entry", Approval.NextEntryName(Array.Empty<string>()));
        Assert.Equal("Entry (1)", Approval.NextEntryName(["Entry"]));
        Assert.Equal("Entry (3)", Approval.NextEntryName(["Entry", "Entry (2)", "Entry (1)"]));
        Assert.Equal("Entry (2)", Approval.NextEntryName(["Entry", "Entry (1)", "Entry (5)"])); // a gap is filled
    }

    [Fact]
    public void A_Dry_Run_Writes_Nothing_And_Says_What_Would_Change()
    {
        var list = new FakeAllowList();
        var text = new StringWriter();

        var outcome = ApproveCommand.Write(list, new Files(Hash, Written), Exe, dryRun: true, text).Outcome;

        Assert.Equal(new ApprovalOutcome(3, 0, 0, true), outcome);
        Assert.Equal(0, list.Writes);
        var report = text.ToString();
        Assert.Contains("Dry run: nothing is written to the allow list.", report);
        Assert.Contains("[would approve] V18", report);
        Assert.Contains("3 would be approved", report);
    }

    [Fact]
    public void Without_The_Starter_Or_TIA_Portal_Nothing_Is_Done()
    {
        var list = new FakeAllowList();
        var missing = new StringWriter();
        Assert.Equal(ApproveCommand.Failed, ApproveCommand.Write(list, new Files(null, null), Exe, dryRun: false, missing).ExitCode);
        Assert.Contains("The worker starter could not be read", missing.ToString());

        list.Installed.Clear();
        var none = new StringWriter();
        Assert.Equal(ApproveCommand.Failed, ApproveCommand.Write(list, new Files(Hash, Written), Exe, dryRun: false, none).ExitCode);
        Assert.Contains("No TIA Portal was found on this computer", none.ToString());
        Assert.Equal(0, list.Writes);
    }

    [Fact]
    public void Without_Administrator_Rights_The_Command_Says_So()
    {
        var list = new FakeAllowList { RefuseWrites = true };
        var text = new StringWriter();

        var code = ApproveCommand.Write(list, new Files(Hash, Written), Exe, dryRun: false, text).ExitCode;

        Assert.Equal(ApproveCommand.Failed, code);
        Assert.Contains("Administrator rights are needed to change the allow list of TIA Portal.", text.ToString());
    }

    [Fact]
    public void The_Date_Has_The_Format_Of_The_Registry()
    {
        Assert.Equal("2026/12/01 07:11:32.147", Approval.DateModified(Written));
        Assert.Equal(23, Approval.DateModified(Written).Length);
        Assert.EndsWith(Path.Combine("SuperTia.Worker.exe"), ApproveCommand.StarterPath());
        Assert.Equal("SuperTia.Worker.exe", WorkerBinariesCheck.StarterExeName);
    }

    // -------------------------------------------------- what a version does when the starter connects

    [Theory]
    [InlineData(16)]
    [InlineData(18)]
    [InlineData(21)]
    public void Without_An_Entry_The_Version_Asks(int majorVersion)
    {
        Assert.Equal(TrustState.Asks, Approval.TrustOf(new FakeAllowList(), Exe, Hash, Written, majorVersion));
    }

    [Fact]
    public void After_The_Approval_Every_Installed_Version_Connects_Without_Asking()
    {
        var list = new FakeAllowList();
        ApproveCommand.Write(list, new Files(Hash, Written), Exe, dryRun: false, new StringWriter());

        Assert.All(new[] { 16, 18, 21 }, majorVersion => Assert.Equal(TrustState.Trusted, Approval.TrustOf(list, Exe, Hash, Written, majorVersion)));
    }

    [Fact]
    public void A_Replaced_Starter_Asks_Again_And_A_Version_That_Is_Not_Installed_Never_Asks()
    {
        var list = new FakeAllowList();
        ApproveCommand.Write(list, new Files(Hash, Written), Exe, dryRun: false, new StringWriter());

        Assert.Equal(TrustState.Trusted, Approval.TrustOf(list, Exe, Hash, Written, 18));
        Assert.Equal(TrustState.Asks, Approval.TrustOf(list, Exe, Hash, Written.AddDays(1), 18)); // the same content, another write time
        Assert.Equal(TrustState.Asks, Approval.TrustOf(list, Exe, "ANOTHERHASH", Written, 21));
        Assert.Equal(TrustState.NotInstalled, Approval.TrustOf(list, Exe, Hash, Written, 15));
    }

    [Fact]
    public void TIA_Portal_V21_And_Later_Read_One_List_For_All_Of_Them()
    {
        // Siemens: "The AllowList is version-independent from TIA Portal V21 onwards."
        var list = new FakeAllowList();
        list.Installed.Clear();
        list.Installed.AddRange(new[] { "18.0", "21.0", "22.0" });

        var text = new StringWriter();
        var outcome = ApproveCommand.Write(list, new Files(Hash, Written), Exe, dryRun: false, text).Outcome;

        Assert.Equal(new ApprovalOutcome(2, 0, 0, false), outcome); // the list of V18, and the shared list once
        Assert.Single(list.Entries("18.0", "SuperTia.Worker.exe"));
        Assert.Empty(list.Entries("21.0", "SuperTia.Worker.exe")); // a TIA Portal from V21 on reads no list of its own
        Assert.Equal(new AllowListEntry("Entry", Exe, Hash, Approval.DateModified(Written)), Assert.Single(list.SharedEntries("SuperTia.Worker.exe")));
        Assert.Contains("+ approved: V18", text.ToString());
        Assert.Contains("+ approved: V21 and later", text.ToString());
        Assert.All(new[] { 18, 21, 22 }, major => Assert.Equal(TrustState.Trusted, Approval.TrustOf(list, Exe, Hash, Written, major)));
        Assert.Equal(TrustState.NotInstalled, Approval.TrustOf(list, Exe, Hash, Written, 16));
    }

    [Fact]
    public void Yes_To_All_In_V21_Writes_The_Shared_List_And_Makes_V21_Trust_The_Starter()
    {
        var list = new FakeAllowList();
        // What TIA Portal V18 and V21 wrote after "Yes to all" on the computer of the developer; V16 was never asked.
        list.Write("18.0", "SuperTia.Worker.exe", new AllowListEntry("Entry", Exe, Hash, Approval.DateModified(Written)));
        list.WriteShared("SuperTia.Worker.exe", new AllowListEntry("Entry", Exe, Hash, Approval.DateModified(Written)));

        Assert.Equal(TrustState.Trusted, Approval.TrustOf(list, Exe, Hash, Written, 18));
        Assert.Equal(TrustState.Trusted, Approval.TrustOf(list, Exe, Hash, Written, 21));
        Assert.Equal(TrustState.Asks, Approval.TrustOf(list, Exe, Hash, Written, 16));

        var text = new StringWriter();
        Assert.Equal(new ApprovalOutcome(1, 0, 2, false), ApproveCommand.Write(list, new Files(Hash, Written), Exe, dryRun: false, text).Outcome);
        Assert.Contains("+ approved: V16", text.ToString());
        Assert.Contains("= already approved: V21 and later", text.ToString());
    }

    [Fact]
    public void An_Entry_In_A_List_Of_V21_s_Own_Counts_For_Nothing()
    {
        // A TIA Portal from V21 on reads the shared list: an entry elsewhere is no reason to connect without its question.
        var list = new FakeAllowList();
        list.Write("21.0", "SuperTia.Worker.exe", new AllowListEntry("Entry", Exe, Hash, Approval.DateModified(Written)));

        Assert.Equal(TrustState.Asks, Approval.TrustOf(list, Exe, Hash, Written, 21));
    }

    [Fact]
    public void The_Shared_List_Is_Refreshed_For_A_Replaced_Starter()
    {
        var list = new FakeAllowList();
        ApproveCommand.Write(list, new Files(Hash, Written), Exe, dryRun: false, new StringWriter());
        var rebuilt = Written.AddDays(2);

        var outcome = ApproveCommand.Write(list, new Files(Hash, rebuilt), Exe, dryRun: false, new StringWriter()).Outcome;

        Assert.Equal(new ApprovalOutcome(0, 3, 0, false), outcome); // the lists of V16 and V18, and the shared list
        Assert.Equal(Approval.DateModified(rebuilt), Assert.Single(list.SharedEntries("SuperTia.Worker.exe")).DateModified);
    }

    [Fact]
    public void A_Version_Is_Found_By_Its_Major_Number_However_Its_Key_Reads()
    {
        var list = new FakeAllowList();
        list.Installed.Clear();
        list.Installed.Add("15.1");
        ApproveCommand.Write(list, new Files(Hash, Written), Exe, dryRun: false, new StringWriter());

        Assert.Equal(TrustState.Trusted, Approval.TrustOf(list, Exe, Hash, Written, 15));
        Assert.Equal(TrustState.NotInstalled, Approval.TrustOf(list, Exe, Hash, Written, 21));
    }
}
