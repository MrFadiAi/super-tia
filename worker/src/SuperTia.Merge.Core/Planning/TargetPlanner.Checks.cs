using System.Xml;
using System.Xml.Linq;
using SuperTia.Merge.Diff;
using SuperTia.Merge.Exports;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Planning;

/// <summary>The checks of the plan for one target: tags, warnings of an operation, and the problems.</summary>
internal sealed partial class TargetPlanner
{
    // ---- tags and constants ------------------------------------------------------------------------

    /// <summary>
    /// Every tag and constant that differs, as an operation. A tag table that cannot be exported is a problem:
    /// then no tag of the target can be backed up or written.
    /// </summary>
    private void PrepareTags()
    {
        var summary = _diffObjects.FirstOrDefault(o => o.Ref.Equals(TagSummary.Ref));
        if (summary == null) return;
        if (summary.Category == DiffCategory.Unexportable)
        {
            var source = Part(summary.Message, "source:");
            var target = Part(summary.Message, "target:");
            if (source.Length > 0)
                _tagTableProblems.Add(new PlanProblem
                {
                    Kind = PlanProblemKind.InconsistentSource, ObjectName = TagSummary.Name,
                    Message = "a tag table of the source cannot be exported (" + source + "). Compile the source PLC in TIA Portal and take a new snapshot."
                });
            if (target.Length > 0)
                _tagTableProblems.Add(new PlanProblem
                {
                    Kind = PlanProblemKind.TargetNotExportable, ObjectName = TagSummary.Name,
                    Message = "a tag table of the target cannot be exported (" + target
                        + "), so its tags cannot be backed up. Compile the target PLC in TIA Portal and make a new plan."
                });
            return;
        }

        var sourceTags = TagSetReader.ReadPlc(_snapshot, _sourcePlc, e => _family.IsExcluded(e.Name));
        _targetTags = TagSetReader.ReadPlc(_snapshot, _target.Plc, e => _family.IsExcluded(e.Name));
        foreach (var change in TagSetDiff.Changes(sourceTags, _targetTags))
        {
            // Tags only in the target are never deleted; a tag that only lives in another table is not a change.
            if (change.Kind == TagChangeKind.TagRemoved || change.Kind == TagChangeKind.ConstantRemoved) continue;
            if (!change.IsAdded && change.Changes.Count == 0) continue;

            if (IsProtected(change))
            {
                _protectedTags.Add(new ProtectedObject { Name = change.Name, Changes = change.Lines() });
                continue;
            }

            // A new tag goes to the table the target already has with that name, else to the table of the source.
            var sourceTable = FindTable(_sourceEntries, change.SourceTable);
            var targetTable = FindTable(_targetEntries, change.Table);
            var op = new PlanOperation
            {
                Kind = change.IsTag ? PlanOperationKind.UpsertTag : PlanOperationKind.UpsertConstant,
                Name = change.Name,
                Create = change.IsAdded,
                Description = change.IsTag ? change.DataType + " " + change.Address : change.DataType + " := " + change.Value,
                SourceHash = sourceTable?.Hash ?? "",
                TargetHash = change.IsAdded ? "" : targetTable?.Hash ?? "",
                SourceGroupPath = TablePath(sourceTable, change.SourceTable),
                TargetGroupPath = TablePath(targetTable ?? sourceTable, change.Table),
                TargetTable = change.Table,
                Changes = change.Lines()
            };
            _tagOperations.Add(op);
            _tagChanges[op] = change;
        }
    }

    private bool IsProtected(TagChange change) =>
        _family.IsProtected(change.Name) || _family.IsProtected(change.SourceTable) || _family.IsProtected(change.Table);

    private static ManifestEntry? FindTable(IReadOnlyList<ManifestEntry> entries, string table) =>
        entries.FirstOrDefault(e => e.Kind == ObjectKind.TagTable && string.Equals(e.Name, table, StringComparison.OrdinalIgnoreCase));

    private static string TablePath(ManifestEntry? table, string name) =>
        table == null || table.GroupPath.Length == 0 ? name : table.GroupPath + "/" + table.Name;

    /// <summary>The text after a marker up to the next marker: the "source:" or "target:" part of a message "source: ...; target: ...".</summary>
    private static string Part(string text, string marker)
    {
        var from = text.IndexOf(marker, StringComparison.Ordinal);
        if (from < 0) return "";
        from += marker.Length;
        var to = text.IndexOf("; ", from, StringComparison.Ordinal);
        return (to < 0 ? text.Substring(from) : text.Substring(from, to - from)).Trim();
    }

    // ---- warnings of one operation -------------------------------------------------------------------

    /// <summary>The warnings of every operation, blocks and types first and then tags and constants.</summary>
    private void AddOperationWarnings()
    {
        foreach (var op in _blockOperations)
        {
            var source = SourceOf(op);
            var own = op.TargetName.Length > 0 ? op.TargetName : op.Name;
            var target = op.Create ? null
                : _targetEntries.FirstOrDefault(e => e.Kind == source.Kind && string.Equals(e.Name, own, StringComparison.OrdinalIgnoreCase));
            if (!op.Create && target == null) continue;

            if (!op.Create && !string.Equals(op.SourceGroupPath, op.TargetGroupPath, StringComparison.OrdinalIgnoreCase))
                Add(op, new PlanWarning
                {
                    Kind = PlanWarningKind.Relocated, ObjectName = op.Name,
                    Message = "'" + op.Name + "' lives in group '" + Group(op.TargetGroupPath) + "' in the target and in group '"
                        + Group(op.SourceGroupPath) + "' in the source. It is replaced where it lives; the group is not changed."
                });

            if (target == null) continue;

            // A version TiaMerge imported itself carries the date of that import: that is not someone's later change.
            if (target.Modified.Length > 0 && source.Modified.Length > 0 && string.CompareOrdinal(target.Modified, source.Modified) > 0
                && !_history.WasImported(_target.Plc, op.Kind, op.Name, target.EqualityHash))
                Add(op, new PlanWarning
                {
                    Kind = PlanWarningKind.TargetNewer, ObjectName = op.Name,
                    Message = "the version in the target was modified later (" + target.Modified + ") than the version in the source ("
                        + source.Modified + "). The source may be behind: importing it replaces the newer change in the target."
                });

            var majority = _versions.Majority(source.Kind, source.Name);
            if (majority.Length > 0 && target.EqualityHash != majority && target.EqualityHash != source.EqualityHash)
            {
                var same = _versions.PlcsWith(source.Kind, source.Name, target.EqualityHash);
                var withMajority = _versions.PlcsWith(source.Kind, source.Name, majority).Count;
                // Versions are compared among the PLCs the snapshot holds; a snapshot of a few PLCs does not know the whole family.
                Add(op, new PlanWarning
                {
                    Kind = PlanWarningKind.UniqueTargetVariant, ObjectName = op.Name,
                    Message = "the target has a version of its own in this snapshot that "
                        + (same.Count == 1 ? "no other PLC in the snapshot has" : "only " + string.Join(", ", same) + " have")
                        + "; " + withMajority + " PLC" + (withMajority == 1 ? " has" : "s have") + " another version in the snapshot. Importing overwrites it."
                });
            }

            if (op.BlockType == "GlobalDB")
            {
                var values = ValueLines(source, target);
                if (values.Count > 0)
                    Add(op, new PlanWarning
                    {
                        Kind = PlanWarningKind.ValueChange, ObjectName = op.Name,
                        Message = "start values change: " + string.Join("; ", values.Take(ValueLinesInWarning))
                            + (values.Count > ValueLinesInWarning ? "; ... (" + (values.Count - ValueLinesInWarning) + " more, see the operation)" : "")
                    });
            }

            if (op.Kind == PlanOperationKind.ImportType)
            {
                // A DB that uses the data type changes with it, although the plan does not name the DB.
                var users = Dependents.DbsUsingType(_index, _target.Plc, op.Name);
                if (users.Count > 0)
                    Add(op, new PlanWarning
                    {
                        Kind = PlanWarningKind.ValueChange, ObjectName = op.Name,
                        Message = "the PLC data type changes, and " + Count(users.Count, "DB") + " of the target use" + (users.Count == 1 ? "s" : "") + " it ("
                            + string.Join(", ", users.Select(u => u.Name)) + "): members that disappear or get another data type lose their start value there."
                            + " A rollback restores these DBs from their backups."
                    });
            }

            if (op.BlockType == "FB" && InterfaceChanged(source, target))
            {
                var instances = Dependents.InstanceDbsOf(_index, _target.Plc, op.Name).Select(e => e.Name).ToList();
                Add(op, new PlanWarning
                {
                    Kind = PlanWarningKind.InstanceDbAffected, ObjectName = op.Name,
                    Message = "the interface of the FB changes; "
                        + (instances.Count == 0
                            ? "the target has no instance DB of this FB"
                            : "its instance DB" + (instances.Count == 1 ? " " : "s ") + string.Join(", ", instances) + " "
                              + (instances.Count == 1 ? "is" : "are") + " updated by the compile")
                        + ". Values of members that stay are kept; a member that disappears loses its value. A rollback restores these instance DBs from their backups."
                });
            }
        }

        foreach (var pair in _tagChanges)
        {
            var address = pair.Value.Changes.FirstOrDefault(c => c.Field == TagField.Address);
            if (address == null) continue;
            Add(pair.Key, new PlanWarning
            {
                Kind = PlanWarningKind.ValueChange, ObjectName = pair.Key.Name,
                Message = "the address of the tag changes: " + address.Target + " -> " + address.Source
            });
        }
    }

    private ManifestEntry SourceOf(PlanOperation op) =>
        _sourceEntries.FirstOrDefault(e => (op.Kind == PlanOperationKind.ImportType) == (e.Kind == ObjectKind.Type)
            && string.Equals(e.Name, op.Name, StringComparison.OrdinalIgnoreCase))
        ?? _sourceEntries.First(e => string.Equals(e.Hash, op.SourceHash, StringComparison.Ordinal));

    private List<string> ValueLines(ManifestEntry source, ManifestEntry target)
    {
        try
        {
            return DataDefinitionDiff.Classify(Definition(source), Definition(target))
                .Where(c => c.Kind == MemberChangeKind.Value).Select(c => c.Line.TrimStart('~', ' ')).ToList();
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is XmlException || ex is InvalidDataException)
        {
            return new List<string>();
        }
    }

    private bool InterfaceChanged(ManifestEntry source, ManifestEntry target)
    {
        try
        {
            return MemberDiff.Classify(
                InterfaceReader.Read(BlockExport.Interface(Document(source))),
                InterfaceReader.Read(BlockExport.Interface(Document(target)))).Count > 0;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is XmlException || ex is InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>The FB an instance DB export belongs to; empty when it cannot be read.</summary>
    private string InstanceOf(ManifestEntry instanceDb)
    {
        if (_instanceOf.TryGetValue(instanceDb.Name, out var known)) return known;
        var name = "";
        try
        {
            name = Definition(instanceDb).Header.Where(h => h.Key == "InstanceOfName").Select(h => h.Value).FirstOrDefault() ?? "";
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is XmlException || ex is InvalidDataException)
        {
            name = "";
        }
        _instanceOf[instanceDb.Name] = name;
        return name;
    }

    private DataDefinition Definition(ManifestEntry entry)
    {
        var path = _snapshot.ObjectPath(entry.Hash);
        if (!_definitions.TryGetValue(path, out var definition)) _definitions[path] = definition = DataDefinitionReader.Read(path);
        return definition;
    }

    private XDocument Document(ManifestEntry entry)
    {
        var path = _snapshot.ObjectPath(entry.Hash);
        if (!_documents.TryGetValue(path, out var document)) _documents[path] = document = XDocument.Load(path);
        return document;
    }

    private void Add(PlanOperation op, PlanWarning warning)
    {
        if (!_warnings.TryGetValue(op, out var own)) _warnings[op] = own = new List<PlanWarning>();
        own.Add(warning);
    }

    // ---- problems ----------------------------------------------------------------------------------

    private void CheckNumbers()
    {
        foreach (var op in _blockOperations)
        {
            var own = op.TargetName.Length > 0 ? op.TargetName : op.Name;
            var current = _targetEntries.FirstOrDefault(b => b.Kind == ObjectKind.Block && string.Equals(b.Name, own, StringComparison.OrdinalIgnoreCase));
            // A block that keeps its number cannot take another block's number.
            if (!op.Create && current != null && current.Number == op.Number) continue;
            var others = _targetEntries.Where(b => b.Kind == ObjectKind.Block && b.Number == op.Number
                && !string.Equals(b.Name, own, StringComparison.OrdinalIgnoreCase) && SameNumberSpace(b.BlockType, op.BlockType)).ToList();
            if (others.Count == 0) continue;
            _numberProblems[op] = new PlanProblem
            {
                Kind = PlanProblemKind.NumberInUse, ObjectName = op.Name,
                Message = "'" + op.Name + "' would get number " + op.Number + ", which "
                    + string.Join(" and ", others.Select(b => b.BlockType + " '" + b.Name + "'"))
                    + " has in the target" + (op.Create ? "" : " (the block has another number in the source)") + "."
            };
        }
    }

    private static bool SameNumberSpace(string a, string b) =>
        a == b || (a == "GlobalDB" && (b == "GlobalDB" || b == "InstanceDB")) || (b == "GlobalDB" && a == "InstanceDB");

    private void CheckAddresses(PlanTarget result, List<PlanOperation> operations)
    {
        // A tag that the plan moves frees its old address, so only tags outside the plan block an address.
        var planned = new HashSet<string>(operations.Where(o => o.Kind == PlanOperationKind.UpsertTag).Select(o => o.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var op in operations)
        {
            if (op.Kind != PlanOperationKind.UpsertTag) continue;
            var change = _tagChanges[op];
            if (!op.Create && change.Changes.All(c => c.Field != TagField.Address)) continue;
            var address = change.Address.Trim();
            var other = _targetTags.Tags.Values.FirstOrDefault(t => !planned.Contains(t.Name)
                && string.Equals(t.Address.Trim(), address, StringComparison.OrdinalIgnoreCase));
            if (other == null || address.Length == 0) continue;
            result.Problems.Add(new PlanProblem
            {
                Kind = PlanProblemKind.AddressInUse, ObjectName = op.Name,
                Message = "tag '" + op.Name + "' would get the address " + address + ", which tag '" + other.Name + "' (table "
                    + other.Table + ") has in the target."
            });
        }
    }

    /// <summary>
    /// Warnings that an imported block or type uses an object that differs in the target and is not in the plan.
    /// They depend on the object filter, so they are made for every plan and kept apart from the other warnings.
    /// </summary>
    private Dictionary<PlanOperation, List<PlanWarning>> CheckDependencies(List<PlanOperation> operations, IReadOnlyList<string> only)
    {
        var needed = new Dictionary<PlanOperation, List<PlanWarning>>();
        var inPlan = new HashSet<string>(operations.Select(ObjectKey), StringComparer.OrdinalIgnoreCase);
        foreach (var op in operations.Where(o => o.Kind == PlanOperationKind.ImportBlock || o.Kind == PlanOperationKind.ImportType))
        {
            if (!_references.TryGetValue(op.SourceHash, out var names))
            {
                try { names = BlockReferences.Read(_snapshot.ObjectPath(op.SourceHash)); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is XmlException || ex is InvalidDataException)
                {
                    names = null;
                }
                _references[op.SourceHash] = names;
            }
            if (names == null) continue;
            foreach (var name in names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
            {
                var used = SourceOf(name);
                if (used == null || inPlan.Contains(ObjectKey(used))) continue;
                var state = _diffObjects.FirstOrDefault(d => d.Ref.Kind == used.Kind && string.Equals(d.Ref.Name, used.Name, StringComparison.OrdinalIgnoreCase));
                if (state == null || !(state.Category == DiffCategory.Changed || state.Category == DiffCategory.Missing || state.Category == DiffCategory.Relocated)) continue;
                if (!needed.TryGetValue(op, out var list)) needed[op] = list = new List<PlanWarning>();
                list.Add(new PlanWarning
                {
                    Kind = PlanWarningKind.DependencyNotInPlan, ObjectName = op.Name, RelatedName = used.Name,
                    Message = "'" + op.Name + "' uses '" + used.Name + "' (" + (used.Kind == ObjectKind.Type ? "UDT" : used.BlockType) + "), which "
                        + (state.Category == DiffCategory.Missing ? "does not exist in the target" : "differs in the target")
                        + " and is not part of the plan" + (only.Count > 0 ? " (left out of the plan)" : "")
                        + ". The compile after the import shows whether " + op.Name + " needs it."
                });
            }
        }
        return needed;
    }

    /// <summary>
    /// DBs the plan does not name change with a replaced PLC data type or FB. The sync backs them up so that a
    /// rollback brings their start values back; one that cannot be exported cannot be backed up, so that blocks the plan.
    /// </summary>
    private void CheckDependents(PlanTarget result, List<PlanOperation> operations)
    {
        if (!operations.Any(o => !o.Create && (o.Kind == PlanOperationKind.ImportType || o.BlockType == "FB"))) return;
        var unknown = _targetEntries
            .Where(e => e.Kind == ObjectKind.Block && (e.BlockType == "GlobalDB" || e.BlockType == "InstanceDB") && !e.IsExported).ToList();
        if (unknown.Count == 0) return;
        result.Problems.Add(new PlanProblem
        {
            Kind = PlanProblemKind.TargetNotExportable, ObjectName = unknown[0].Name,
            Message = "the plan replaces a PLC data type or an FB, and DB '" + unknown[0].Name + "' of the target cannot be exported ("
                + ExportReasons.Describe(unknown[0]) + "). It cannot be known whether that DB changes with it, so there is no backup for a rollback."
                + " Compile the target PLC in TIA Portal and make a new plan."
                + (unknown.Count > 1 ? " (" + (unknown.Count - 1) + " more DBs of the target could not be exported)" : "")
        });
    }

    private static string Count(int count, string thing) => count + " " + thing + (count == 1 ? "" : "s");

    // ---- order and helpers -------------------------------------------------------------------------

    /// <summary>The block or type of the source with this name. A global instance DB counts as its FB.</summary>
    private ManifestEntry? SourceOf(string name)
    {
        var entry = _sourceEntries.FirstOrDefault(e => e.Kind != ObjectKind.TagTable
            && string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase) && !_family.IsExcluded(e.Name) && !_family.IsProtected(e.Name));
        if (entry == null || entry.BlockType != "InstanceDB") return entry;
        var fb = InstanceOf(entry);
        return fb.Length == 0 ? null
            : _sourceEntries.FirstOrDefault(e => e.BlockType == "FB" && string.Equals(e.Name, fb, StringComparison.OrdinalIgnoreCase)) ?? entry;
    }

    private static string ObjectKey(ManifestEntry entry) => entry.Kind + "|" + entry.Name;
    private static string ObjectKey(PlanOperation op) => (op.Kind == PlanOperationKind.ImportType ? ObjectKind.Type : ObjectKind.Block) + "|" + op.Name;

    private static List<PlanOperation> Order(List<PlanOperation> operations) =>
        operations.OrderBy(o => Rank(o.Kind, o.BlockType)).ThenBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Groups first (they are created when an object needs them), then types, FBs, FCs, OBs, global DBs, tags and constants.</summary>
    internal static int Rank(PlanOperationKind kind, string blockType)
    {
        switch (kind)
        {
            case PlanOperationKind.ImportType: return 0;
            case PlanOperationKind.ImportBlock:
                return blockType == "FB" ? 1 : blockType == "FC" ? 2 : blockType == "OB" ? 3 : 4;
            case PlanOperationKind.UpsertTag: return 5;
            default: return 6;
        }
    }
}
