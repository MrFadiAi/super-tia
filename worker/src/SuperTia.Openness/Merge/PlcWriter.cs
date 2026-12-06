using System.Diagnostics;
using Siemens.Engineering;
using Siemens.Engineering.Compiler;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.Tags;
using Siemens.Engineering.SW.Types;
using SuperTia.Merge;
using SuperTia.Merge.Exports;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;

namespace SuperTia.Openness.Merge;

/// <summary>An operation on the PLC failed. The message says which one; the caller rolls the PLC back when that is possible.</summary>
public sealed class SyncOperationException : Exception
{
    public SyncOperationException(string message) : base(message) { }
}

/// <summary>The compile of a PLC: the counts, and one line per error at every depth of the result.</summary>
public sealed class CompileOutcome
{
    public int Errors { get; set; }
    public int Warnings { get; set; }
    public List<string> ErrorLines { get; set; } = new();
}

/// <summary>
/// Everything the sync and the rollback do to one PLC: find objects, back them up, copy blocks the way TIA Portal
/// copies them (or import them), write tags, delete what the sync created, compile and restore. Every change is
/// written to the backup journal before it is made, so that an interrupted sync can be undone.
/// </summary>
public sealed class PlcWriter
{
    private readonly PlcSoftware _software;
    private readonly string _backupDir;
    private readonly BackupJournal _journal;
    private readonly Action<string> _log;

    /// <summary>The master copies of the blocks and types the plan writes; null when they must be imported (a rollback, or the PLC with the change was not as when the plan was made).</summary>
    private readonly NativeCopier? _copier;

    private readonly Dictionary<PlanOperation, BackupEntry> _entries = new();
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "TiaMerge", Guid.NewGuid().ToString("N"));
    private int _fileNumber;

    public PlcWriter(PlcSoftware software, string backupDir, BackupJournal journal, Action<string> log, NativeCopier? copier = null)
    {
        _software = software;
        _backupDir = backupDir;
        _journal = journal;
        _log = log;
        _copier = copier;
    }

    // ---- finding objects and groups -----------------------------------------------------------------

    /// <summary>An object and the group it lives in.</summary>
    private sealed class Located<T>
    {
        public Located(T item, string groupPath, string table, object? group)
        {
            Item = item;
            GroupPath = groupPath;
            Table = table;
            Group = group;
        }

        public T Item { get; }

        /// <summary>Path of the block group or type group; for a tag or constant the group of its tag table.</summary>
        public string GroupPath { get; }

        /// <summary>The tag table; empty for blocks and types.</summary>
        public string Table { get; }

        /// <summary>
        /// The group the object lives in, as TIA Portal has it: a block group, a type group or a tag table group. The
        /// path alone cannot find it again when a group name contains a "/".
        /// </summary>
        public object? Group { get; }
    }

    public PlcBlock? FindBlock(string name) => LocateBlock(name)?.Item;

    public PlcType? FindType(string name) => LocateType(name)?.Item;

    private Located<PlcBlock>? LocateBlock(string name)
    {
        var stack = new Stack<KeyValuePair<string, PlcBlockGroup>>();
        stack.Push(new KeyValuePair<string, PlcBlockGroup>("", _software.BlockGroup));
        while (stack.Count > 0)
        {
            var pair = stack.Pop();
            foreach (var child in pair.Value.Groups) stack.Push(new KeyValuePair<string, PlcBlockGroup>(Join(pair.Key, child.Name), child));
            foreach (var block in pair.Value.Blocks)
            {
                if (Same(block.Name, name)) return new Located<PlcBlock>(block, pair.Key, "", pair.Value);
            }
        }
        return null;
    }

    private Located<PlcType>? LocateType(string name)
    {
        var stack = new Stack<KeyValuePair<string, PlcTypeGroup>>();
        stack.Push(new KeyValuePair<string, PlcTypeGroup>("", _software.TypeGroup));
        while (stack.Count > 0)
        {
            var pair = stack.Pop();
            foreach (var child in pair.Value.Groups) stack.Push(new KeyValuePair<string, PlcTypeGroup>(Join(pair.Key, child.Name), child));
            foreach (var type in pair.Value.Types)
            {
                if (Same(type.Name, name)) return new Located<PlcType>(type, pair.Key, "", pair.Value);
            }
        }
        return null;
    }

    /// <summary>Every block of the PLC, with its group.</summary>
    private IEnumerable<Located<PlcBlock>> AllBlocks()
    {
        var stack = new Stack<KeyValuePair<string, PlcBlockGroup>>();
        stack.Push(new KeyValuePair<string, PlcBlockGroup>("", _software.BlockGroup));
        while (stack.Count > 0)
        {
            var pair = stack.Pop();
            foreach (var child in pair.Value.Groups) stack.Push(new KeyValuePair<string, PlcBlockGroup>(Join(pair.Key, child.Name), child));
            foreach (var block in pair.Value.Blocks) yield return new Located<PlcBlock>(block, pair.Key, "", pair.Value);
        }
    }

    private IEnumerable<KeyValuePair<string, PlcTagTableGroup>> AllTableGroups()
    {
        var stack = new Stack<KeyValuePair<string, PlcTagTableGroup>>();
        stack.Push(new KeyValuePair<string, PlcTagTableGroup>("", _software.TagTableGroup));
        while (stack.Count > 0)
        {
            var pair = stack.Pop();
            yield return pair;
            foreach (var child in pair.Value.Groups) stack.Push(new KeyValuePair<string, PlcTagTableGroup>(Join(pair.Key, child.Name), child));
        }
    }

    private Located<PlcTag>? LocateTag(string name)
    {
        foreach (var pair in AllTableGroups())
        {
            foreach (var table in pair.Value.TagTables)
            {
                var tag = FirstNamed(table.Tags, t => t.Name, name);
                if (tag != null) return new Located<PlcTag>(tag, pair.Key, table.Name, pair.Value);
            }
        }
        return null;
    }

    private Located<PlcUserConstant>? LocateConstant(string name)
    {
        foreach (var pair in AllTableGroups())
        {
            foreach (var table in pair.Value.TagTables)
            {
                var constant = FirstNamed(table.UserConstants, c => c.Name, name);
                if (constant != null) return new Located<PlcUserConstant>(constant, pair.Key, table.Name, pair.Value);
            }
        }
        return null;
    }

    /// <summary>The block group at the path. Groups that do not exist are created and journalled (see GroupPath.At).</summary>
    public PlcBlockGroup BlockGroupAt(string path) => GroupPath.At<PlcBlockGroup>(path, _software.BlockGroup,
        (group, name) => FirstNamed(group.Groups, g => g.Name, name), (group, name) => group.Groups.Create(name),
        (parent, name) => Created("BlockGroup", parent, name));

    /// <summary>The type group at the path. Groups that do not exist are created and journalled (see GroupPath.At).</summary>
    public PlcTypeGroup TypeGroupAt(string path) => GroupPath.At<PlcTypeGroup>(path, _software.TypeGroup,
        (group, name) => FirstNamed(group.Groups, g => g.Name, name), (group, name) => group.Groups.Create(name),
        (parent, name) => Created("TypeGroup", parent, name));

    /// <summary>The tag table group at the path. Groups that do not exist are created and journalled (see GroupPath.At).</summary>
    public PlcTagTableGroup TagTableGroupAt(string path) => GroupPath.At<PlcTagTableGroup>(path, _software.TagTableGroup,
        (group, name) => FirstNamed(group.Groups, g => g.Name, name), (group, name) => group.Groups.Create(name),
        (parent, name) => Created("TagTableGroup", parent, name));

    /// <summary>
    /// The block group an operation writes to. When the target has the block, it is the group the block lives in, as
    /// TIA Portal has it (a path cannot find it again when a group name contains a "/"). For a new block they are the
    /// groups it has on the PLC with the change; without those, the group at the path of the plan. Groups that do not
    /// exist are made and journalled.
    /// </summary>
    private PlcBlockGroup BlockGroupFor(PlanOperation op)
    {
        if (LocateBlock(op.Name)?.Group is PlcBlockGroup existing) return existing;
        var names = _copier?.GroupNamesOf(op);
        return names == null ? BlockGroupAt(op.TargetGroupPath)
            : GroupPath.ByNames<PlcBlockGroup>(names, _software.BlockGroup, (group, name) => FirstNamed(group.Groups, g => g.Name, name),
                (group, name) => group.Groups.Create(name), (parent, name) => Created("BlockGroup", parent, name));
    }

    /// <summary>As <see cref="BlockGroupFor"/>, for a PLC data type.</summary>
    private PlcTypeGroup TypeGroupFor(PlanOperation op)
    {
        if (LocateType(op.Name)?.Group is PlcTypeGroup existing) return existing;
        var names = _copier?.GroupNamesOf(op);
        return names == null ? TypeGroupAt(op.TargetGroupPath)
            : GroupPath.ByNames<PlcTypeGroup>(names, _software.TypeGroup, (group, name) => FirstNamed(group.Groups, g => g.Name, name),
                (group, name) => group.Groups.Create(name), (parent, name) => Created("TypeGroup", parent, name));
    }

    /// <summary>The tag table in the group. The table is created and journalled when it does not exist.</summary>
    public PlcTagTable TagTableAt(string groupPath, string name)
    {
        var group = TagTableGroupAt(groupPath);
        var table = FirstNamed(group.TagTables, t => t.Name, name);
        if (table == null)
        {
            table = group.TagTables.Create(name);
            Created("TagTable", groupPath, name);
        }
        return table;
    }

    /// <summary>Puts a created group or table in the journal on disk before anything is put into it.</summary>
    private void Created(string kind, string parent, string name)
    {
        _journal.CreatedContainers.Add(new CreatedContainer(kind, parent, name));
        _journal.Save(_backupDir);
        Log("created " + kind + " " + Join(parent, name));
    }

    // ---- backup -------------------------------------------------------------------------------------

    /// <summary>
    /// Records what the target has now for an object the plan will write: an export of a block or type that is
    /// replaced, the values of a tag or constant that changes. Makes no change to the PLC. What the plan says
    /// about the object must be what the target has: the plan file could have been edited by hand.
    /// </summary>
    public void Backup(PlanOperation op)
    {
        if (op.TargetName.Length > 0 && !Same(op.TargetName, op.Name))
            throw new SyncOperationException("The plan names '" + op.TargetName + "' as the object that '" + op.Name + "' replaces; only a name that differs in letter case is allowed.");
        var entry = new BackupEntry
        {
            Kind = op.Kind, Name = op.Name, TargetName = op.TargetName, Created = op.Create, BlockType = op.BlockType,
            GroupPath = op.TargetGroupPath, Table = op.TargetTable, ModifiedBefore = op.TargetModified, Same = op.Same
        };
        switch (op.Kind)
        {
            case PlanOperationKind.ImportBlock:
            {
                var located = LocateBlock(op.Name);
                CheckFound(located != null, op, op.BlockType);
                if (located == null) break;
                // The block is imported, and after a rollback restored, where the plan says it lives.
                if (!Same(located.GroupPath, op.TargetGroupPath))
                    throw new SyncOperationException(op.BlockType + " '" + op.Name + "' lives in group '" + Group(located.GroupPath)
                        + "' in the target, not in '" + Group(op.TargetGroupPath) + "' as the plan says.");
                entry.GroupPath = located.GroupPath;
                entry.File = BackupFile("blocks", op.Name);
                entry.HashBefore = Export(located.Item, Path.Combine(_backupDir, entry.File));
                break;
            }
            case PlanOperationKind.ImportType:
            {
                var located = LocateType(op.Name);
                CheckFound(located != null, op, "UDT");
                if (located == null) break;
                if (!Same(located.GroupPath, op.TargetGroupPath))
                    throw new SyncOperationException("UDT '" + op.Name + "' lives in group '" + Group(located.GroupPath)
                        + "' in the target, not in '" + Group(op.TargetGroupPath) + "' as the plan says.");
                entry.GroupPath = located.GroupPath;
                entry.File = BackupFile("types", op.Name);
                entry.HashBefore = Export(located.Item, Path.Combine(_backupDir, entry.File));
                break;
            }
            case PlanOperationKind.UpsertTag:
            {
                entry.GroupPath = TableGroupPath(op.TargetGroupPath, op.TargetTable);
                var located = LocateTag(op.Name);
                entry.Created = located == null;
                if (located == null) break;
                CheckTable(located.GroupPath, located.Table, op, "tag");
                TagValues.Of(located.Item).WriteTo(entry, before: true);
                break;
            }
            case PlanOperationKind.UpsertConstant:
            {
                entry.GroupPath = TableGroupPath(op.TargetGroupPath, op.TargetTable);
                var located = LocateConstant(op.Name);
                entry.Created = located == null;
                if (located == null) break;
                CheckTable(located.GroupPath, located.Table, op, "constant");
                TagValues.Of(located.Item).WriteTo(entry, before: true);
                break;
            }
        }
        _journal.Entries.Add(entry);
        _entries[op] = entry;
    }

    /// <summary>
    /// Backs up a DB the plan does not name but that changes with it: a DB that uses a replaced PLC data type,
    /// or an instance DB of a replaced FB. The sync does not write it; the rollback puts it back, start values
    /// included.
    /// </summary>
    public void BackupDependent(string name, string dependsOn)
    {
        var located = LocateBlock(name) ?? throw new SyncOperationException("DB '" + name + "', which changes with '" + dependsOn + "', was not found in the target to back it up.");
        var entry = new BackupEntry
        {
            Kind = PlanOperationKind.ImportBlock, Name = name, BlockType = located.Item is InstanceDB ? "InstanceDB" : "GlobalDB",
            GroupPath = located.GroupPath, File = BackupFile("dependent", name), Indirect = true, DependsOn = dependsOn
        };
        entry.HashBefore = Export(located.Item, Path.Combine(_backupDir, entry.File));
        _journal.Entries.Add(entry);
        Log("backed up " + entry.BlockType + " " + name + ", which changes with " + dependsOn);
    }

    /// <summary>What the plan says about the object must be what the target has: the plan was checked for staleness, this is the last line.</summary>
    private static void CheckFound(bool found, PlanOperation op, string what)
    {
        if (op.Create && found) throw new SyncOperationException(what + " '" + op.Name + "' exists in the target although the plan creates it.");
        if (!op.Create && !found) throw new SyncOperationException(what + " '" + op.Name + "' is not in the target although the plan replaces it.");
    }

    /// <summary>The tag or constant is written, and after a rollback set back, in the table the plan names.</summary>
    private static void CheckTable(string locatedGroup, string locatedTable, PlanOperation op, string what)
    {
        var table = TablePath(locatedGroup, locatedTable);
        if (!Same(locatedTable, op.TargetTable) || !Same(locatedGroup, TableGroupPath(op.TargetGroupPath, op.TargetTable)))
            throw new SyncOperationException(char.ToUpper(what[0]) + what.Substring(1) + " '" + op.Name + "' lives in table '" + table
                + "' in the target, not in '" + op.TargetGroupPath + "' as the plan says.");
    }

    /// <summary>Writes the journal to disk. Called before the first write to the PLC.</summary>
    public void SaveJournal()
    {
        _journal.Save(_backupDir);
        Log("backup of " + _journal.Entries.Count(e => !e.Created) + " replaced object(s) is in " + _backupDir);
    }

    private string BackupFile(string folder, string name) =>
        folder + "/" + (++_fileNumber).ToString("00") + "-" + BackupJournal.SafeName(name) + ".xml";

    // ---- apply --------------------------------------------------------------------------------------

    /// <summary>Carries out one operation of the plan.</summary>
    public void Apply(PlanOperation op, string sourceFile, TagDef? tag, ConstantDef? constant)
    {
        var entry = _entries[op];
        // On disk before the operation: when the run dies in the middle of it, the journal says it may have been done.
        entry.Applied = true;
        _journal.Save(_backupDir);
        switch (op.Kind)
        {
            case PlanOperationKind.ImportType:
            case PlanOperationKind.ImportBlock:
                if (!CopyTheWayTiaPortalCopies(op)) ImportFromFile(op, sourceFile);
                break;
            case PlanOperationKind.UpsertTag:
                WriteTag(op, entry, tag ?? throw new SyncOperationException("No source values for tag '" + op.Name + "'."));
                break;
            case PlanOperationKind.UpsertConstant:
                WriteConstant(op, entry, constant ?? throw new SyncOperationException("No source values for constant '" + op.Name + "'."));
                break;
        }
        _journal.Save(_backupDir);
    }

    /// <summary>The object from the snapshot file, as the sync wrote blocks before TIA Portal's compare was looked into.</summary>
    private void ImportFromFile(PlanOperation op, string sourceFile)
    {
        if (op.Kind == PlanOperationKind.ImportType)
        {
            var imported = Import(TypeGroupFor(op).Types, sourceFile, "UDT " + op.Name);
            if (imported.Count == 0 || !Same(imported[0].Name, op.Name)) ThrowNotImported("UDT", op.Name);
            Log("imported UDT " + op.Name + (op.Create ? " (new)" : " over the target's version") + " into group " + Group(op.TargetGroupPath));
            return;
        }
        var blocks = Import(BlockGroupFor(op).Blocks, sourceFile, op.BlockType + " " + op.Name);
        if (blocks.Count == 0 || !Same(blocks[0].Name, op.Name)) ThrowNotImported(op.BlockType, op.Name);
        Log("imported " + op.BlockType + " " + op.Name + " (" + blocks[0].Number + (op.Create ? ", new" : ", over the target's version") + ") into group " + Group(op.TargetGroupPath));
    }

    /// <summary>
    /// Writes the block or PLC data type the way TIA Portal itself copies: the object on the target goes (when the
    /// plan replaces it), and the new one is made from the master copy of the object on the PLC with the change.
    /// TIA Portal's compare then calls it identical to that object. False when that did not work: nothing was
    /// changed, or the old object is gone; the import from the snapshot makes the object either way.
    /// An object that is only copied again never falls back to the import: the target already has it in the same
    /// form, and TIA Portal fails when a file is imported over a block that is already the same. Then the operation
    /// fails, and the rollback of this PLC puts the old object back from its backup when it was deleted.
    /// </summary>
    private bool CopyTheWayTiaPortalCopies(PlanOperation op)
    {
        var master = _copier?.Master(op);
        if (master == null)
        {
            if (op.Same) throw new SyncOperationException(What(op) + " can only be copied again the way TIA Portal copies, and TIA Portal made no master copy of it.");
            return false;
        }
        var what = What(op);
        try
        {
            if (op.Kind == PlanOperationKind.ImportType)
            {
                var types = TypeGroupFor(op).Types;
                LocateType(op.Name)?.Item.Delete();
                var type = types.CreateFrom(master);
                // The name is that of the object on the PLC with the change, in its letter case.
                if (!Same(type.Name, op.Name)) type.Name = op.Name;
                WrittenTheWayTiaPortalCopies(op);
                Log("copied UDT " + op.Name + (op.Create ? " (new)" : " over the target's version") + " into group " + Group(op.TargetGroupPath)
                    + ", the way TIA Portal copies, so that its compare shows it as identical");
                return true;
            }
            var blocks = BlockGroupFor(op).Blocks;
            LocateBlock(op.Name)?.Item.Delete();
            var block = blocks.CreateFrom(master);
            if (!Same(block.Name, op.Name)) block.Name = op.Name;
            WrittenTheWayTiaPortalCopies(op);
            Log("copied " + op.BlockType + " " + op.Name + " (" + block.Number + (op.Create ? ", new" : " over the target's version") + ") into group " + Group(op.TargetGroupPath)
                + ", the way TIA Portal copies, so that its compare shows it as identical");
            return true;
        }
        catch (Exception ex) when (CanRetry(ex))
        {
            if (op.Same)
                throw new SyncOperationException("copying " + what + " again the way TIA Portal copies did not work (" + Describe(ex) + "). An import does not do instead: the target already has it in the same form, and TIA Portal fails when a file is imported over a block that is already the same.");
            Log("copying " + what + " the way TIA Portal copies did not work (" + Describe(ex) + "); it is imported instead");
            return false;
        }
    }

    /// <summary>"UDT X" or "FC X": the object of an operation as a person names it.</summary>
    private static string What(PlanOperation op) =>
        (op.Kind == PlanOperationKind.ImportType ? "UDT " : op.BlockType + " ") + op.Name;

    private static void ThrowNotImported(string what, string name) =>
        throw new SyncOperationException(what + " '" + name + "' is not in the target after its import.");

    /// <summary>Notes in the journal how the object was written: the next plan must know whether TIA Portal's compare shows it as identical.</summary>
    private void WrittenTheWayTiaPortalCopies(PlanOperation op)
    {
        if (_entries.TryGetValue(op, out var entry)) entry.CopiedLikeTiaPortal = true;
    }

    /// <summary>
    /// Imports with ImportOptions.Override. TIA Portal refuses some imports that change structures (an FB whose
    /// interface grows, a UDT in use) unless structural changes are ignored; those are imported a second time
    /// with that option, which is what "yes, import anyway" means in the import dialog of TIA Portal.
    /// </summary>
    private IList<PlcBlock> Import(PlcBlockComposition blocks, string file, string what)
    {
        try
        {
            return blocks.Import(new FileInfo(file), ImportOptions.Override, SWImportOptions.None);
        }
        catch (Exception ex) when (CanRetry(ex))
        {
            Log("the import of " + what + " failed with the default options; importing again with IgnoreStructuralChanges: " + Describe(ex));
            return blocks.Import(new FileInfo(file), ImportOptions.Override, SWImportOptions.IgnoreStructuralChanges);
        }
    }

    private IList<PlcType> Import(PlcTypeComposition types, string file, string what)
    {
        try
        {
            return types.Import(new FileInfo(file), ImportOptions.Override, SWImportOptions.None);
        }
        catch (Exception ex) when (CanRetry(ex))
        {
            Log("the import of " + what + " failed with the default options; importing again with IgnoreStructuralChanges: " + Describe(ex));
            return types.Import(new FileInfo(file), ImportOptions.Override, SWImportOptions.IgnoreStructuralChanges);
        }
    }

    /// <summary>Only exceptions that say nothing about the state of the connection are worth a second attempt.</summary>
    private static bool CanRetry(Exception ex) =>
        !(ex is OutOfMemoryException || ex is StackOverflowException || ex is System.Threading.ThreadAbortException
            || ex is System.Runtime.Remoting.RemotingException || ex is ObjectDisposedException);

    private void WriteTag(PlanOperation op, BackupEntry entry, TagDef source)
    {
        var table = TagTableAt(entry.GroupPath, entry.Table);
        var tag = FirstNamed(table.Tags, t => t.Name, entry.NameInTarget);
        var created = tag == null;
        if (tag == null)
        {
            tag = table.Tags.Create(op.Name, source.DataType, source.Address);
            Log("created tag " + op.Name + " (" + source.DataType + " " + source.Address + ") in table " + TablePath(entry.GroupPath, entry.Table));
        }
        else
        {
            tag.LogicalAddress = source.Address;
            tag.DataTypeName = source.DataType;
            Log("changed tag " + op.Name + " to " + source.DataType + " " + source.Address);
        }
        tag.ExternalWritable = TagSet.Writable(source) == "true";
        WriteComment(tag.Comment, source.Comments, "tag " + op.Name);

        entry.Created = created;
        TagValues.Of(tag).WriteTo(entry, before: false);
    }

    private void WriteConstant(PlanOperation op, BackupEntry entry, ConstantDef source)
    {
        var table = TagTableAt(entry.GroupPath, entry.Table);
        var constant = FirstNamed(table.UserConstants, c => c.Name, entry.NameInTarget);
        var created = constant == null;
        if (constant == null)
        {
            constant = table.UserConstants.Create(op.Name, source.DataType, source.Value);
            Log("created constant " + op.Name + " (" + source.DataType + " := " + source.Value + ") in table " + TablePath(entry.GroupPath, entry.Table));
        }
        else
        {
            constant.Value = source.Value;
            constant.DataTypeName = source.DataType;
            Log("changed constant " + op.Name + " to " + source.DataType + " := " + source.Value);
        }
        WriteComment(constant.Comment, source.Comments, "constant " + op.Name);

        entry.Created = created;
        TagValues.Of(constant).WriteTo(entry, before: false);
    }

    /// <summary>
    /// Copies the comment texts of the source, language by language; an empty text in the source empties the
    /// comment of that language. In V18 a comment has one item per project language and items cannot be added,
    /// so a language the target does not have is reported and left out.
    /// </summary>
    private void WriteComment(MultilingualText comment, List<KeyValuePair<string, string>> texts, string what)
    {
        foreach (var text in texts)
        {
            MultilingualTextItem? item = null;
            foreach (var candidate in comment.Items)
            {
                if (string.Equals(TagValues.LanguageOf(candidate), text.Key, StringComparison.OrdinalIgnoreCase)) item = candidate;
            }
            if (item == null)
            {
                if (text.Value.Length > 0) Log("the comment of " + what + " in language " + text.Key + " was not written: this " + what + " has no such language");
                continue;
            }
            if (item.Text != text.Value) item.Text = text.Value;
        }
    }

    // ---- compile and compare ------------------------------------------------------------------------

    public CompileOutcome? CompileIfNeeded(bool compile) => compile ? Compile() : null;

    public CompileOutcome Compile()
    {
        var clock = Stopwatch.StartNew();
        var result = _software.GetService<ICompilable>().Compile();
        var lines = new List<string>();
        Collect(result.Messages, lines);
        var outcome = new CompileOutcome { Errors = result.ErrorCount, Warnings = result.WarningCount, ErrorLines = lines.Distinct().ToList() };
        Log("compile: " + result.State + ", " + outcome.Errors + " error(s), " + outcome.Warnings + " warning(s), " + clock.Elapsed.TotalSeconds.ToString("0.0") + " s");
        return outcome;
    }

    /// <summary>Every error at every depth of the compile result, as "path: description".</summary>
    private static void Collect(CompilerResultMessageComposition messages, List<string> lines)
    {
        foreach (CompilerResultMessage message in messages)
        {
            // The closing line "Compiling finished (errors: n; warnings: m)" is a summary, not an error.
            if (message.State == CompilerResultState.Error && !string.IsNullOrWhiteSpace(message.Description)
                && !message.Description.TrimStart().StartsWith("Compiling finished", StringComparison.OrdinalIgnoreCase))
                lines.Add((string.IsNullOrWhiteSpace(message.Path) ? "" : message.Path + ": ") + OneLine(message.Description));
            Collect(message.Messages, lines);
        }
    }

    /// <summary>
    /// The logical hash of the block or type as it is in the target now; empty when it cannot be exported
    /// because it is not compiled.
    /// </summary>
    public string CurrentHash(PlanOperationKind kind, string name) => CurrentHash(kind, name, Array.Empty<string>());

    /// <summary>
    /// As <see cref="CurrentHash(PlanOperationKind, string)"/>, next to the exports the hash is compared with
    /// (their files). TIA Portal does not always write the lines "AutoNumber" and "MemoryLayout" of a block, so
    /// a block can come out of its export without them while the export it is compared with has them. When
    /// nothing but those lines differs (the core hash is the same), the hash of that other export is returned, so
    /// that the comparison sees the same block.
    /// </summary>
    public string CurrentHash(PlanOperationKind kind, string name, params string[] comparedWith)
    {
        string? file = null;
        try
        {
            file = TempFile();
            var info = new FileInfo(file);
            if (kind == PlanOperationKind.ImportType) TiaExport.Export(LocateType(name)?.Item, info);
            else TiaExport.Export(LocateBlock(name)?.Item, info);
            if (!File.Exists(file)) return "";
            var current = ExportCanonical.Hash(file);
            foreach (var other in comparedWith)
            {
                if (other.Length == 0 || !File.Exists(other)) continue;
                var otherHash = ExportCanonical.Hash(other);
                if (string.Equals(current, otherHash, StringComparison.Ordinal)) return current;
                if (ExportCanonical.CoreHash(file) == ExportCanonical.CoreHash(other)) return otherHash;
            }
            return current;
        }
        catch (Exception ex) when (ex is EngineeringException || ex is InvalidOperationException || ex is IOException
            || ex is UnauthorizedAccessException || ex is System.Xml.XmlException)
        {
            return "";
        }
        finally
        {
            if (file != null) TryDelete(file);
        }
    }

    /// <summary>Instance DBs of the FB that the compile changed, compared with the export taken before the sync.</summary>
    public List<string> InstanceDbsUpdatedBy(string fbName)
    {
        var updated = new List<string>();
        foreach (var entry in _journal.Entries.Where(e => e.Indirect && e.BlockType == "InstanceDB" && Same(e.DependsOn, fbName)))
        {
            var block = LocateBlock(entry.Name)?.Item;
            if (block == null) continue;
            var backup = Path.Combine(_backupDir, entry.File.Replace('/', Path.DirectorySeparatorChar));
            var file = TempFile();
            try
            {
                TiaExport.Export(block, new FileInfo(file));
                if (Hashing.Sha256Hex(File.ReadAllBytes(file)) != Hashing.Sha256Hex(File.ReadAllBytes(backup))) updated.Add(entry.Name);
            }
            catch (Exception ex) when (ex is EngineeringException || ex is InvalidOperationException)
            {
                updated.Add(entry.Name + " (not compiled)");
            }
            finally { TryDelete(file); }
        }
        return updated;
    }

    /// <summary>How a tag (or constant) in the target differs from the values of the source after the sync.</summary>
    public List<string> TagDifferences(PlanOperation op, TagDef? tag, ConstantDef? constant)
    {
        if (tag != null)
        {
            var current = LocateTag(op.Name)?.Item;
            if (current == null) return new List<string> { op.Name + " is not in the target" };
            return TagValues.Of(current).DifferencesFrom(TagValues.Of(tag), tag: true, op.Name);
        }
        if (constant != null)
        {
            var current = LocateConstant(op.Name)?.Item;
            if (current == null) return new List<string> { op.Name + " is not in the target" };
            return TagValues.Of(current).DifferencesFrom(TagValues.Of(constant), tag: false, op.Name);
        }
        return new List<string> { op.Name + " has no source values" };
    }

    /// <summary>False when the tag or constant in the target is not as it was before the sync.</summary>
    public bool SameAsBefore(BackupEntry entry) => DifferencesWith(entry, TagValues.FromJournal(entry, before: true)).Count == 0;

    /// <summary>True when the block, type, tag or constant is in the target.</summary>
    public bool Exists(PlanOperationKind kind, string name)
    {
        switch (kind)
        {
            case PlanOperationKind.ImportType: return LocateType(name) != null;
            case PlanOperationKind.ImportBlock: return LocateBlock(name) != null;
            case PlanOperationKind.UpsertTag: return LocateTag(name) != null;
            default: return LocateConstant(name) != null;
        }
    }

    /// <summary>How a tag or constant in the target differs from what it was before the sync (after a rollback).</summary>
    public List<string> TagDifferences(BackupEntry entry) =>
        DifferencesWith(entry, TagValues.FromJournal(entry, before: true));

    /// <summary>False when the tag or constant in the target is not as the sync left it.</summary>
    public bool SameAsLeft(BackupEntry entry) => DifferencesWith(entry, TagValues.FromJournal(entry, before: false)).Count == 0;

    private List<string> DifferencesWith(BackupEntry entry, TagValues wanted)
    {
        if (entry.Kind == PlanOperationKind.UpsertTag)
        {
            var current = LocateTag(entry.Name)?.Item;
            return current == null ? new List<string> { entry.Name + " is not in the target" } : TagValues.Of(current).DifferencesFrom(wanted, tag: true, entry.Name);
        }
        var constant = LocateConstant(entry.Name)?.Item;
        return constant == null ? new List<string> { entry.Name + " is not in the target" } : TagValues.Of(constant).DifferencesFrom(wanted, tag: false, entry.Name);
    }

    /// <summary>Remembers the logical hash of every imported block and type, so that a later rollback can tell whether it changed since.</summary>
    public void RecordHashesAfter(IEnumerable<PlanOperation> operations)
    {
        foreach (var op in operations)
        {
            if (_entries.TryGetValue(op, out var entry) && (op.Kind == PlanOperationKind.ImportType || op.Kind == PlanOperationKind.ImportBlock))
                entry.HashAfter = CurrentHash(op.Kind, op.Name);
        }
    }

    // ---- restore ------------------------------------------------------------------------------------

    /// <summary>
    /// Undoes the sync on this PLC: objects the sync replaced are imported back from their backups, DBs that
    /// changed with them are imported back too, tags and constants get their old values, what the sync created
    /// is deleted, and groups and tables the sync created go when they are empty. Each step is marked in the
    /// journal when it is done, so that a rollback that is interrupted is continued and not started over.
    /// The caller compiles afterwards.
    /// </summary>
    public void Restore()
    {
        foreach (var entry in _journal.Entries.Where(e => !e.Created && !e.RollbackDone).ToList())
        {
            switch (entry.Kind)
            {
                case PlanOperationKind.ImportType:
                case PlanOperationKind.ImportBlock:
                    // An object that was only copied again was the same before the sync: there is nothing to put back. Its
                    // backup is not imported: that is an import over an identical object, which TIA Portal refuses (and a
                    // data type that was put back first makes the block look not compiled, so that it cannot be seen either).
                    if (entry.Same) Log(entry.Name + " was only copied again and is as before the sync: it is left as it is");
                    // The object can be as before the sync although the sync ran: the project was closed without saving.
                    else if (AlreadyAsBeforeTheSync(entry)) Log(entry.Name + " is already as it was before the sync");
                    else RestoreFile(entry);
                    break;
                case PlanOperationKind.UpsertTag:
                {
                    var tag = LocateTag(entry.Name)?.Item;
                    if (tag == null) throw new SyncOperationException("tag '" + entry.Name + "' is not in the target, so it could not be restored");
                    var before = TagValues.FromJournal(entry, before: true);
                    tag.LogicalAddress = before.Address;
                    tag.DataTypeName = before.DataType;
                    tag.ExternalWritable = before.Writable;
                    RestoreComment(tag.Comment, before.Comments);
                    Log("restored tag " + entry.Name);
                    break;
                }
                case PlanOperationKind.UpsertConstant:
                {
                    var constant = LocateConstant(entry.Name)?.Item;
                    if (constant == null) throw new SyncOperationException("constant '" + entry.Name + "' is not in the target, so it could not be restored");
                    var before = TagValues.FromJournal(entry, before: true);
                    constant.Value = before.Value;
                    constant.DataTypeName = before.DataType;
                    RestoreComment(constant.Comment, before.Comments);
                    Log("restored constant " + entry.Name);
                    break;
                }
            }
            entry.RollbackDone = true;
            _journal.Save(_backupDir);
        }

        // Everything that is deleted is looked up first: deleting while walking one of TIA Portal's collections
        // breaks the walk ("Collection was modified").
        foreach (var entry in _journal.Entries.Where(e => e.Created && !e.RollbackDone).Reverse().ToList())
        {
            var deleted = false;
            switch (entry.Kind)
            {
                case PlanOperationKind.ImportBlock:
                    foreach (var block in AllBlocks().Where(b => Same(b.Item.Name, entry.Name)).Select(b => b.Item).ToList()) { block.Delete(); deleted = true; }
                    break;
                case PlanOperationKind.ImportType:
                    foreach (var type in LocateAllTypes(entry.Name)) { type.Delete(); deleted = true; }
                    break;
                case PlanOperationKind.UpsertTag:
                    foreach (var tag in AllTags().Where(t => Same(t.Item.Name, entry.Name)).Select(t => t.Item).ToList()) { tag.Delete(); deleted = true; }
                    break;
                case PlanOperationKind.UpsertConstant:
                    foreach (var constant in AllConstants().Where(c => Same(c.Item.Name, entry.Name)).Select(c => c.Item).ToList()) { constant.Delete(); deleted = true; }
                    break;
            }
            entry.RollbackDone = true;
            _journal.Save(_backupDir);
            Log((deleted ? "deleted " : "did not find again ") + entry.Name + ", which the sync had created");
        }

        // Groups and tables the sync created go when they are empty. Something that was put into them later stays.
        foreach (var container in _journal.CreatedContainers.Where(c => !c.RollbackDone).Reverse().ToList())
        {
            var deleted = false;
            switch (container.Kind)
            {
                case "BlockGroup":
                    foreach (var group in FindNamed(BlockGroupAt(container.GroupPath).Groups, g => g.Name, container.Name).ToList())
                        if (group.Blocks.Count == 0 && group.Groups.Count == 0) { group.Delete(); deleted = true; }
                    break;
                case "TypeGroup":
                    foreach (var group in FindNamed(TypeGroupAt(container.GroupPath).Groups, g => g.Name, container.Name).ToList())
                        if (group.Types.Count == 0 && group.Groups.Count == 0) { group.Delete(); deleted = true; }
                    break;
                case "TagTableGroup":
                    foreach (var group in FindNamed(TagTableGroupAt(container.GroupPath).Groups, g => g.Name, container.Name).ToList())
                        if (group.TagTables.Count == 0 && group.Groups.Count == 0) { group.Delete(); deleted = true; }
                    break;
                case "TagTable":
                    foreach (var table in FindNamed(TagTableGroupAt(container.GroupPath).TagTables, t => t.Name, container.Name).ToList())
                        if (table.Tags.Count == 0 && table.UserConstants.Count == 0) { table.Delete(); deleted = true; }
                    break;
            }
            container.RollbackDone = true;
            Log((deleted ? "deleted the empty " : "kept the ") + container.Kind + " " + Join(container.GroupPath, container.Name) + ", which the sync had created");
        }
        _journal.Save(_backupDir);
    }

    private List<PlcType> LocateAllTypes(string name)
    {
        var stack = new Stack<PlcTypeGroup>();
        var result = new List<PlcType>();
        stack.Push(_software.TypeGroup);
        while (stack.Count > 0)
        {
            var group = stack.Pop();
            foreach (var child in group.Groups) stack.Push(child);
            foreach (var type in group.Types)
            {
                if (Same(type.Name, name)) result.Add(type);
            }
        }
        return result;
    }

    private IEnumerable<Located<PlcTag>> AllTags()
    {
        foreach (var pair in AllTableGroups())
        {
            foreach (var table in pair.Value.TagTables)
            {
                foreach (var tag in table.Tags) yield return new Located<PlcTag>(tag, pair.Key, table.Name, pair.Value);
            }
        }
    }

    private IEnumerable<Located<PlcUserConstant>> AllConstants()
    {
        foreach (var pair in AllTableGroups())
        {
            foreach (var table in pair.Value.TagTables)
            {
                foreach (var constant in table.UserConstants) yield return new Located<PlcUserConstant>(constant, pair.Key, table.Name, pair.Value);
            }
        }
    }

    /// <summary>True when the object in the target is logically the same as its backup.</summary>
    private bool AlreadyAsBeforeTheSync(BackupEntry entry)
    {
        try
        {
            var backup = Path.Combine(_backupDir, entry.File.Replace('/', Path.DirectorySeparatorChar));
            var current = CurrentHash(entry.Kind, entry.Name);
            return current.Length > 0 && string.Equals(current, ExportCanonical.Hash(backup), StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Xml.XmlException)
        {
            return false;
        }
    }

    /// <summary>Replaces an object with the export that was taken before the sync.</summary>
    private void RestoreFile(BackupEntry entry)
    {
        var file = Path.Combine(_backupDir, entry.File.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(file)) throw new SyncOperationException("The backup of '" + entry.Name + "' is missing (" + file + ").");
        // Into the group the object lives in now (the path of the journal cannot find it again when a group name has a "/").
        if (entry.Kind == PlanOperationKind.ImportType)
            (LocateType(entry.Name)?.Group as PlcTypeGroup ?? TypeGroupAt(entry.GroupPath)).Types.Import(new FileInfo(file), ImportOptions.Override, SWImportOptions.IgnoreStructuralChanges);
        else
            (LocateBlock(entry.Name)?.Group as PlcBlockGroup ?? BlockGroupAt(entry.GroupPath)).Blocks.Import(new FileInfo(file), ImportOptions.Override, SWImportOptions.IgnoreStructuralChanges);
        // A rollback restores by an import, also what the sync copied the way TIA Portal copies: from now on
        // TIA Portal's compare shows this object as different again, and the next plan may copy it again.
        entry.CopiedLikeTiaPortal = false;
        Log("restored " + entry.Name + " from its backup");
    }

    private static void RestoreComment(MultilingualText comment, List<CommentText> before)
    {
        foreach (var text in before)
        {
            foreach (var item in comment.Items)
            {
                if (string.Equals(TagValues.LanguageOf(item), text.Culture, StringComparison.OrdinalIgnoreCase) && item.Text != text.Text) item.Text = text.Text;
            }
        }
    }

    // ---- helpers ------------------------------------------------------------------------------------

    private string Export(PlcBlock block, string path) => Export(file => TiaExport.Export(block, file), path);
    private string Export(PlcType type, string path) => Export(file => TiaExport.Export(type, file), path);

    private string Export(Action<FileInfo> export, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path)) File.Delete(path);
        export(new FileInfo(path));
        return Hashing.Sha256Hex(File.ReadAllBytes(path));
    }

    private string TempFile()
    {
        Directory.CreateDirectory(_tempDir);
        return Path.Combine(_tempDir, Guid.NewGuid().ToString("N") + ".xml");
    }

    public void CleanUp()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
    }

    private static T? FirstNamed<T>(IEnumerable<T> items, Func<T, string?> nameOf, string name) where T : class
    {
        foreach (var item in items)
        {
            if (string.Equals(nameOf(item), name, StringComparison.OrdinalIgnoreCase)) return item;
        }
        return null;
    }

    private static IEnumerable<T> FindNamed<T>(IEnumerable<T> items, Func<T, string?> nameOf, string name) where T : class
    {
        foreach (var item in items)
        {
            if (string.Equals(nameOf(item), name, StringComparison.OrdinalIgnoreCase)) yield return item;
        }
    }

    private static IEnumerable<string> Parts(string path) =>
        path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()).Where(p => p.Length > 0);

    private static string Join(string parent, string name) => parent.Length == 0 ? name : parent + "/" + name;

    /// <summary>The path of a tag table: the group it is in and its name, or only its name when it is in the root.</summary>
    private static string TablePath(string groupPath, string table) => groupPath.Length == 0 ? table : groupPath + "/" + table;

    private static string Group(string path) => path.Length == 0 ? "(root group)" : path;

    private static bool Same(string? a, string? b) => string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);

    private void Log(string message) => _log(message);

    /// <summary>The messages of the exception chain, from the outer to the inner one, each once, on one line.</summary>
    public static string Describe(Exception exception)
    {
        var parts = new List<string>();
        for (var e = exception; e != null && !parts.Contains(e.Message); e = e.InnerException!) parts.Add(e.Message);
        return OneLine(string.Join(" <- ", parts));
    }

    private static string OneLine(string? text) => (text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();

    /// <summary>The group of the table in the path of a tag table: everything before the table's name.</summary>
    internal static string TableGroupPath(string tablePath, string table) =>
        tablePath.Length > table.Length ? tablePath.Substring(0, tablePath.Length - table.Length - 1) : "";
}

/// <summary>
/// The values of a tag or a constant, read from the target, from the source export or from a backup journal,
/// to compare them and to copy them from one to the other.
/// </summary>
internal sealed class TagValues
{
    public string DataType = "";
    public string Address = "";
    public string Value = "";
    public bool Writable = true;
    public List<CommentText> Comments = new();

    public static TagValues Of(PlcTag tag) => new()
    {
        DataType = tag.DataTypeName ?? "", Address = tag.LogicalAddress ?? "", Writable = tag.ExternalWritable,
        Comments = ReadComments(tag.Comment)
    };

    public static TagValues Of(PlcUserConstant constant) => new()
    {
        DataType = constant.DataTypeName ?? "", Value = constant.Value ?? "", Comments = ReadComments(constant.Comment)
    };

    public static TagValues Of(TagDef tag) => new()
    {
        DataType = tag.DataType, Address = tag.Address, Writable = TagSet.Writable(tag) == "true",
        Comments = tag.Comments.Select(c => new CommentText(c.Key, c.Value)).ToList()
    };

    public static TagValues Of(ConstantDef constant) => new()
    {
        DataType = constant.DataType, Value = constant.Value,
        Comments = constant.Comments.Select(c => new CommentText(c.Key, c.Value)).ToList()
    };

    /// <summary>The values a journal entry recorded before or after the sync.</summary>
    public static TagValues FromJournal(BackupEntry entry, bool before) => new()
    {
        DataType = before ? entry.DataTypeBefore : entry.DataTypeAfter,
        Address = before ? entry.AddressBefore : entry.AddressAfter,
        Value = before ? entry.ValueBefore : entry.ValueAfter,
        Writable = before ? entry.WritableBefore : entry.WritableAfter,
        Comments = (before ? entry.CommentBefore : entry.CommentAfter).Select(c => new CommentText(c.Culture, c.Text)).ToList()
    };

    /// <summary>Writes the values into a journal entry.</summary>
    public void WriteTo(BackupEntry entry, bool before)
    {
        if (before)
        {
            entry.DataTypeBefore = DataType;
            entry.AddressBefore = Address;
            entry.ValueBefore = Value;
            entry.WritableBefore = Writable;
            entry.CommentBefore = Comments;
        }
        else
        {
            entry.DataTypeAfter = DataType;
            entry.AddressAfter = Address;
            entry.ValueAfter = Value;
            entry.WritableAfter = Writable;
            entry.CommentAfter = Comments;
        }
    }

    private static List<CommentText> ReadComments(MultilingualText comment)
    {
        var result = new List<CommentText>();
        foreach (var item in comment.Items) result.Add(new CommentText(LanguageOf(item), item.Text ?? ""));
        return result;
    }

    public static string LanguageOf(MultilingualTextItem item)
    {
        try { return item.Language.Culture.Name; }
        catch (Exception ex) when (ex is EngineeringException || ex is NullReferenceException) { return ""; }
    }

    /// <summary>The lines in which the target (these values) is not as the wanted ones. A tag has an address and a writable flag, a constant a value.</summary>
    public List<string> DifferencesFrom(TagValues wanted, bool tag, string name)
    {
        var differences = new List<string>();
        var kind = tag ? "tag " : "constant ";
        if (!string.Equals(DataType, wanted.DataType, StringComparison.OrdinalIgnoreCase)) differences.Add(kind + name + ": data type " + DataType + " instead of " + wanted.DataType);
        if (tag)
        {
            if (Address != wanted.Address) differences.Add(kind + name + ": address " + Address + " instead of " + wanted.Address);
            if (Writable != wanted.Writable)
                differences.Add(kind + name + ": writable from outside " + Writable.ToString().ToLowerInvariant() + " instead of " + wanted.Writable.ToString().ToLowerInvariant());
        }
        else if (Value != wanted.Value) differences.Add(kind + name + ": value " + Value + " instead of " + wanted.Value);
        foreach (var text in wanted.Comments)
        {
            var has = Comments.FirstOrDefault(c => string.Equals(c.Culture, text.Culture, StringComparison.OrdinalIgnoreCase));
            // An empty wanted text empties the comment of that language, so it is a difference when the target has a text.
            // A language the target does not have is only a difference when there is a text for it.
            if (has == null ? text.Text.Length > 0 : has.Text != text.Text)
                differences.Add(kind + name + ": the comment in " + text.Culture + " is not as expected");
        }
        return differences;
    }
}
