using System.Xml;
using System.Xml.Linq;
using SuperTia.Merge.Config;
using SuperTia.Merge.Diff;
using SuperTia.Merge.Exports;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Planning;

/// <summary>
/// The plan for one target PLC, in two steps. <see cref="Prepare"/> does the work the object filter does not
/// change: the diff with its details, every operation with its warnings, the block numbers. <see cref="Build"/>
/// then keeps what the filter lets through and checks what depends on it. A prepared planner can be kept in a
/// <see cref="PlanCache"/> and built again for another filter.
/// </summary>
internal sealed partial class TargetPlanner
{
    private const int ValueLinesInWarning = 10;

    private readonly Snapshot _snapshot;
    private readonly string _sourcePlc;
    private readonly PlcInfo _target;
    private readonly FamilyConfig _family;
    private readonly FamilyVersions _versions;
    private readonly IImportHistory _history;
    private readonly ExportIndex _index;
    private readonly IReadOnlyList<ManifestEntry> _sourceEntries;
    private readonly IReadOnlyList<ManifestEntry> _targetEntries;
    private readonly List<ObjectDiff> _diffObjects = new();
    private bool _prepared;

    // What Prepare keeps for every Build: none of it depends on the object filter.
    // A line for LeftUntouched (a string) or an Item, in the order of the diff.
    private readonly List<object> _order = new();
    private readonly List<PlanOperation> _blockOperations = new();
    private readonly List<PlanOperation> _tagOperations = new();
    private readonly Dictionary<PlanOperation, List<PlanWarning>> _warnings = new();
    private readonly Dictionary<PlanOperation, PlanProblem> _numberProblems = new();
    private readonly Dictionary<PlanOperation, TagChange> _tagChanges = new();
    private readonly Dictionary<string, string> _instanceOf = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, XDocument> _documents = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DataDefinition> _definitions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<string>?> _references = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ProtectedObject> _protectedTags = new();
    private readonly List<PlanProblem> _tagTableProblems = new();
    private TagSet _targetTags = new();
    private PlanWarning? _notCompiled;
    /// <summary>He answered the question and uses a PLC whose objects cannot all be read:
    /// what the source cannot export is left out of the plan, without a problem (see Prepare).</summary>
    private readonly bool _acceptUnreadableSource;
    private string _fingerprint = "";

    /// <summary>The plan for one target PLC, with the acceptance of the question before a not-compiled source: what the source cannot export is left out without a problem.</summary>
    public TargetPlanner(Snapshot snapshot, string sourcePlc, PlcInfo target, FamilyConfig family,
        FamilyVersions versions, IImportHistory history, bool acceptUnreadableSource = false)
    {
        _snapshot = snapshot;
        _sourcePlc = sourcePlc;
        _target = target;
        _family = family;
        _versions = versions;
        _history = history;
        _acceptUnreadableSource = acceptUnreadableSource;
        _index = new ExportIndex(snapshot);
        _sourceEntries = snapshot.EntriesOf(sourcePlc);
        _targetEntries = snapshot.EntriesOf(target.Plc);
    }
    /// <summary>A block or type of the diff with everything the filter decides about it.</summary>
    private sealed class Item
    {
        public ObjectDiff Diff = new();

        /// <summary>True when the object goes to NotInScope when the filter leaves it out: it differs, and nothing else is done with it.</summary>
        public bool NotInScopeWhenLeftOut;

        /// <summary>True when the object differs only in the letter case of its name: it is left untouched, and named when it is in scope.</summary>
        public bool LetterCaseOnly;

        /// <summary>Set for exactly one of these, or none: what the plan does with the object.</summary>
        public PlanOperation? Operation;
        public ProtectedObject? ProtectedEntry;
        public PlanProblem? StructureProblem;
        public PlanProblem? Problem;
    }

    /// <summary>The work that is the same for every object filter. Reads every export of the diff once.</summary>
    private void Prepare()
    {
        _diffObjects.AddRange(Differ.Compare(_sourcePlc, _target.Plc, _snapshot, _family).Objects);
        foreach (var o in _diffObjects)
        {
            if (o.Ref.Equals(TagSummary.Ref)) continue;
            if (o.Category == DiffCategory.Extra)
            {
                // Nothing that existed before the sync is ever deleted.
                _order.Add(o.Ref.DisplayName + (IsInstanceDb(o.Description) ? " (instance DB)" : ""));
                continue;
            }
            var source = _sourceEntries.FirstOrDefault(e => e.Ref.Equals(o.Ref));
            if (source == null) continue;
            if (IsInstanceDb(source.BlockType))
            {
                // Instance DBs belong to their FB: the compile updates them. They are never imported.
                if (o.Category != DiffCategory.Same)
                    _order.Add(o.Ref.DisplayName + " (instance DB; instance DBs are never imported)");
                continue;
            }

            var item = new Item
            {
                Diff = o,
                NotInScopeWhenLeftOut = o.Category == DiffCategory.Changed || o.Category == DiffCategory.Missing || o.Category == DiffCategory.Relocated
            };
            var target = o.Category == DiffCategory.Missing ? null
                : _targetEntries.FirstOrDefault(e => e.Kind == source.Kind && string.Equals(e.Name, o.Ref.Name, StringComparison.OrdinalIgnoreCase));
            switch (o.Category)
            {
                case DiffCategory.Protected:
                    (item.ProtectedEntry, item.StructureProblem) = ProtectedOf(o, source, target, null);
                    break;
                case DiffCategory.Missing:
                    if (o.Protected)
                        item.ProtectedEntry = new ProtectedObject
                        {
                            Name = o.Ref.Name,
                            Changes = { "exists only in the source; not created because it is protected" }
                        };
                    else
                        item.Operation = Operation(o, source, null);
                    break;
                case DiffCategory.Relocated:
                    if (o.Protected)
                        (item.ProtectedEntry, item.StructureProblem) = ProtectedOf(o, source, target,
                            "lives in group '" + Group(o.TargetGroupPath) + "' in the target and in '" + Group(o.Ref.GroupPath) + "' in the source");
                    // The same content in another group: nothing is written, the group is not changed.
                    else if (target == null || target.EqualityHash != source.EqualityHash)
                        item.Operation = Operation(o, source, target);
                    break;
                case DiffCategory.Changed:
                    // The same content with another letter case in the name: an import would only renumber statement ids.
                    if (target != null && target.EqualityHash == source.EqualityHash) item.LetterCaseOnly = true;
                    else item.Operation = Operation(o, source, target);
                    break;
                case DiffCategory.Unexportable:
                    // Missing and unexportable come first in the diff; protected objects that cannot be compared land here too.
                    // With the acceptance (the question before a not-compiled PLC is used as the one with the change),
                    // what the source cannot export is left out without a problem: he confirmed that it is not copied.
                    if (o.Message.StartsWith("source:", StringComparison.Ordinal))
                    {
                        if (!_acceptUnreadableSource)
                            item.Problem = new PlanProblem { Kind = PlanProblemKind.InconsistentSource, ObjectName = o.Ref.Name, Message = SourceProblem(source) };
                    }
                    else if (o.Message.StartsWith("target:", StringComparison.Ordinal))
                    {
                        // A target that is only not compiled is not a problem: the sync compiles the target before
                        // it writes (the compile makes its blocks exportable, so the backup can be taken) and puts
                        // the PLC back when the change adds compile errors. The target's version cannot be shown,
                        // so the object is planned like a new one and the operation carries no target hash; the
                        // entry still knows the block's number, which keeps the number check quiet. Only a target
                        // whose version cannot be exported for another reason (know-how protected, the export
                        // failed) still holds the copy: there would be no backup of it to put back.
                        // A protected object is never written: an unreadable target version must not become a
                        // write. Without the check the plan carried a write to a protected object, and the sync
                        // refused the plan as a whole, which left a not-compiled DB_LIJN on one PLC blocking the
                        // roll-out of every other PLC. What the target has cannot be compared, so the entry says
                        // only that.
                        if (o.Protected)
                        {
                            item.ProtectedEntry = new ProtectedObject
                            {
                                Name = o.Ref.Name,
                                Changes =
                                {
                                    "the version in the target is not exported ("
                                        + (target != null ? ExportReasons.Describe(target) : "not exported")
                                        + "), so it cannot be compared; a protected object is never written",
                                },
                            };
                        }
                        else if (target != null && target.Status == ExportStatus.Inconsistent)
                            item.Operation = Operation(o, source, target);
                        else
                            item.Problem = new PlanProblem
                            {
                                Kind = PlanProblemKind.TargetNotExportable, ObjectName = o.Ref.Name,
                                Message = "the version in the target cannot be exported ("
                                    + (target != null ? ExportReasons.Describe(target) : "not exported") + "), so there is no backup for it. "
                                    + "Compile the target PLC in TIA Portal and make a new plan."
                            };
                    }
                    break;
            }
            _order.Add(item);
            if (item.Operation != null) _blockOperations.Add(item.Operation);
        }
        PrepareTags();
        AddOperationWarnings();
        CheckNumbers();
        var notCompiled = _targetEntries.Count(e => e.Status == ExportStatus.Inconsistent);
        if (notCompiled > 0)
            _notCompiled = new PlanWarning
            {
                Kind = PlanWarningKind.InconsistentTarget,
                Message = notCompiled + " object" + (notCompiled == 1 ? " is" : "s are") + " not compiled in the target. "
                    + (notCompiled == 1 ? "It is" : "They are") + " compiled together with the change; the sync rolls the PLC back only when the change adds compile errors."
            };
        _fingerprint = PlcFingerprint.Compute(_snapshot, _target.Plc);
    }

    /// <summary>
    /// The plan for this target with the object filter: every operation whose name matches one of only; all when only
    /// is empty. With copyAgain, the objects that are already the same but were imported are in the plan too, and
    /// what uses a PLC data type the plan replaces, except the names in notAgain.
    /// </summary>
    public PlanTarget Build(IReadOnlyList<string> only, bool copyAgain, IReadOnlyList<string> notAgain)
    {
        if (!_prepared)
        {
            Prepare();
            _prepared = true;
        }
        var result = new PlanTarget { Plc = _target.Plc, Device = _target.Device, Fingerprint = _fingerprint };
        var operations = new List<PlanOperation>();

        // 1. Blocks and types, in the order of the diff. What the filter leaves out is named in NotInScope.
        foreach (var entry in _order)
        {
            if (entry is string leftUntouched)
            {
                result.LeftUntouched.Add(leftUntouched);
                continue;
            }
            var item = (Item)entry;
            if (!InScope(item.Diff.Ref.Name, only))
            {
                if (item.NotInScopeWhenLeftOut) result.NotInScope.Add(item.Diff.Ref.DisplayName);
                continue;
            }
            if (item.LetterCaseOnly)
            {
                result.LeftUntouched.Add(item.Diff.Ref.DisplayName + " (differs only in the letter case of its name)");
                continue;
            }
            if (item.ProtectedEntry != null) result.Protected.Add(item.ProtectedEntry);
            if (item.StructureProblem != null) result.Problems.Add(item.StructureProblem);
            if (item.Problem != null) result.Problems.Add(item.Problem);
            if (item.Operation != null) operations.Add(item.Operation);
        }

        // 2. Tags and constants, in the order of their changes. A tag table that cannot be exported is a problem,
        //    and then no tag can be backed up or written.
        if (_tagTableProblems.Count > 0) result.Problems.AddRange(_tagTableProblems);
        else
        {
            result.Protected.AddRange(_protectedTags);
            foreach (var op in _tagOperations)
            {
                if (InScope(op.Name, only)) operations.Add(op);
                else result.NotInScope.Add(op.Name);
            }
        }

        // 2b. Objects that are already the same but were written here by an import: copied again.
        if (copyAgain) CopyAgain(operations, only, notAgain);

        // 3. What depends on which operations are in the plan.
        foreach (var op in operations)
            if (_numberProblems.TryGetValue(op, out var number)) result.Problems.Add(number);
        // An object that is only copied again is already there in the same form: it changes no number, structure or dependency.
        var changed = operations.Where(o => !o.Same).ToList();
        var needed = CheckDependencies(changed, only);
        CheckAddresses(result, operations);
        CheckDependents(result, changed);

        result.Operations = Order(operations);
        foreach (var op in result.Operations)
        {
            if (_warnings.TryGetValue(op, out var own)) result.Warnings.AddRange(own);
            if (needed.TryGetValue(op, out var uses)) result.Warnings.AddRange(uses);
        }
        if (_notCompiled != null) result.Warnings.Add(_notCompiled);
        return result;
    }

    private static bool InScope(string name, IReadOnlyList<string> only) => only.Count == 0 || only.Any(g => Glob.Matches(g, name));

    /// <summary>
    /// The objects the target already has in exactly the form of the PLC with the change, although TIA Portal's
    /// compare shows them as "different": the plan copies them again the way TIA Portal copies, which costs nothing
    /// (the content stays the same) and makes the compare say identical. Two kinds:
    /// - objects TiaMerge wrote there by an import;
    /// - blocks and PLC data types that use a PLC data type the plan replaces (measured on the project copy): a
    ///   compile that adapts them to the changed type gives them new dates on every PLC at its own time. They count
    ///   whatever was asked for with --only, because they belong to the type.
    /// Objects another operation already writes, protected objects, instance DBs and objects in another group are left out,
    /// and the names in notAgain (what the user unticked in the window).
    /// </summary>
    private void CopyAgain(List<PlanOperation> operations, IReadOnlyList<string> only, IReadOnlyList<string> notAgain)
    {
        var leftOut = new HashSet<string>(notAgain, StringComparer.OrdinalIgnoreCase);
        var written = new HashSet<string>(operations.Select(ObjectKey), StringComparer.OrdinalIgnoreCase);

        foreach (var source in _sourceEntries)
        {
            if (source.Kind == ObjectKind.TagTable || !source.IsExported || IsInstanceDb(source.BlockType)) continue;
            if (!InScope(source.Name, only)) continue;
            var target = SameOnTarget(source);
            if (target == null || !_history.WasWrittenByImport(_target.Plc, source.Kind == ObjectKind.Type ? PlanOperationKind.ImportType : PlanOperationKind.ImportBlock,
                    source.Name, target.EqualityHash)) continue;
            Add(source, target, "");
        }

        foreach (var type in operations.Where(o => o.Kind == PlanOperationKind.ImportType && !o.Same && !o.Create).ToList())
        {
            var (blocks, types) = Dependents.UsingType(_index, _target.Plc, type.Name);
            var users = blocks.Select(block => SourceOf(ObjectKind.Block, block.Name))
                .Concat(types.Select(other => SourceOf(ObjectKind.Type, other.Name)));
            foreach (var source in users)
            {
                if (source == null || leftOut.Contains(source.Name)) continue;
                var target = SameOnTarget(source);
                if (target != null) Add(source, target, type.Name);
            }
        }

        // The entry of the PLC with the change with that kind and name.
        ManifestEntry? SourceOf(ObjectKind kind, string name) =>
            _sourceEntries.FirstOrDefault(e => e.Kind == kind && string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));

        // The entry of the target with the same kind and name as the entry of the source, when it is exported there too.
        ManifestEntry? SameOnTarget(ManifestEntry source) =>
            _targetEntries.FirstOrDefault(e => e.Kind == source.Kind && string.Equals(e.Name, source.Name, StringComparison.OrdinalIgnoreCase) && e.IsExported);

        void Add(ManifestEntry source, ManifestEntry target, string because)
        {
            if (written.Contains(ObjectKey(source))) return;
            if (!source.IsExported || IsInstanceDb(source.BlockType) || _family.IsExcluded(source.Name) || _family.IsProtected(source.Name)) return;
            if (!string.Equals(target.EqualityHash, source.EqualityHash, StringComparison.Ordinal)
                || !string.Equals(target.GroupPath, source.GroupPath, StringComparison.OrdinalIgnoreCase)) return;
            written.Add(ObjectKey(source));
            operations.Add(new PlanOperation
            {
                Kind = source.Kind == ObjectKind.Type ? PlanOperationKind.ImportType : PlanOperationKind.ImportBlock,
                Name = source.Name,
                Create = false,
                BlockType = source.BlockType,
                Number = source.Number,
                Description = source.Kind == ObjectKind.Type ? "UDT"
                    : (source.Language.Length > 0 ? source.Language + " " : "") + source.BlockType + " " + source.Number,
                SourceHash = source.Hash,
                TargetHash = target.Hash,
                TargetGroupPath = target.GroupPath,
                SourceGroupPath = source.GroupPath,
                SourceModified = source.Modified,
                TargetModified = target.Modified,
                SourceVersionPlcs = _versions.Count(source.Kind, source.Name, source.EqualityHash),
                TargetVersionPlcs = _versions.Count(target.Kind, target.Name, target.EqualityHash),
                Same = true,
                SameBecause = because
            });
        }
    }

    private PlanOperation Operation(ObjectDiff o, ManifestEntry source, ManifestEntry? target) =>
        new()
        {
            Kind = source.Kind == ObjectKind.Type ? PlanOperationKind.ImportType : PlanOperationKind.ImportBlock,
            Name = source.Name,
            TargetName = o.TargetName,
            Create = target == null,
            BlockType = source.BlockType,
            Number = source.Number,
            Description = source.Kind == ObjectKind.Type ? "UDT"
                : (source.Language.Length > 0 ? source.Language + " " : "") + source.BlockType + " " + source.Number,
            SourceHash = source.Hash,
            TargetHash = target?.Hash ?? "",
            TargetGroupPath = target != null ? target.GroupPath : source.GroupPath,
            SourceGroupPath = source.GroupPath,
            SourceModified = source.Modified,
            TargetModified = target?.Modified ?? "",
            SourceVersionPlcs = _versions.Count(source.Kind, source.Name, source.EqualityHash),
            TargetVersionPlcs = target != null ? _versions.Count(target.Kind, target.Name, target.EqualityHash) : 0,
            Changes = o.Details
        };

    private string SourceProblem(ManifestEntry source)
    {
        switch (source.Status)
        {
            case ExportStatus.Inconsistent:
                return "'" + source.Name + "' is not compiled in the source, so it cannot be exported and imported. Compile the source PLC "
                    + _sourcePlc + " in TIA Portal and take a new snapshot.";
            case ExportStatus.Unsupported:
                return "'" + source.Name + "' is know-how protected in the source; it cannot be exported, so it cannot be rolled out."
                    + " Leave it out of the plan.";
            default:
                return "'" + source.Name + "' could not be exported from the source: " + ExportReasons.Describe(source);
        }
    }

    /// <summary>
    /// A protected object that differs. A protected DB may differ in values; that is what protection is for.
    /// A difference in structure needs a person, and is a problem of every plan that has the object in scope.
    /// </summary>
    private (ProtectedObject Entry, PlanProblem? Problem) ProtectedOf(ObjectDiff o, ManifestEntry source, ManifestEntry? target, string? note)
    {
        var entry = new ProtectedObject { Name = o.Ref.Name };
        if (note != null) entry.Changes.Add(note);
        entry.Changes.AddRange(o.Details);
        if (target == null) return (entry, null);
        if (source.Kind != ObjectKind.Type && source.BlockType != "GlobalDB") return (entry, null);
        MemberChange? structure;
        try
        {
            structure = DataDefinitionDiff.Classify(Definition(source), Definition(target))
                .FirstOrDefault(c => c.Kind == MemberChangeKind.Structure);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is XmlException || ex is InvalidDataException)
        {
            return (entry, null);
        }
        if (structure == null) return (entry, null);
        return (entry, new PlanProblem
        {
            Kind = PlanProblemKind.ProtectedStructure, ObjectName = o.Ref.Name,
            Message = "'" + o.Ref.Name + "' is protected and differs in structure, not only in values (" + structure.Line
                + "). The roll-out never writes it: change it by hand in the target, or in the source and in every target."
        });
    }

    private static bool IsInstanceDb(string blockType) => blockType == "InstanceDB";

    private static string Group(string path) => path.Length == 0 ? "(root group)" : path;
}
