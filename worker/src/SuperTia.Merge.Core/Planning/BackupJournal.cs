using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SuperTia.Merge.Planning;

/// <summary>
/// What a sync changed on one PLC and what it needs to undo it: state/backups/&lt;plan id&gt;/&lt;plc&gt;/backup.json.
/// It is written before the first write, so that a sync that is interrupted can still be undone with the rollback command.
/// </summary>
public sealed class BackupJournal
{
    public const string FileName = "backup.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public string PlanId { get; set; } = "";
    public string Plc { get; set; } = "";
    public string ProjectPath { get; set; } = "";

    /// <summary>When the journal was written, which is before the first write to this PLC.</summary>
    public string CreatedUtc { get; set; } = "";

    /// <summary>When every operation of this PLC was done; empty while the sync is running or when it did not get that far.</summary>
    public string SyncedUtc { get; set; } = "";

    /// <summary>When a rollback (the automatic one of a sync, or the rollback command) finished restoring this PLC; empty when none did.</summary>
    public string RolledBackUtc { get; set; } = "";

    /// <summary>When a rollback started to write to this PLC. It is written before the first write of the rollback.</summary>
    public string RollbackStartedUtc { get; set; } = "";

    /// <summary>Set when a rollback had nothing to restore because the sync was no longer in the project.</summary>
    public string RollbackNote { get; set; } = "";

    /// <summary>
    /// Compile errors the PLC had before the sync, in objects that were not compiled. Only known when the
    /// target had such objects and was compiled first; 0 means "none". After a rollback the PLC has these
    /// errors again, and they are not the rollback's fault.
    /// </summary>
    public int ErrorsBeforeSync { get; set; }
    public List<string> ErrorsBeforeSyncLines { get; set; } = new();

    /// <summary>Block groups, type groups and tag tables the sync created because an object needed them.</summary>
    public List<CreatedContainer> CreatedContainers { get; set; } = new();

    public List<BackupEntry> Entries { get; set; } = new();

    [JsonIgnore]
    public bool WasRolledBack => RolledBackUtc.Length > 0;

    /// <summary>
    /// True when a rollback began to restore this PLC and nothing says that it finished: the PLC is then
    /// partly restored, and the next rollback continues it.
    /// </summary>
    [JsonIgnore]
    public bool RollbackInterrupted => RollbackStartedUtc.Length > 0 && RolledBackUtc.Length == 0;

    public static string Folder(string backupRoot, string planId, string plc) =>
        Path.Combine(backupRoot, planId, SafeName(plc));

    /// <summary>The file is what makes the folder a backup: before it exists nothing was written to the PLC.</summary>
    public static string FileIn(string folder) => Path.Combine(folder, FileName);

    /// <summary>PLC names are valid file names already (PLF-02A-PLC); this only replaces the characters a file name may not hold.</summary>
    public static string SafeName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name;
    }

    public void Save(string folder)
    {
        Directory.CreateDirectory(folder);
        var path = FileIn(folder);
        // Written through a temporary file: a journal on disk is either the old one or the new one, never half of one.
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Options) + Environment.NewLine, new UTF8Encoding(false));
        if (File.Exists(path)) File.Delete(path);
        File.Move(temp, path);
    }

    public static BackupJournal Load(string folder)
    {
        var path = FileIn(folder);
        if (!File.Exists(path))
            throw new FileNotFoundException("No backup journal in " + folder + ": " + FileName + " is missing.", path);
        BackupJournal journal;
        try
        {
            journal = JsonSerializer.Deserialize<BackupJournal>(File.ReadAllText(path), Options) ?? new BackupJournal();
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(path + " is not a backup journal: " + ex.Message);
        }
        journal.PlanId ??= "";
        journal.Plc ??= "";
        journal.ProjectPath ??= "";
        journal.CreatedUtc ??= "";
        journal.SyncedUtc ??= "";
        journal.RolledBackUtc ??= "";
        journal.RollbackStartedUtc ??= "";
        journal.RollbackNote ??= "";
        journal.ErrorsBeforeSyncLines ??= new List<string>();
        journal.CreatedContainers ??= new List<CreatedContainer>();
        journal.Entries ??= new List<BackupEntry>();
        try
        {
            foreach (var entry in journal.Entries) entry.Normalize();
            foreach (var container in journal.CreatedContainers)
            {
                container.Kind ??= "";
                container.GroupPath ??= "";
                container.Name ??= "";
            }
        }
        catch (NullReferenceException)
        {
            // Null where an entry, a container or a comment belongs: a hand edited the file. It is no backup journal,
            // like a file that is no JSON.
            throw new InvalidDataException(path + " is not a backup journal: something is missing where the file has null.");
        }
        return journal;
    }

    /// <summary>Every backup journal under the backup folder of a plan: one per PLC that the sync started to write to.</summary>
    public static List<BackupJournal> LoadAll(string backupRoot, string planId)
    {
        var root = Path.Combine(backupRoot, planId);
        var result = new List<BackupJournal>();
        if (!Directory.Exists(root)) return result;
        foreach (var dir in Directory.GetDirectories(root).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(FileIn(dir))) continue;
            try { result.Add(Load(dir)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                // A journal that cannot be read is left out; PlanStore.ListSyncs reports such a PLC as not backed up.
            }
        }
        return result;
    }
}

public sealed class CreatedContainer
{
    public CreatedContainer()
    {
        Kind = "";
        Name = "";
    }

    public CreatedContainer(string kind, string groupPath, string name)
    {
        Kind = kind;
        GroupPath = groupPath;
        Name = name;
    }

    /// <summary>BlockGroup, TypeGroup, TagTableGroup or TagTable.</summary>
    public string Kind { get; set; }

    /// <summary>Path of the parent group; empty for the root.</summary>
    public string GroupPath { get; set; } = "";

    public string Name { get; set; }

    /// <summary>True when a rollback dealt with it (deleted it, or found that it is not empty and must stay).</summary>
    public bool RollbackDone { get; set; }
}

/// <summary>One object of the plan as the sync found it in the target, and as it left it.</summary>
public sealed class BackupEntry
{
    public PlanOperationKind Kind { get; set; }

    /// <summary>Name of the object in the source and after the sync.</summary>
    public string Name { get; set; } = "";

    /// <summary>Name in the target before the sync when it differs in letter case only.</summary>
    public string TargetName { get; set; } = "";

    /// <summary>True when the sync created the object: rollback deletes it.</summary>
    public bool Created { get; set; }

    /// <summary>
    /// True when the sync copied the object the way TIA Portal copies (through a master copy) instead of importing
    /// it from a file: TIA Portal's compare then shows it as identical to the object it came from, which after an
    /// import it does not. False in the journals of older versions, where everything was imported.
    /// </summary>
    public bool CopiedLikeTiaPortal { get; set; }

    /// <summary>
    /// True when the target already had the object in exactly this form before the sync, and the sync only copied it
    /// again. The undo leaves such an object as it is: its content is as before the sync, and importing its backup
    /// over the identical object is what TIA Portal refuses. False in the journals of older versions.
    /// </summary>
    public bool Same { get; set; }

    /// <summary>OB, FB, FC, GlobalDB or InstanceDB for blocks; empty otherwise.</summary>
    public string BlockType { get; set; } = "";

    /// <summary>
    /// True for an object the plan does not name but that changes with it: a DB that uses a replaced PLC data
    /// type, or an instance DB of a replaced FB. It is never written by the sync itself; it is only backed up,
    /// so that the rollback brings back its start values.
    /// </summary>
    public bool Indirect { get; set; }

    /// <summary>For an indirect entry: the PLC data type or FB the DB changes with.</summary>
    public string DependsOn { get; set; } = "";

    /// <summary>
    /// True when the sync started to carry out the operation. Written before the operation, so that it is also
    /// true when the run died in the middle of it. A rollback only guards entries that are applied: an object
    /// the sync never touched cannot have been changed by it.
    /// </summary>
    public bool Applied { get; set; }

    /// <summary>Group of the block or type in the target; for a tag or constant the group of its tag table.</summary>
    public string GroupPath { get; set; } = "";

    /// <summary>The tag table; empty for blocks and types.</summary>
    public string Table { get; set; } = "";

    /// <summary>The backup export, relative to the backup folder; empty when the object was created.</summary>
    public string File { get; set; } = "";

    /// <summary>File hash of the backup export.</summary>
    public string HashBefore { get; set; } = "";

    /// <summary>Modification date the block had in the target before the sync, as "yyyy-MM-dd HH:mm:ss". V18 does not allow putting it back after a rollback; it is kept for the record.</summary>
    public string ModifiedBefore { get; set; } = "";

    /// <summary>Logical hash of the object after the sync, as a later rollback checks that nothing changed since.</summary>
    public string HashAfter { get; set; } = "";

    /// <summary>Logical hash of the block or type after a rollback put the backup back; empty when no rollback completed.</summary>
    public string HashRestored { get; set; } = "";

    /// <summary>True when a rollback dealt with this entry (restored or deleted it); the next one skips it.</summary>
    public bool RollbackDone { get; set; }

    // Tags and constants are backed up by value: rollback sets these back.
    public string DataTypeBefore { get; set; } = "";
    public string AddressBefore { get; set; } = "";
    public string ValueBefore { get; set; } = "";
    public bool WritableBefore { get; set; } = true;
    public List<CommentText> CommentBefore { get; set; } = new();

    public string DataTypeAfter { get; set; } = "";
    public string AddressAfter { get; set; } = "";
    public string ValueAfter { get; set; } = "";
    public bool WritableAfter { get; set; } = true;
    public List<CommentText> CommentAfter { get; set; } = new();

    /// <summary>The name to look for in the target before the sync.</summary>
    [JsonIgnore]
    public string NameInTarget => TargetName.Length > 0 ? TargetName : Name;

    /// <summary>A block or a type: something that is backed up as an export file.</summary>
    [JsonIgnore]
    public bool IsFile => Kind == PlanOperationKind.ImportType || Kind == PlanOperationKind.ImportBlock;

    internal void Normalize()
    {
        Name ??= "";
        TargetName ??= "";
        BlockType ??= "";
        DependsOn ??= "";
        GroupPath ??= "";
        Table ??= "";
        File ??= "";
        HashBefore ??= "";
        ModifiedBefore ??= "";
        HashAfter ??= "";
        HashRestored ??= "";
        DataTypeBefore ??= "";
        AddressBefore ??= "";
        ValueBefore ??= "";
        CommentBefore ??= new List<CommentText>();
        foreach (var comment in CommentBefore) comment.Normalize();
        DataTypeAfter ??= "";
        AddressAfter ??= "";
        ValueAfter ??= "";
        CommentAfter ??= new List<CommentText>();
        foreach (var comment in CommentAfter) comment.Normalize();
    }
}

/// <summary>A comment text in one language.</summary>
public sealed class CommentText
{
    public CommentText() { }

    public CommentText(string culture, string text)
    {
        Culture = culture;
        Text = text;
    }

    /// <summary>Language of the text, for example "en-US".</summary>
    public string Culture { get; set; } = "";

    public string Text { get; set; } = "";

    internal void Normalize()
    {
        Culture ??= "";
        Text ??= "";
    }
}
