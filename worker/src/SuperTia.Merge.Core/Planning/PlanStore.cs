using System.Text;
using SuperTia.Merge.Reports;

namespace SuperTia.Merge.Planning;

/// <summary>The files that come out of making a plan.</summary>
public sealed class PlanFiles
{
    /// <summary>The plan file under state\plans, named after the plan id.</summary>
    public string PlanFile { get; set; } = "";

    /// <summary>An extra copy of the plan file that was asked for; empty when there is none.</summary>
    public string CopyFile { get; set; } = "";

    /// <summary>The plan as Markdown, under state\reports.</summary>
    public string ReportFile { get; set; } = "";
}

/// <summary>One target PLC of an earlier sync, as its backup journal tells it.</summary>
public sealed class SyncRecordPlc
{
    public string Plc { get; set; } = "";

    /// <summary>When the sync finished this PLC; empty when it did not get that far.</summary>
    public string SyncedUtc { get; set; } = "";
    public string RolledBackUtc { get; set; } = "";
    public string RollbackStartedUtc { get; set; } = "";
    public string BackupDir { get; set; } = "";
    public int Operations { get; set; }

    /// <summary>True when a rollback can still restore this PLC: something was written and no rollback finished.</summary>
    public bool CanRollback => RolledBackUtc.Length == 0;

    /// <summary>True when a rollback began and did not finish; the next one continues it.</summary>
    public bool RollbackInterrupted => RollbackStartedUtc.Length > 0 && RolledBackUtc.Length == 0;

    /// <summary>Why a rollback had nothing to restore: the sync was no longer in the project.</summary>
    public string RollbackNote { get; set; } = "";
}

/// <summary>An earlier sync: a plan with the backup journals of the PLCs it wrote to.</summary>
public sealed class SyncRecord
{
    public string PlanId { get; set; } = "";
    public string PlanFile { get; set; } = "";

    /// <summary>The project the copy was made in.</summary>
    public string ProjectPath { get; set; } = "";
    public string CreatedUtc { get; set; } = "";
    public string SourcePlc { get; set; } = "";
    public IReadOnlyList<string> Targets { get; set; } = Array.Empty<string>();

    /// <summary>The PLCs the sync started to write to.</summary>
    public IReadOnlyList<SyncRecordPlc> Plcs { get; set; } = Array.Empty<SyncRecordPlc>();

    /// <summary>True when at least one PLC can still be restored.</summary>
    public bool CanRollback => Plcs.Any(p => p.CanRollback);

    /// <summary>True when every PLC the sync wrote to was rolled back afterwards.</summary>
    public bool WasRolledBack => Plcs.Count > 0 && Plcs.All(p => !p.CanRollback);

    /// <summary>
    /// True when the sync did not finish every target, or a rollback of it was started and did not finish.
    /// The backups are on disk, so a rollback continues or undoes what was written.
    /// </summary>
    public bool Interrupted => InterruptedOnPlc || Plcs.Any(p => p.RollbackInterrupted) || Plcs.Count < Targets.Count;

    /// <summary>
    /// True when the sync stopped in the middle of a PLC: it began to write to a PLC, did not finish it, and
    /// nothing put it back. That PLC may be partly changed; the PLCs it did not get to are as they were.
    /// A PLC the sync put back by itself, because the change did not compile there, is not an interruption.
    /// </summary>
    public bool InterruptedOnPlc => Plcs.Any(p => p.SyncedUtc.Length == 0 && p.RolledBackUtc.Length == 0);

    /// <summary>The PLCs the sync stopped in, if any.</summary>
    public IReadOnlyList<string> InterruptedPlcs => Plcs.Where(p => p.SyncedUtc.Length == 0 && p.RolledBackUtc.Length == 0).Select(p => p.Plc).ToList();

    /// <summary>One line for a person: when it was synced, whether it was undone, whether it was interrupted.</summary>
    public string State
    {
        get
        {
            if (Plcs.Count > 0 && Plcs.All(p => p.RollbackNote.Length > 0)) return "not in the project any more (it was closed without saving, or the PLCs were put back)";
            if (WasRolledBack) return "rolled back at " + Latest(p => p.RolledBackUtc);
            if (Plcs.Any(p => p.RollbackInterrupted)) return "rollback interrupted at " + Latest(p => p.RollbackStartedUtc);
            // Fewer PLCs than targets with every written PLC finished: it was stopped between two PLCs, or ended there.
            if (Interrupted) return InterruptedOnPlc
                ? "sync interrupted on " + string.Join(", ", InterruptedPlcs) + " (" + Count(Plcs.Count) + " of " + Count(Targets.Count) + " written)"
                : "stopped after " + Count(Plcs.Count) + " of " + Count(Targets.Count);
            var rolledBack = Plcs.Count(p => !p.CanRollback);
            return "synced at " + Latest(p => p.SyncedUtc) + (rolledBack > 0 ? " (" + Count(rolledBack) + " of " + Count(Plcs.Count) + " rolled back)" : "");
        }
    }

    public SyncRecordPlc? Plc(string plc) =>
        Plcs.FirstOrDefault(p => string.Equals(p.Plc, plc, StringComparison.OrdinalIgnoreCase));

    private string Latest(Func<SyncRecordPlc, string> timeOf) =>
        Plcs.Select(timeOf).Where(t => t.Length > 0).OrderBy(t => t, StringComparer.Ordinal).LastOrDefault() ?? "";

    private static string Count(int count) => count + (count == 1 ? " PLC" : " PLCs");
}

/// <summary>
/// The places in the state folder where plans, reports and backups live, and which earlier syncs can be undone.
/// The command line and the window both use it, so that a sync made with one can be undone with the other.
/// </summary>
public sealed class PlanStore
{
    public PlanStore(string stateDir)
    {
        StateDir = Path.GetFullPath(stateDir);
    }

    public string StateDir { get; }
    public string PlansDir => Path.Combine(StateDir, "plans");
    public string ReportsDir => Path.Combine(StateDir, "reports");
    public string BackupsDir => Path.Combine(StateDir, "backups");

    /// <summary>The path of the plan file of an id under state\plans.</summary>
    public string PlanFilePath(string planId) => Path.Combine(PlansDir, planId + ".json");

    /// <summary>
    /// An id that is free: the time as "yyyyMMdd-HHmmss", with a serial number when that id is taken. The id is
    /// also the name of the plan file and of the backup folder.
    /// </summary>
    public string NewPlanId()
    {
        var id = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var serial = 1;
        while (IsTaken(id)) id = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + serial++;
        return id;
    }

    /// <summary>True when a plan file or a backup folder of this id exists.</summary>
    public bool IsTaken(string id) => File.Exists(PlanFilePath(id)) || Directory.Exists(Path.Combine(BackupsDir, id));

    /// <summary>Writes the plan file, an extra copy when copyTo names one, and the plan as Markdown.</summary>
    public PlanFiles Save(SyncPlan plan, string? copyTo)
    {
        var files = new PlanFiles { PlanFile = PlanFilePath(plan.PlanId) };
        PlanFile.Write(plan, files.PlanFile);
        if (copyTo != null && !PathUtil.SamePath(copyTo, files.PlanFile))
        {
            PlanFile.Write(plan, copyTo);
            files.CopyFile = copyTo;
        }
        files.ReportFile = Path.Combine(ReportsDir, "plan-" + plan.PlanId + ".md");
        Directory.CreateDirectory(ReportsDir);
        File.WriteAllText(files.ReportFile, PlanReport.ToMarkdown(plan), new UTF8Encoding(false));
        return files;
    }

    /// <summary>Writes a sync or a rollback as Markdown; returns the path.</summary>
    public string SaveReport(SyncReport report, bool rollback)
    {
        Directory.CreateDirectory(ReportsDir);
        var kind = rollback ? "rollback" : "sync";
        var file = Path.Combine(ReportsDir, kind + "-" + report.PlanId + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".md");
        File.WriteAllText(file, SyncReportText.ToMarkdown(report, "Super Tia " + kind + " of plan " + report.PlanId), new UTF8Encoding(false));
        return file;
    }

    /// <summary>
    /// The plan with this id ("yyyyMMdd-HHmmss"), or the plan in the file with this path.
    /// FileNotFoundException when there is none; InvalidDataException when it is not a usable plan.
    /// </summary>
    public SyncPlan LoadPlan(string idOrFile)
    {
        var file = Path.GetFullPath(idOrFile);
        if (!File.Exists(file) && PlanFile.IsPlanId(idOrFile)) file = PlanFilePath(idOrFile);
        return PlanFile.Read(file);
    }

    /// <summary>
    /// Every plan under state\plans that has a backup of a sync, newest first (by the time in its id). Plans that
    /// were never synced, and files that cannot be read, are left out. A journal that cannot be read does not hide
    /// the other PLCs. A plan of which a second copy lies under state\plans (the plan command can write one with
    /// --out) is listed once, by its own file.
    /// </summary>
    public IReadOnlyList<SyncRecord> ListSyncs()
    {
        var result = new List<SyncRecord>();
        if (!Directory.Exists(PlansDir)) return result;
        var plans = new Dictionary<string, (string File, SyncPlan Plan)>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.GetFiles(PlansDir, "*.json"))
        {
            SyncPlan plan;
            try { plan = PlanFile.Read(file); }
            catch (Exception ex) when (IsUnreadable(ex)) { continue; }
            var own = string.Equals(Path.GetFileName(file), plan.PlanId + ".json", StringComparison.OrdinalIgnoreCase);
            if (!plans.TryGetValue(plan.PlanId, out var known) || own) plans[plan.PlanId] = (file, plan);
        }
        foreach (var entry in plans.Values.OrderByDescending(pair => pair.Plan.PlanId, StringComparer.OrdinalIgnoreCase))
        {
            var file = entry.File;
            var plan = entry.Plan;
            var plcs = new List<SyncRecordPlc>();
            foreach (var plc in plan.TargetPlcs)
            {
                var folder = BackupJournal.Folder(BackupsDir, plan.PlanId, plc);
                if (!File.Exists(BackupJournal.FileIn(folder))) continue;
                try
                {
                    var journal = BackupJournal.Load(folder);
                    plcs.Add(new SyncRecordPlc
                    {
                        Plc = journal.Plc, SyncedUtc = journal.SyncedUtc, RolledBackUtc = journal.RolledBackUtc,
                        RollbackStartedUtc = journal.RollbackStartedUtc, RollbackNote = journal.RollbackNote,
                        BackupDir = folder, Operations = journal.Entries.Count
                    });
                }
                catch (Exception ex) when (IsUnreadable(ex)) { }
            }
            if (plcs.Count == 0) continue;
            result.Add(new SyncRecord
            {
                PlanId = plan.PlanId, PlanFile = file, ProjectPath = plan.ProjectPath, CreatedUtc = plan.CreatedUtc, SourcePlc = plan.SourcePlc,
                Targets = plan.TargetPlcs, Plcs = plcs
            });
        }
        return result;
    }

    private static bool IsUnreadable(Exception ex) =>
        ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException;
}
