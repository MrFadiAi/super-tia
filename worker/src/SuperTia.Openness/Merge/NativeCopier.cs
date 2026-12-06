using System.Text.RegularExpressions;
using Siemens.Engineering;
using Siemens.Engineering.Library.MasterCopies;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.Types;
using SuperTia.Merge.Planning;

namespace SuperTia.Openness.Merge;

/// <summary>
/// Copies blocks and PLC data types the way TIA Portal itself copies them: through a master copy in the project
/// library. TIA Portal's own compare then calls the copy identical to the block it was made from.
///
/// An import does not give that, although the content is the same: an import gives the block new dates for
/// "interface / structure modified", and the compare of TIA Portal takes those along (found and measured on the
/// project copy with TIA Portal's compare engine itself). After an import the compare editor shows a block as
/// "different" while the detailed comparison of the block shows no difference at all.
///
/// One master copy is made per block and per PLC data type the plan writes, from the PLC with the change, after
/// the sync checked that this PLC is still as when the plan was made. Every target gets its copy from that one
/// master copy. The master copies are removed when the sync ends; should the program die before that, they are
/// recognised by their name and removed by the next sync or rollback.
/// </summary>
public sealed class NativeCopier : IDisposable
{
    /// <summary>
    /// How master copies of TiaMerge are named: this word, the id of the plan, and the name of the block or type,
    /// for example "TiaMerge 20261126-142217 FC_OVERTREKKEN".
    /// </summary>
    public const string Prefix = "TiaMerge ";

    private static readonly Regex Ours = new(@"^TiaMerge \d{8}-\d{6}(-\d+)? .+$", RegexOptions.Compiled);

    private readonly Project _project;
    private PlcSoftware? _source;
    private readonly string _planId;
    private readonly Action<string> _log;
    private readonly Dictionary<string, MasterCopy> _masters = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<MasterCopy> _made = new();
    private bool _disposed;

    public NativeCopier(Project project, string planId, Action<string> log)
    {
        _project = project;
        _planId = planId;
        _log = log;
    }

    /// <summary>
    /// The master copy of the object on the PLC with the change; null when there is none, so that the object must be
    /// imported from the snapshot.
    /// </summary>
    public MasterCopy? Master(PlanOperation op) => _masters.TryGetValue(Key(op), out var master) ? master : null;

    /// <summary>True when the plan's object has a master copy, so that it can be copied the way TIA Portal copies.</summary>
    public bool Has(PlanOperation op) => _masters.ContainsKey(Key(op));

    /// <summary>
    /// Makes a master copy of every block and PLC data type the plan writes, from the PLC with the change. An
    /// object for which TIA Portal does not make one is imported from the snapshot as before.
    /// </summary>
    public void Prepare(PlcSoftware source, SyncPlan plan)
    {
        _source = source;
        var finder = new PlcWriter(source, Path.GetTempPath(), new BackupJournal(), _ => { });
        var wanted = plan.Targets.SelectMany(t => t.Operations)
            .Where(o => o.Kind == PlanOperationKind.ImportBlock || o.Kind == PlanOperationKind.ImportType)
            .Select(o => (o.Kind, o.Name)).Distinct().ToList();
        foreach (var (kind, name) in wanted)
        {
            try
            {
                var block = kind == PlanOperationKind.ImportBlock ? finder.FindBlock(name) : null;
                var type = kind == PlanOperationKind.ImportType ? finder.FindType(name) : null;
                if (block == null && type == null)
                {
                    _log("no " + kind + " named '" + name + "' on " + plan.SourcePlc + ", the PLC with the change; it is imported instead of copied");
                    continue;
                }
                var master = _project.ProjectLibrary.MasterCopyFolder.MasterCopies.Create((IMasterCopySource)(object)(block ?? (object)type!));
                _made.Add(master);
                try { master.Name = Prefix + _planId + " " + name; }
                catch (Exception ex) when (NotFatal(ex)) { _log("the master copy keeps the name '" + master.Name + "': " + PlcWriter.Describe(ex)); }
                _masters[Key(kind, name)] = master;
            }
            catch (Exception ex) when (NotFatal(ex))
            {
                _log("TIA Portal made no master copy of '" + name + "' (" + PlcWriter.Describe(ex) + "); it is imported instead of copied");
            }
        }
        if (_made.Count > 0) _log("made " + _made.Count + " master cop" + (_made.Count == 1 ? "y" : "ies") + " in the project library, of the blocks of " + plan.SourcePlc
            + "; they are removed when the copy is done");
    }

    /// <summary>
    /// The groups the object has on the PLC with the change, the outermost first: where an object that is new on a
    /// target belongs. A path of names joined with "/" cannot say whether "AAN / AFVOER REGISTER" is one group or two;
    /// the PLC with the change can. Null when that PLC was not given or has not the object.
    /// </summary>
    public IReadOnlyList<string>? GroupNamesOf(PlanOperation op)
    {
        if (_source == null) return null;
        var finder = new PlcWriter(_source, Path.GetTempPath(), new BackupJournal(), _ => { });
        IEngineeringObject? node = op.Kind == PlanOperationKind.ImportBlock ? finder.FindBlock(op.Name)
            : op.Kind == PlanOperationKind.ImportType ? finder.FindType(op.Name) : null;
        var names = new List<string>();
        for (node = node?.Parent; node != null; node = node.Parent)
        {
            if (node is PlcBlockUserGroup blockGroup) names.Insert(0, blockGroup.Name);
            else if (node is PlcTypeUserGroup typeGroup) names.Insert(0, typeGroup.Name);
            else break;
        }
        return names;
    }

    /// <summary>True when a master copy with that name was left behind by a sync of TiaMerge.</summary>
    public static bool IsOurs(string masterCopyName) => Ours.IsMatch(masterCopyName ?? "");

    /// <summary>Removes the master copies an earlier sync left in the project library because it was interrupted.</summary>
    public static void RemoveLeftovers(Project project, Action<string> log)
    {
        var removed = 0;
        foreach (var master in project.ProjectLibrary.MasterCopyFolder.MasterCopies.ToList())
        {
            if (!IsOurs(master.Name)) continue;
            try
            {
                master.Delete();
                removed++;
            }
            catch (Exception ex) when (NotFatal(ex)) { log("a master copy of an interrupted copy could not be removed: '" + master.Name + "' (" + PlcWriter.Describe(ex) + ")"); }
        }
        if (removed > 0) log("removed " + removed + " master cop" + (removed == 1 ? "y" : "ies") + " that an interrupted copy left in the project library");
    }

    /// <summary>Ends the use: the master copies are removed from the project library.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var master in _made)
        {
            try { master.Delete(); }
            catch (Exception ex) when (NotFatal(ex)) { _log("master copy '" + master.Name + "' could not be removed from the project library: " + PlcWriter.Describe(ex)); }
        }
        _made.Clear();
        _masters.Clear();
    }

    private string Key(PlanOperation op) => Key(op.Kind, op.Name);

    private static string Key(PlanOperationKind kind, string name) => kind + "|" + name;

    /// <summary>Only exceptions that say nothing about the state of the connection may be caught.</summary>
    private static bool NotFatal(Exception ex) =>
        !(ex is OutOfMemoryException || ex is StackOverflowException || ex is System.Threading.ThreadAbortException
            || ex is System.Runtime.Remoting.RemotingException || ex is ObjectDisposedException);
}
