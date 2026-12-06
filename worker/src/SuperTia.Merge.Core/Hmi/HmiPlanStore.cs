using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using SuperTia.Merge.Window;

namespace SuperTia.Merge.Hmi;

/// <summary>One property TiaMerge wrote on a tag of a panel: what it was and what it made of it.</summary>
public sealed class HmiChangeRecord
{
    public string Property { get; set; } = "";
    public string Before { get; set; } = "";
    public string After { get; set; } = "";
    public bool Done { get; set; }
}

/// <summary>One tag TiaMerge made or changed on a panel.</summary>
public sealed class HmiJournalEntry
{
    public string Name { get; set; } = "";
    public bool Created { get; set; }
    public bool Done { get; set; }
    public List<HmiChangeRecord> Changes { get; set; } = new();
}

/// <summary>
/// What the copy did to one panel. It is on disk before the first write to that panel, so that a copy that is
/// interrupted can still be undone as far as it got.
/// </summary>
public sealed class HmiJournal
{
    public string PlanId { get; set; } = "";
    public string ProjectPath { get; set; } = "";
    public string Source { get; set; } = "";
    public string Hmi { get; set; } = "";
    public List<string> CreatedTables { get; set; } = new();
    public List<HmiJournalEntry> Entries { get; set; } = new();
    public string StartedUtc { get; set; } = "";
    public string SyncedUtc { get; set; } = "";
    public string PutBackUtc { get; set; } = "";
    public string UndoneUtc { get; set; } = "";

    /// <summary>The journal of one target of a plan, before anything is written.</summary>
    public static HmiJournal For(HmiPlan plan, HmiPlanTarget target)
    {
        var journal = new HmiJournal { PlanId = plan.PlanId, ProjectPath = plan.ProjectPath, Source = plan.Source, Hmi = target.Hmi };
        foreach (var operation in target.Operations)
        {
            var entry = new HmiJournalEntry { Name = operation.Name, Created = operation.Create };
            if (operation.Create)
            {
                foreach (var property in HmiTagProperties.Compared(operation.Wanted))
                    entry.Changes.Add(new HmiChangeRecord { Property = property, Before = "", After = operation.Wanted.Get(property) });
                foreach (var language in operation.Wanted.Comment.Keys)
                    entry.Changes.Add(new HmiChangeRecord { Property = "Comment:" + language, Before = "", After = operation.Wanted.Comment[language] });
            }
            else
                foreach (var change in operation.Changes)
                    entry.Changes.Add(new HmiChangeRecord { Property = change.Property, Before = change.Old, After = change.New });
            journal.Entries.Add(entry);
        }
        return journal;
    }

    /// <summary>
    /// True when the copy wrote to this panel and nothing put it back since: it can still be undone. Also a copy
    /// that was interrupted (TIA Portal closed, the window closed): what it wrote is in the journal.
    /// </summary>
    public bool CanUndo => (Entries.Any(e => e.Done) || CreatedTables.Count > 0) && UndoneUtc.Length == 0 && PutBackUtc.Length == 0;

    /// <summary>One line for a person.</summary>
    public string State
    {
        get
        {
            if (UndoneUtc.Length > 0) return "undone at " + WindowFlow.When(UndoneUtc);
            if (PutBackUtc.Length > 0) return "put back at " + WindowFlow.When(PutBackUtc) + ": nothing of the copy is left on this panel";
            if (SyncedUtc.Length > 0) return "copied at " + WindowFlow.When(SyncedUtc);
            return StartedUtc.Length > 0
                ? "interrupted at " + WindowFlow.When(StartedUtc) + ((Entries.Any(e => e.Done) || CreatedTables.Count > 0)
                    ? ": the copy began and did not finish on this panel"
                    : ": the copy began and wrote nothing to this panel")
                : "not written";
        }
    }
}

/// <summary>One panel of an earlier copy, as its journal tells it.</summary>
public sealed class HmiRecordPanel
{
    public string Hmi { get; set; } = "";
    public bool CanUndo { get; set; }
    public string State { get; set; } = "";
}

/// <summary>An earlier copy of HMI tags: a plan with the journals of the panels it wrote to.</summary>
public sealed class HmiRecord
{
    public string PlanId { get; set; } = "";
    public string ProjectPath { get; set; } = "";
    public string CreatedUtc { get; set; } = "";
    public string Source { get; set; } = "";
    public IReadOnlyList<string> Targets { get; set; } = Array.Empty<string>();
    public IReadOnlyList<HmiRecordPanel> Panels { get; set; } = Array.Empty<HmiRecordPanel>();
}

/// <summary>Where the journal of a panel is written, before anything is written to that panel.</summary>
public interface IHmiJournalStore
{
    void SaveJournal(HmiJournal journal);
}

/// <summary>The plans and journals of the HMI tag copies, under state\hmi-plans.</summary>
public sealed class HmiPlanStore : IHmiJournalStore
{
    public const string PlanFileName = "plan.json";

    private static readonly Regex PlanIdPattern = new(@"^\d{8}-\d{6}(-\d+)?$", RegexOptions.Compiled);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public HmiPlanStore(string stateDir) => Root = Path.Combine(Path.GetFullPath(stateDir), "hmi-plans");

    public string Root { get; }

    /// <summary>A plan id that is the time now, with a number behind it when that time exists already.</summary>
    public string NewPlanId()
    {
        Directory.CreateDirectory(Root);
        var now = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var id = now;
        for (var count = 1; Directory.Exists(PlanFolder(id)); count++) id = now + "-" + (count + 1);
        return id;
    }

    public string PlanFolder(string planId)
    {
        if (!PlanIdPattern.IsMatch(planId)) throw new ArgumentException("Not a plan id: '" + planId + "'.");
        return Path.Combine(Root, planId);
    }

    public void SavePlan(HmiPlan plan)
    {
        var folder = PlanFolder(plan.PlanId);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, PlanFileName), JsonSerializer.Serialize(plan, JsonOptions) + Environment.NewLine, new System.Text.UTF8Encoding(false));
    }

    /// <summary>Throws <see cref="InvalidDataException"/> when there is no such plan.</summary>
    public HmiPlan LoadPlan(string planId)
    {
        var file = Path.Combine(PlanFolder(planId), PlanFileName);
        if (!File.Exists(file)) throw new InvalidDataException("There is no HMI plan " + planId + " in " + Root + ".");
        return JsonSerializer.Deserialize<HmiPlan>(File.ReadAllText(file), JsonOptions) ?? throw new InvalidDataException(file + " is empty.");
    }

    public string JournalFolder(string planId) => PlanFolder(planId);

    public string JournalFile(string planId, string hmi) => Path.Combine(PlanFolder(planId), FileNameOf(hmi) + ".json");

    public bool HasJournal(string planId, string hmi) => File.Exists(JournalFile(planId, hmi));

    public void SaveJournal(HmiJournal journal)
    {
        var file = JournalFile(journal.PlanId, journal.Hmi);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(journal, JsonOptions) + Environment.NewLine, new System.Text.UTF8Encoding(false));
    }

    /// <summary>Throws <see cref="InvalidDataException"/> when the panel has no journal in that plan.</summary>
    public HmiJournal LoadJournal(string planId, string hmi)
    {
        var file = JournalFile(planId, hmi);
        if (!File.Exists(file)) throw new InvalidDataException("The HMI plan " + planId + " has no journal for " + hmi + ".");
        return JsonSerializer.Deserialize<HmiJournal>(File.ReadAllText(file), JsonOptions) ?? throw new InvalidDataException(file + " is empty.");
    }

    /// <summary>The earlier copies of a project, newest first, with what every panel's journal says.</summary>
    public IReadOnlyList<HmiRecord> List(string projectPath)
    {
        var records = new List<HmiRecord>();
        if (!Directory.Exists(Root)) return records;
        foreach (var folder in Directory.GetDirectories(Root).OrderBy(folder => Path.GetFileName(folder), StringComparer.OrdinalIgnoreCase).Reverse())
        {
            HmiPlan plan;
            try { plan = LoadPlan(Path.GetFileName(folder)); }
            catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException || ex is JsonException)
            {
                continue;
            }
            if (!string.Equals(plan.ProjectPath, projectPath, StringComparison.OrdinalIgnoreCase)) continue;
            var panels = new List<HmiRecordPanel>();
            foreach (var file in Directory.GetFiles(folder, "*.json"))
            {
                if (Path.GetFileName(file) == PlanFileName) continue;
                try
                {
                    var journal = JsonSerializer.Deserialize<HmiJournal>(File.ReadAllText(file), JsonOptions);
                    if (journal != null) panels.Add(new HmiRecordPanel { Hmi = journal.Hmi, CanUndo = journal.CanUndo, State = journal.State });
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException)
                {
                    // A journal that cannot be read says nothing; the plan still lists the panels it was made for.
                }
            }
            records.Add(new HmiRecord
            {
                PlanId = plan.PlanId, ProjectPath = plan.ProjectPath, CreatedUtc = plan.CreatedUtc, Source = plan.Source,
                Targets = plan.Targets.Select(t => t.Hmi).ToList(), Panels = panels.OrderBy(p => p.Hmi, StringComparer.OrdinalIgnoreCase).ToList()
            });
        }
        return records;
    }

    /// <summary>The name of a panel as a file can be named.</summary>
    public static string FileNameOf(string hmi)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return string.Concat(hmi.Select(ch => Array.IndexOf(invalid, ch) >= 0 ? '_' : ch));
    }
}
