using System.Text.Json;

namespace SuperTia.Merge.Planning;

/// <summary>
/// What TiaMerge itself imported into the PLCs. An Openness import stamps a block with the time of the import,
/// and V18 does not allow putting the old date back. A date that TiaMerge caused must not count as "someone
/// changed the target after the source" when the next plan is made.
/// </summary>
public interface IImportHistory
{
    /// <summary>True when a sync or a rollback of TiaMerge gave the PLC exactly this version of the block or type, however it was written.</summary>
    bool WasImported(string plc, PlanOperationKind kind, string name, string equalityHash);

    /// <summary>
    /// True when a sync or a rollback of TiaMerge gave the PLC this version by an import from a file. TIA Portal's
    /// compare shows such a block as "different" from the block it came from, although nothing differs.
    /// </summary>
    bool WasWrittenByImport(string plc, PlanOperationKind kind, string name, string equalityHash);
}

/// <summary>Nothing is known about earlier imports: every later modification date counts as a change.</summary>
public sealed class NoImportHistory : IImportHistory
{
    public bool WasImported(string plc, PlanOperationKind kind, string name, string equalityHash) => false;

    public bool WasWrittenByImport(string plc, PlanOperationKind kind, string name, string equalityHash) => false;
}

/// <summary>
/// Reads what TiaMerge imported from the backup journals under the backup folder: a journal that says the sync
/// completed names the version the PLC got, a journal that says the rollback completed names the version the
/// PLC got back. A journal that cannot be read proves nothing, and then the date counts as a change again.
/// </summary>
public sealed class JournalImportHistory : IImportHistory
{
    private readonly string _backupRoot;
    private readonly Dictionary<string, List<ImportedObject>> _byPlc = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _loaded = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    public JournalImportHistory(string backupRoot)
    {
        _backupRoot = backupRoot;
    }

    public bool WasImported(string plc, PlanOperationKind kind, string name, string equalityHash)
    {
        return Any(plc, kind, name, equalityHash, writtenByImportOnly: false);
    }

    public bool WasWrittenByImport(string plc, PlanOperationKind kind, string name, string equalityHash) =>
        Any(plc, kind, name, equalityHash, writtenByImportOnly: true);

    private bool Any(string plc, PlanOperationKind kind, string name, string equalityHash, bool writtenByImportOnly)
    {
        foreach (var imported in Imported(plc))
        {
            if (writtenByImportOnly && !imported.WrittenByImport) continue;
            if (imported.Kind == kind && string.Equals(imported.Name, name, StringComparison.OrdinalIgnoreCase)
                && imported.Hashes.Contains(equalityHash))
                return true;
        }
        return false;
    }

    private List<ImportedObject> Imported(string plc)
    {
        // The worker of the window and its window thread can ask for the same PLC at the same time: one loads, the other
        // waits, also while the journals of the PLC are read from disk. An exception from outside the catch below keeps
        // nothing: the next ask reads again, and throws again while the cause lasts.
        lock (_gate)
        {
            if (_loaded.Contains(plc)) return _byPlc.TryGetValue(plc, out var list) ? list : new List<ImportedObject>();
            var result = new List<ImportedObject>();
            if (Directory.Exists(_backupRoot))
            {
                foreach (var planFolder in Directory.GetDirectories(_backupRoot))
                {
                    var folder = Path.Combine(planFolder, BackupJournal.SafeName(plc));
                    if (!File.Exists(Path.Combine(folder, BackupJournal.FileName))) continue;
                    try
                    {
                        Add(result, BackupJournal.Load(folder));
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is JsonException)
                    {
                        // A journal that cannot be read is left out: its versions count as changed, which only costs a warning.
                    }
                }
            }
            // The list is complete now and is never changed again: another thread can go through it while this one goes on.
            _byPlc[plc] = result;
            _loaded.Add(plc);
            return result;
        }
    }

    private static void Add(List<ImportedObject> result, BackupJournal journal)
    {
        foreach (var entry in journal.Entries)
        {
            if (entry.Kind != PlanOperationKind.ImportType && entry.Kind != PlanOperationKind.ImportBlock) continue;
            // A journal names one version: what the PLC has now because of it. After a rollback that is the restored one.
            string hash;
            if (journal.WasRolledBack) hash = entry.HashRestored;
            else if (journal.SyncedUtc.Length > 0) hash = entry.HashAfter;
            else continue;
            if (hash.Length == 0) continue;
            result.Add(new ImportedObject(entry.Kind, entry.Name, hash, !entry.CopiedLikeTiaPortal));
        }
    }

    private sealed class ImportedObject
    {
        private readonly HashSet<string> _hashes = new(StringComparer.OrdinalIgnoreCase);

        public ImportedObject(PlanOperationKind kind, string name, string hash, bool writtenByImport)
        {
            Kind = kind;
            Name = name;
            WrittenByImport = writtenByImport;
            _hashes.Add(hash);
        }

        public PlanOperationKind Kind { get; }
        public string Name { get; }

        /// <summary>False when the sync copied the object the way TIA Portal copies.</summary>
        public bool WrittenByImport { get; }

        public HashSet<string> Hashes => _hashes;
    }
}
