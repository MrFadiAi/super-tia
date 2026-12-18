namespace SuperTia.Merge.Hmi;

/// <summary>
/// What the copy and the undo do on one panel. The real one talks to TIA Portal (TiaMerge.Openness); a test fakes it.
/// Everything is done by the name of a tag; the real panel keeps the TIA Portal objects it makes or touches
/// inside itself, so no name is looked up twice and a fresh tag table is used through its object, never by name
/// (on this TIA Portal a fresh table never becomes findable by name).
/// </summary>
public interface IHmiPanel
{
    /// <summary>True when the panel has a tag table with that name.</summary>
    bool HasTagTable(string name);

    /// <summary>True when the tag table has no tags.</summary>
    bool TagTableIsEmpty(string name);

    void CreateTagTable(string name);

    void DeleteTagTable(string name);

    /// <summary>True when the panel has a tag with that name. Only that is asked: no tag is read.</summary>
    bool HasTag(string name);

    /// <summary>The tag with that name as it is now; null when the panel has none.</summary>
    HmiTagInfo? FindTag(string name);

    /// <summary>Makes a tag in its tag table.</summary>
    void CreateTag(string name, string table);

    /// <summary>Sets on the tag what differs from what it must be, in the order TIA Portal needs.</summary>
    void MakeLike(string name, HmiTagInfo wanted);

    void DeleteTag(string name);
}

/// <summary>TIA Portal refused or failed something on a panel.</summary>
public sealed class HmiPanelException : Exception
{
    public HmiPanelException(string message, bool portalGone = false, Exception? inner = null) : base(message, inner)
    {
        PortalGone = portalGone;
    }

    /// <summary>
    /// True when TIA Portal stopped answering (its instance is gone). Then nothing more can be written, to no
    /// panel, and nothing can be put back: the copy stops and the journals say what was written.
    /// </summary>
    public bool PortalGone { get; }
}

/// <summary>
/// A panel could not be copied to as planned. Its message is for the user and says whether the panel is as it
/// was before the copy.
/// </summary>
public sealed class HmiPanelFailedException : Exception
{
    public HmiPanelFailedException(string message, bool putBackCompletely = true) : base(message)
    {
        PutBackCompletely = putBackCompletely;
    }

    /// <summary>
    /// False when the panel still holds something of the copy. What is left keeps its Done in the journal of the
    /// panel, so that "Undo an earlier copy" can put it back.
    /// </summary>
    public bool PutBackCompletely { get; }
}

/// <summary>
/// Makes and changes the tags of one panel the way the plan says, reads them back, and puts a panel back.
/// This class decides and the panel does, so every path is tested with a fake panel: also those a live test
/// cannot make happen (a TIA Portal that stops answering, a journal that cannot be written, a tag TIA Portal
/// will not let go on the way back).
/// The order of writing is the law of V18 (measured on the project copy, 2026-11-27): the connection first, then
/// the access mode and the PLC tag; the data type follows from the PLC tag. The panel knows that order.
/// </summary>
public static class HmiPanelCopy
{
    private const string DefaultTable = "Default tag table";

    /// <summary>
    /// Writes the journal of the panel, makes a missing tag table, makes and changes the tags, and reads every
    /// touched tag back. When anything fails, the panel is put back and a <see cref="HmiPanelFailedException"/>
    /// says why and whether that went completely. When the journal cannot be written before the first write, that
    /// is the exception and nothing is written to the panel. When TIA Portal stops answering, a
    /// <see cref="HmiPanelException"/> with <see cref="HmiPanelException.PortalGone"/> goes out and nothing more
    /// is written to any panel.
    /// </summary>
    public static void Apply(IHmiPanel panel, HmiPlan plan, HmiPlanTarget target, IHmiJournalStore store, Action<string> log, Action<HmiCopyPhase> phase)
    {
        var journal = HmiJournal.For(plan, target);
        journal.StartedUtc = Now();
        // The journal is on disk before anything is written to the panel.
        store.SaveJournal(journal);
        try
        {
            foreach (var table in target.Operations.Select(o => TableOf(o.Wanted)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (panel.HasTagTable(table)) continue;
                panel.CreateTagTable(table);
                journal.CreatedTables.Add(table);
                store.SaveJournal(journal);
                log("  made the tag table " + table);
            }
            phase(HmiCopyPhase.Making);
            for (var i = 0; i < target.Operations.Count; i++)
            {
                var operation = target.Operations[i];
                log("  " + (operation.Create ? "make " : "change ") + operation.Name);
                if (operation.Create) panel.CreateTag(operation.Name, TableOf(operation.Wanted));
                else if (!panel.HasTag(operation.Name)) throw new HmiPanelException("the tag " + operation.Name + " is not on the panel any more");
                // The tag is touched from here on. The journal says so before anything is set on it: a tag that is
                // made but not finished (TIA Portal refused its PLC tag) must go when the panel is put back.
                journal.Entries[i].Done = true;
                store.SaveJournal(journal);
                panel.MakeLike(operation.Name, operation.Wanted);
            }
            phase(HmiCopyPhase.CheckingPanel);
            var problems = Check(panel, target.Operations);
            if (problems.Count > 0) throw new HmiPanelException("the check after the copy found " + string.Join("; ", problems));
            journal.SyncedUtc = Now();
            store.SaveJournal(journal);
        }
        catch (HmiPanelException ex) when (ex.PortalGone)
        {
            // TIA Portal stopped answering while this panel was written. Nothing can be put back now. The journal
            // says which tags were made, so that "Undo an earlier copy" can put them back.
            SaveQuietly(journal, store, log);
            throw;
        }
        catch (Exception ex)
        {
            log("  it did not work on this panel: " + Reason(ex));
            log("  putting the panel back as it was ...");
            // When TIA Portal stops answering while the panel is put back, that exception goes out from here.
            // Every tag was written by this copy a moment ago: it goes back without asking whether it was changed since.
            var left = PutTagsBack(panel, target, journal, store, log, justCopied: true);
            var complete = left.Count == 0;
            if (complete)
            {
                journal.PutBackUtc = Now();
                log("  the panel is as it was before the copy.");
            }
            else
            {
                // What is still on the panel keeps its Done in the journal: the panel can be put back with "Undo an earlier copy".
                foreach (var problem in left) log("  NOT PUT BACK: " + problem);
            }
            throw new HmiPanelFailedException(Reason(ex)
                + (complete ? "" : " The panel could not be put back completely: " + Sentence(left))
                + SaveQuietly(journal, store, log), complete);
        }
    }

    /// <summary>
    /// Puts a panel back from the journal of its copy: the tags the copy made go, the changed tags get their old
    /// values, and every tag is read back and must be as it was before the copy. What is not, is a
    /// <see cref="HmiPanelFailedException"/>: a tag that was changed in TIA Portal after the copy, a tag TIA Portal
    /// does not let go, or a tag that is not as it was after all. Such a tag is left alone, named, and stays in the
    /// journal as still to do.
    /// </summary>
    public static void Undo(IHmiPanel panel, HmiPlanTarget target, HmiJournal journal, IHmiJournalStore store, Action<string> log)
    {
        var left = PutTagsBack(panel, target, journal, store, log, justCopied: false);
        if (left.Count > 0)
        {
            foreach (var problem in left) log("  NOT PUT BACK: " + problem);
            throw new HmiPanelFailedException("not everything could be put back: " + Sentence(left), putBackCompletely: false);
        }
        journal.UndoneUtc = Now();
        try
        {
            store.SaveJournal(journal);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            throw new HmiPanelFailedException("the panel is put back, but its journal could not be updated, so it stays in the list of earlier copies: "
                + ex.Message.TrimEnd('.') + ".");
        }
    }

    /// <summary>Every touched tag read back: what is not as its source.</summary>
    public static List<string> Check(IHmiPanel panel, IReadOnlyList<HmiTagOperation> operations)
    {
        var problems = new List<string>();
        foreach (var operation in operations)
        {
            var tag = panel.FindTag(operation.Name);
            if (tag == null)
            {
                problems.Add(operation.Name + " is not on the panel");
                continue;
            }
            var differences = HmiTagCompare.Differences(operation.Wanted, tag, operation.Wanted.Connection);
            if (differences.Count > 0) problems.Add(operation.Name + ": " + Describe(differences));
        }
        return problems;
    }

    /// <summary>
    /// The tags the copy made go, the changed tags get their old values. The last tag first, as the copy made them.
    /// Right after the copy (justCopied) every tag is as the copy wrote it a moment ago and simply goes back;
    /// later, a tag that is no longer as the copy left it is left alone and named. Then what this undo did is read
    /// back: a tag it removed must be gone, a tag it put back must be as it was before the copy. What is not (or
    /// what TIA Portal refused) stays Done in the journal, so that a later undo tries it again. The journal is kept
    /// up to date as far as that goes (when that fails, the undo can simply be done again: a tag that is already put
    /// back is left as it is).
    /// </summary>
    private static List<string> PutTagsBack(IHmiPanel panel, HmiPlanTarget target, HmiJournal journal, IHmiJournalStore store, Action<string> log, bool justCopied)
    {
        var left = new List<string>();
        var removed = new List<HmiJournalEntry>();
        var restored = new List<HmiJournalEntry>();
        for (var i = journal.Entries.Count - 1; i >= 0; i--)
        {
            var entry = journal.Entries[i];
            if (!entry.Done) continue;
            string? named = null;
            var went = Try(() =>
            {
                var tag = panel.FindTag(entry.Name);
                if (entry.Created)
                {
                    if (tag == null) return;
                    panel.DeleteTag(entry.Name);
                    log("  removed " + entry.Name);
                    removed.Add(entry);
                    return;
                }
                if (tag == null)
                {
                    named = entry.Name + " is not there any more";
                    return;
                }
                var changedSince = justCopied ? new List<string>() : entry.Changes
                    .Where(c => Value(tag, c.Property) != c.After && Value(tag, c.Property) != c.Before).Select(c => c.Property).ToList();
                if (changedSince.Count > 0)
                {
                    named = entry.Name + " was changed after the copy (" + string.Join(", ", changedSince) + ")";
                    return;
                }
                var before = tag.Clone();
                foreach (var change in entry.Changes) HmiTagCompare.Apply(before, change.Property, change.Before);
                panel.MakeLike(entry.Name, before);
                log("  put back " + entry.Name);
                restored.Add(entry);
            }, out var refused);
            if (!went)
            {
                // TIA Portal refused to put this tag back or to read it. It stays as it is, keeps its Done and is named.
                left.Add(entry.Name + " could not be put back: " + refused);
                continue;
            }
            if (named != null)
            {
                left.Add(named);
                continue;
            }
            entry.Done = false;
            TrySave(journal, store);
        }
        // A tag table the copy made goes when it is empty now.
        for (var i = journal.CreatedTables.Count - 1; i >= 0; i--)
        {
            var table = journal.CreatedTables[i];
            var deleted = false;
            var gone = Try(() =>
            {
                // A table that is not empty stays (somebody put tags in it), and stays in the journal.
                if (!panel.HasTagTable(table) || !panel.TagTableIsEmpty(table)) return;
                panel.DeleteTagTable(table);
                deleted = true;
                log("  removed the empty tag table " + table);
            }, out var refused);
            if (gone && deleted) journal.CreatedTables.RemoveAt(i);
            else if (!gone) left.Add("the tag table " + table + " could not be removed: " + refused);
        }
        // Read back what this undo did. (A tag left alone above keeps its Done and is named already.)
        foreach (var entry in removed)
        {
            var read = Try(() =>
            {
                if (panel.FindTag(entry.Name) == null) return;
                entry.Done = true;
                left.Add(entry.Name + " is still on the panel");
            }, out var refused);
            if (read) continue;
            entry.Done = true;
            left.Add(entry.Name + " could not be read back: " + refused);
        }
        foreach (var entry in restored)
        {
            // Only what the copy changed can be checked: what somebody did with the tag otherwise is not its doing.
            var before = target.Operations.FirstOrDefault(o => string.Equals(o.Name, entry.Name, StringComparison.OrdinalIgnoreCase))?.Before;
            var read = Try(() =>
            {
                var tag = panel.FindTag(entry.Name);
                if (tag == null || before == null) return;
                var differences = HmiTagCompare.Differences(before, tag, before.Connection);
                if (differences.Count == 0) return;
                entry.Done = true;
                left.Add(entry.Name + " is not as it was before the copy: " + Describe(differences));
            }, out var refused);
            if (read) continue;
            entry.Done = true;
            left.Add(entry.Name + " could not be read back: " + refused);
        }
        TrySave(journal, store);
        return left;
    }

    /// <summary>
    /// Does one step of putting back. A TIA Portal that stopped answering goes out at once; any other failure of
    /// this step is caught and given as the reason (the last line of what TIA Portal said).
    /// </summary>
    private static bool Try(Action step, out string refused)
    {
        try
        {
            step();
            refused = "";
            return true;
        }
        catch (HmiPanelException ex) when (ex.PortalGone)
        {
            throw;
        }
        catch (Exception fail)
        {
            refused = Reason(fail);
            return false;
        }
    }

    private static void TrySave(HmiJournal journal, IHmiJournalStore store)
    {
        try
        {
            store.SaveJournal(journal);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            // Said when the journal is saved again at the end.
        }
    }

    /// <summary>Saves the journal once more. When that fails it says so in the log and gives the sentence for the user.</summary>
    private static string SaveQuietly(HmiJournal journal, IHmiJournalStore store, Action<string> log)
    {
        try
        {
            store.SaveJournal(journal);
            return "";
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            log("  THE JOURNAL OF THIS PANEL COULD NOT BE WRITTEN: " + ex.Message);
            return " Its journal could not be updated (" + ex.Message.TrimEnd('.') + ").";
        }
    }

    /// <summary>What is still on the panel, as one sentence with one full stop.</summary>
    private static string Sentence(List<string> left) => string.Join("; ", left.Select(item => item.TrimEnd('.'))) + ".";

    private static string Describe(List<HmiPropertyChange> differences) =>
        string.Join(", ", differences.Select(d => d.Property + " is " + Quoted(d.Old) + " instead of " + Quoted(d.New)));

    private static string Quoted(string value) => value.Length == 0 ? "empty" : "'" + value + "'";

    private static string Value(HmiTagInfo tag, string property) =>
        property == "Connection" ? tag.Connection
        : property.StartsWith("Comment:", StringComparison.Ordinal) && tag.Comment.TryGetValue(property.Substring(8), out var text) ? text
        : property.StartsWith("Comment:", StringComparison.Ordinal) ? ""
        : tag.Get(property);

    private static string TableOf(HmiTagInfo tag) => tag.Table.Length > 0 ? tag.Table : DefaultTable;

    private static string Now() => DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");

    /// <summary>The reason of a failure as a person needs it: the last line of what TIA Portal said, without its stack.</summary>
    private static string Reason(Exception ex)
    {
        var inner = ex;
        while (inner.InnerException != null) inner = inner.InnerException;
        return HmiRefusal.LastLine(inner.Message.Length > 0 ? inner.Message : ex.Message);
    }
}
