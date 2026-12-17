using SuperTia.Merge.Config;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;

namespace SuperTia.Merge.Window;

/// <summary>One PLC on "Which PLC has the change": what differs from the other PLCs of its group, or that nothing does.</summary>
public sealed class PlcDifference
{
    public string Plc { get; set; } = "";
    public string Device { get; set; } = "";

    /// <summary>What differs, as lines for a person; empty when the PLC is the same as the others.</summary>
    public IReadOnlyList<string> Objects { get; set; } = Array.Empty<string>();

    public int Different => Objects.Count;

    /// <summary>How many other PLCs of the group were compared.</summary>
    public int Others { get; set; }

    /// <summary>Objects TIA Portal could not read because they are not compiled.</summary>
    public int NotCompiled { get; set; }

    /// <summary>The newest change among the objects that differ; empty when unknown.</summary>
    public string LastModified { get; set; } = "";

    public bool CanBeSource => Different > 0 && NotCompiled == 0;
}

/// <summary>One PLC on "What will change": ticked or not, and why it is not ticked.</summary>
public sealed class TargetRow
{
    public string Plc { get; set; } = "";
    public string Device { get; set; } = "";
    public bool Ticked { get; set; }

    /// <summary>False for a PLC with a problem: it cannot get the copy until the problem is solved.</summary>
    public bool CanTick { get; set; } = true;

    /// <summary>How many objects the copy would write to this PLC when it is ticked.</summary>
    public int Operations { get; set; }

    /// <summary>Objects of which this PLC has a version of its own; copying would replace it.</summary>
    public IReadOnlyList<string> OwnVersion { get; set; } = Array.Empty<string>();

    /// <summary>Objects of which this PLC has a later version than the PLC with the change.</summary>
    public IReadOnlyList<string> LaterVersion { get; set; } = Array.Empty<string>();

    /// <summary>Why this PLC cannot get the copy; empty when it can. A problem every PLC has is not repeated here.</summary>
    public IReadOnlyList<string> Problems { get; set; } = Array.Empty<string>();

    /// <summary>The objects the problems are about, in the order of <see cref="Problems"/>.</summary>
    public IReadOnlyList<string> ProblemObjects { get; set; } = Array.Empty<string>();

    /// <summary>True when a problem every PLC has keeps it from the copy; the problem is shown once, above.</summary>
    public bool CommonProblem { get; set; }

    /// <summary>Objects that are not compiled in this PLC; the copy compiles the PLC first.</summary>
    public int NotCompiled { get; set; }

    /// <summary>
    /// Objects this PLC already has in the same form, but got from TiaMerge by an import: the copy only writes them
    /// again so that TIA Portal's compare shows them as identical.
    /// </summary>
    public int Again { get; set; }
}

public sealed partial class WindowFlow
{
    private const string Placeholder = "00000000-000000";

    private FamilyConfig _family = new();
    private PlanCache? _planCache;
    private IImportHistory? _history;
    private CopyOverview? _offered;

    /// <summary>Every object that differs between the PLC with the change and any other PLC of its group, each once: what the object filter is made of.</summary>
    private IReadOnlyList<CopyObject> _allObjects = Array.Empty<CopyObject>();

    /// <summary>The list he ticks in: every object that differs, each once, with what the ticked PLCs get of it.</summary>
    private IReadOnlyList<CopyObject> _objects = Array.Empty<CopyObject>();

    /// <summary>
    /// The objects that are not copied: those he unticked, and those that were not ticked to begin with.
    /// The set is replaced and never changed in place: the window thread reads it while a job runs.
    /// </summary>
    private HashSet<string> _untickedObjects = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// What he ticked and unticked himself. Everything else is ticked when the plan lets it: no warning that
    /// needs a decision, no problem. Both sets are replaced and never changed in place: the window thread reads
    /// them while a job runs.
    /// </summary>
    private HashSet<string> _userTicked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Problems of protected objects that differ in structure, as the plan for every object has them. They do not
    /// depend on what is ticked: leaving objects out does not solve them.
    /// </summary>
    private IReadOnlyList<string> _protectedProblems = Array.Empty<string>();
    /// <summary>The PLCs he unticked himself. Replaced and never changed in place, like <c>_userTicked</c>.</summary>
    private HashSet<string> _userUnticked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The source PLC and reading of the last plan: Next keeps his ticks when both are unchanged.</summary>
    private string? _plannedSource;
    private string? _plannedSnapshotDir;
    private HashSet<string>? _tickedUndoPlcs;
    private IReadOnlyList<string> _checkedValues = Array.Empty<string>();

    /// <summary>
    /// True when he answered the question and uses a PLC whose objects cannot all be read as the one with the
    /// change: what the PLC cannot read is left out of the copy, whatever it is. New reading, new question.
    /// </summary>
    private bool _notCompiledAccepted;

    // ---- which PLC has the change -------------------------------------------------------------------

    public IReadOnlyList<SourceCandidate> Candidates { get; private set; } = Array.Empty<SourceCandidate>();
    public SourceCandidate? Source { get; private set; }

    /// <summary>The group whose PLCs are listed: that of the chosen PLC, else that of the first candidate.</summary>
    public string GroupName => Source?.Family ?? (Candidates.Count > 0 ? Candidates[0].Family : "");

    /// <summary>The groups that have PLCs with differences, besides the group that is listed.</summary>
    public IReadOnlyList<string> OtherGroups =>
        Candidates.Select(c => c.Family).Distinct(StringComparer.OrdinalIgnoreCase).Where(f => !Same(f, GroupName)).ToList();

    public IReadOnlyList<SourceCandidate> CandidatesOf(string family) => Candidates.Where(c => Same(c.Family, family)).ToList();

    /// <summary>Every PLC of the listed group: how many objects differ from the others, or that it is the same as them.</summary>
    public IReadOnlyList<PlcDifference> GroupPlcs
    {
        get
        {
            if (_snapshot == null) return Array.Empty<PlcDifference>();
            var family = FamilyOf(GroupName);
            return _snapshot.Plcs.Where(p => Same(p.Family, GroupName)).OrderBy(p => p.Plc, StringComparer.OrdinalIgnoreCase)
                .Select(p =>
                {
                    var candidate = Candidates.FirstOrDefault(c => Same(c.Plc, p.Plc));
                    return new PlcDifference
                    {
                        Plc = p.Plc, Device = p.Device,
                        Objects = candidate?.Objects ?? Array.Empty<string>(),
                        Others = candidate?.Others ?? Math.Max(0, _snapshot.Plcs.Count(x => Same(x.Family, GroupName)) - 1),
                        LastModified = candidate?.LastModified ?? "",
                        NotCompiled = candidate?.NotCompiled ?? _snapshot.EntriesOf(p.Plc).Count(e => e.Status == ExportStatus.Inconsistent && !family.IsProtected(e.Name))
                    };
                }).ToList();
        }
    }

    /// <summary>Why this PLC cannot be the PLC with the change; empty (null) when it can.</summary>
    public string? PickRefusal(string plc)
    {
        var candidate = Candidates.FirstOrDefault(c => Same(c.Plc, plc));
        if (candidate == null)
            return plc + " has exactly the same objects as the other " + Count(Math.Max(0, GroupPlcs.Count - 1), "PLC") + ". There is nothing to copy from it.";
        return PickRefusal(candidate);
    }

    /// <summary>A PLC whose objects cannot all be read cannot be the PLC with the change: what differs on it cannot be known.</summary>
    public string? PickRefusal(SourceCandidate candidate) => candidate.CannotBeSource ? NotCompiledNotice(candidate.Plc, candidate.NotCompiled) : null;

    /// <summary>Why a PLC with objects that are not compiled cannot be the PLC with the change; the grid says it for a column too.</summary>
    private static string NotCompiledNotice(string plc, int count) =>
        plc + " has " + Count(count, "object") + " that " + (count == 1 ? "is" : "are") + " not compiled, so Super Tia can no longer read what changed on it."
        + " Compile the PLC — from Super Tia or in TIA Portal — and read the PLCs again; or use it anyway:"
        + " the objects that cannot be read are left out of the copy.";

    /// <summary>
    /// He clicked the PLC that has the change. Nothing is ever copied from a PLC he did not click. A PLC whose
    /// objects cannot all be read needs his acceptance (acceptNotCompiled): he confirmed the question before it
    /// (win.pick_confirmation) that the objects Super Tia cannot read are left out of the copy.
    /// </summary>
    public void Pick(string plc, bool acceptNotCompiled = false)
    {
        if (IsBusy) return;
        var candidate = Candidates.FirstOrDefault(c => Same(c.Plc, plc));
        var refusal = PickRefusal(plc);
        if (candidate == null || (refusal != null && !acceptNotCompiled))
        {
            Error = refusal ?? "This PLC is not in the list of PLCs that differ.";
            Touch();
            return;
        }
        _notCompiledAccepted = acceptNotCompiled;
        Source = candidate;
        Error = "";
        Touch();
    }

    /// <summary>
    /// The question before a PLC whose objects cannot all be read becomes the one with the change: it says how
    /// many objects cannot be read and what happens to them. Nothing is picked yet.
    /// </summary>
    public WindowConfirmation PickConfirmation(string plc)
    {
        var candidate = Candidates.FirstOrDefault(c => Same(c.Plc, plc));
        if (candidate == null)
            throw new InvalidOperationException("This PLC is not in the list of PLCs that differ.");
        return new WindowConfirmation
        {
            Title = "Use " + plc + " although it is not compiled?",
            Text = plc + " has " + Count(candidate.NotCompiled, "object") + " that Super Tia cannot read (not compiled)."
                + " What changed on them cannot be known; they are left out of this copy. Compile the PLC to copy them.",
            YesButton = "Use this PLC anyway",
            NoButton = "Back"
        };
    }

    /// <summary>
    /// The sentence on the review when he uses a PLC whose objects cannot all be read: what is left out of the
    /// copy. Empty when the PLC with the change can be read completely.
    /// </summary>
    public string AcceptedNotCompiledText =>
        !_notCompiledAccepted || Source == null ? "" :
        Source.NotCompiled == 0 ? ""
        : Source.Plc + " has " + Count(Source.NotCompiled, "object") + " that Super Tia cannot read (not compiled). They are left out of this copy.";

    /// <summary>From "which PLC" to "what will change". Takes a moment: every object of every other PLC of the group is compared.</summary>
    public void Next()
    {
        if (IsBusy || Source == null || _snapshot == null) return;
        Run("Making the plan ...", () =>
        {
            // Back from the review and Next again must keep what he ticked: the ticks survive when the same
            // PLC of the same reading is planned again. A new pick or a fresh reading plans from scratch.
            var same = string.Equals(Source.Plc, _plannedSource, StringComparison.OrdinalIgnoreCase) && string.Equals(_snapshot.Dir, _plannedSnapshotDir, StringComparison.OrdinalIgnoreCase);
            _family = FamilyOf(Source.Family);
            _history = new JournalImportHistory(_store.BackupsDir);
            _planCache = new PlanCache();
            ValueChecked = false;
            _checkedValues = Array.Empty<string>();
            _userTicked = same ? _userTicked : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _userUnticked = same ? _userUnticked : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _untickedObjects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _allObjects = Array.Empty<CopyObject>();
            _protectedProblems = Array.Empty<string>();
            RefreshPlan();
            // After the first plan: RulesOfSource() needs the list of objects it made.
            _rulesOfSource = RulesOfSource();
            // An object whose version is on a few PLCs, while more PLCs have another one, replaces that one everywhere:
            // not ticked until he says so. The same for an object with a rule: always left out when he copies from this
            // PLC, until he ticks it for one copy. The set is made complete and then replaced: the window thread reads
            // it while this runs.
            _untickedObjects = new HashSet<string>(MinorityObjects.Concat(_allObjects.Where(o => IsAlwaysLeftOut(o.Name)).Select(o => o.Name)),
                StringComparer.OrdinalIgnoreCase);
            RefreshPlan();
            _plannedSource = Source.Plc;
            _plannedSnapshotDir = _snapshot.Dir;
            Notice = "";
            State = WindowState.Review;
        });
    }

    public void Back()
    {
        if (IsBusy) return;
        if (State == WindowState.Review) State = WindowState.Pick;
        else if (State == WindowState.Grid) State = _gridFrom;
        else if (State == WindowState.Settings)
        {
            // Nothing of the screen is saved.
            _draft = null;
            SettingsOpenedAs = null;
            State = WindowState.Start;
        }
        else if (State == WindowState.Pick || State == WindowState.Undo || State == WindowState.Result) State = WindowState.Start;
        Error = "";
        Touch();
    }

    // ---- what will change ---------------------------------------------------------------------------

    /// <summary>The plan for the ticked PLCs and ticked objects: what the copy would do now.</summary>
    public CopyOverview? Overview { get; private set; }

    /// <summary>
    /// Every object that differs, each once: the list he ticks in. NewOn and ReplacedOn count the ticked PLCs;
    /// an object no ticked PLC gets is still in the list, so that he can tick it.
    /// </summary>
    public IReadOnlyList<CopyObject> Objects => _objects;

    public CopyObject? Object(string name) => _objects.FirstOrDefault(o => Same(o.Name, name));

    /// <summary>
    /// The PLCs that get the copy: every PLC the plan lets (nothing to decide, no problem), plus those he ticked,
    /// minus those he unticked.
    /// </summary>
    public IReadOnlyCollection<string> TickedTargets
    {
        get
        {
            // A protected object that differs in structure blocks every PLC, whatever is ticked.
            if (_protectedProblems.Count > 0) return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ticked = new HashSet<string>(_offered?.Ready.Select(t => t.Plc) ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            foreach (var plc in _userTicked)
                if (_offered?.AllTargets.Any(t => Same(t.Plc, plc) && t.Problems.Count == 0) == true) ticked.Add(plc);
            ticked.ExceptWith(_userUnticked);
            return ticked;
        }
    }

    /// <summary>The objects of the list that are copied: all, except those that are not ticked.</summary>
    public IReadOnlyList<string> TickedObjects => _objects.Where(o => !_untickedObjects.Contains(o.Name)).Select(o => o.Name).ToList();

    public bool IsTicked(string objectName) => !_untickedObjects.Contains(objectName);

    /// <summary>How many PLCs get the copy: the ticked PLCs that have something to get.</summary>
    public int TargetCount => Overview?.Plan.Targets.Count(t => t.Operations.Count > 0) ?? 0;

    /// <summary>The PLCs that were offered, ticked or not, in the order of the plan.</summary>
    public IReadOnlyList<TargetRow> TargetRows
    {
        get
        {
            if (_offered == null) return Array.Empty<TargetRow>();
            var common = CommonProblems;
            var ticked = TickedTargets;
            return _offered.AllTargets.Select(t => new TargetRow
            {
                Plc = t.Plc, Device = t.Device, Ticked = ticked.Contains(t.Plc), CanTick = t.Problems.Count == 0 && _protectedProblems.Count == 0, Operations = t.Operations.Count,
                Again = t.Operations.Count(o => o.Same),
                OwnVersion = t.Warnings.Where(w => w.Kind == PlanWarningKind.UniqueTargetVariant).Select(w => w.ObjectName).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                LaterVersion = t.Warnings.Where(w => w.Kind == PlanWarningKind.TargetNewer).Select(w => w.ObjectName).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                Problems = t.Problems.Select(p => p.Message).Distinct().Where(m => !common.Contains(m)).ToList(),
                ProblemObjects = t.Problems.Where(p => !common.Contains(p.Message) && p.ObjectName.Length > 0).Select(p => p.ObjectName).Distinct().ToList(),
                CommonProblem = (t.Problems.Count > 0 && t.Problems.All(p => common.Contains(p.Message))) || (t.Problems.Count == 0 && _protectedProblems.Count > 0),
                NotCompiled = _offered.NotCompiled.FirstOrDefault(n => Same(n.Plc, t.Plc))?.Count ?? 0
            }).ToList();
        }
    }

    /// <summary>
    /// Problems every offered PLC has. They come from the PLC with the change (an object that is not compiled)
    /// or from an object that is protected and differs in structure: unticking one PLC does not help.
    /// </summary>
    public IReadOnlyList<string> CommonProblems
    {
        get
        {
            if (_offered == null) return Array.Empty<string>();
            var targets = _offered.AllTargets.ToList();
            var common = targets.Count == 0 ? new List<string>()
                : targets[0].Problems.Select(p => p.Message).Where(m => targets.All(t => t.Problems.Any(p => p.Message == m))).Distinct().ToList();
            return _protectedProblems.Concat(common).Distinct().ToList();
        }
    }

    public bool ValueChecked { get; private set; }

    /// <summary>Start values and tag addresses that change in the copy. Copy stays off until he ticked that he checked them.</summary>
    public bool NeedsValueCheck => Overview?.NeedsValueCheck ?? false;

    public IReadOnlyList<string> ValueChanges => Overview?.ValueChanges ?? Array.Empty<string>();

    /// <summary>
    /// Objects whose version in the PLC with the change is on a few PLCs, while more PLCs have another version:
    /// somebody made the same change on more than one PLC by hand. Copying them replaces that other version on all
    /// those PLCs, so they are not ticked until he says so. PLCs that got the version from TiaMerge itself do not
    /// count: that is the same roll-out, in steps.
    /// </summary>
    public IReadOnlyList<string> MinorityObjects
    {
        get
        {
            // Counted over every PLC of the group, ticked or not: it is about what the family has, not about this copy.
            if (_snapshot == null || Source == null) return Array.Empty<string>();
            var family = new HashSet<string>(_snapshot.Plcs.Where(p => Same(p.Family, _family.Name)).Select(p => p.Plc), StringComparer.OrdinalIgnoreCase);
            var result = new List<string>();
            foreach (var o in _allObjects)
            {
                var source = _snapshot.EntriesOf(Source.Plc).FirstOrDefault(e => e.Kind != ObjectKind.TagTable && Same(e.Name, o.Name));
                if (source == null || !source.IsExported) continue;
                var versions = _snapshot.Entries.Where(e => e.Kind == source.Kind && Same(e.Name, source.Name) && e.IsExported && family.Contains(e.Plc))
                    .GroupBy(e => e.EqualityHash, StringComparer.Ordinal).ToList();
                // A PLC that has the version because TiaMerge copied it there (a first part of the same roll-out) does not
                // count: the version is still the change of one PLC. So a roll-out in steps keeps its objects ticked.
                var made = versions.FirstOrDefault(g => string.Equals(g.Key, source.EqualityHash, StringComparison.Ordinal))
                    ?.Select(e => e.Plc).Distinct(StringComparer.OrdinalIgnoreCase)
                    .Count(plc => !Same(plc, Source.Plc) && (_history == null || !_history.WasImported(plc,
                        source.Kind == ObjectKind.Type ? PlanOperationKind.ImportType : PlanOperationKind.ImportBlock, source.Name, source.EqualityHash))) ?? 0;
                var other = versions.Where(g => !string.Equals(g.Key, source.EqualityHash, StringComparison.Ordinal))
                    .Select(g => g.Count()).DefaultIfEmpty(0).Max();
                if (made > 0 && other > made + 1) result.Add(o.Name);
            }
            return result;
        }
    }

    /// <summary>The sentence that goes with <see cref="MinorityObjects"/>; empty when there are none.</summary>
    public string MinorityText
    {
        get
        {
            var names = MinorityObjects;
            if (names.Count == 0 || Source == null || _snapshot == null) return "";
            var most = _allObjects.Where(o => names.Contains(o.Name, StringComparer.OrdinalIgnoreCase)).Select(o => o.ReplacedOn).DefaultIfEmpty(0).Max();
            var source = _snapshot.EntriesOf(Source.Plc).FirstOrDefault(e => Same(e.Name, names[0]) && e.Kind == ObjectKind.Block);
            var plcs = source == null ? new List<string>()
                : _snapshot.Entries.Where(e => e.Kind == source.Kind && Same(e.Name, source.Name) && string.Equals(e.EqualityHash, source.EqualityHash, StringComparison.Ordinal))
                    .Select(e => e.Plc).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
            var text = "This replaces " + Joined(names) + " on " + Count(most, "PLC") + " with a version that is on " + Count(plcs.Count, "PLC")
                + (plcs.Count > 0 ? ": " + Joined(plcs) : "") + ".";
            if (names.Any(n => !IsTicked(n))) text += " They are not ticked; tick an object when the other PLCs may get it.";
            return text;
        }
    }

    /// <summary>The PLCs with a later version of an object than the PLC with the change.</summary>
    public IReadOnlyList<BehindInfo> Behind => _offered?.Behind ?? Array.Empty<BehindInfo>();

    /// <summary>The PLC to switch to when the PLC with the change is probably the wrong one; null when there is none to switch to.</summary>
    public string? SwitchPlc => Behind.Select(b => b.Plc).FirstOrDefault(p => Candidates.Any(c => Same(c.Plc, p)));

    /// <summary>Red when another PLC has a later version of an object that would be copied.</summary>
    public string BehindText
    {
        get
        {
            var behind = Behind;
            if (behind.Count == 0 || Source == null || _offered == null) return "";
            var names = behind.Select(b => b.Plc).ToList();
            var objects = behind.SelectMany(b => b.Objects).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var dates = behind.Select(b => _offered.Plan.Targets.FirstOrDefault(t => Same(t.Plc, b.Plc)))
                .SelectMany(t => t?.Operations ?? new List<PlanOperation>()).Where(o => objects.Contains(o.Name, StringComparer.OrdinalIgnoreCase) && o.TargetModified.Length > 0)
                .Select(o => Day(o.TargetModified)).Distinct().ToList();
            var verb = names.Count == 1 ? " has" : " have";
            var text = Joined(names) + verb + " a later version of " + Joined(objects) + (dates.Count == 1 ? " (" + dates[0] + ")" : "") + " than " + Source.Plc
                + ", the PLC with the change.";
            var ticked = TickedTargets;
            if (names.All(ticked.Contains)) return text + " So " + Source.Plc + " is behind on " + Joined(objects) + ": copying now would make the other PLCs older.";
            text += " Copying now replaces " + (objects.Count == 1 ? "it" : "them") + " with the older version of " + Source.Plc + ".";
            if (SwitchPlc != null) text += " Did you mean to copy from " + SwitchPlc + "?";
            return text;
        }
    }

    /// <summary>He ticked the wrong PLC as the one with the change: make the PLC with the later version the one to copy from.</summary>
    public void SwitchSource()
    {
        var plc = SwitchPlc;
        if (IsBusy || plc == null) return;
        var candidate = Candidates.FirstOrDefault(c => Same(c.Plc, plc));
        if (candidate != null && candidate.CannotBeSource)
        {
            // The switch offers a PLC whose objects cannot all be read: only the question on the Pick screen
            // (win.pick_confirmation) may allow that, and the switch has no question. Refuse with the reason.
            Error = PickRefusal(candidate);
            Touch();
            return;
        }
        // Another PLC with the change is another question; an accepted not-compiled PLC does not carry over.
        _notCompiledAccepted = false;
        Source = candidate ?? new SourceCandidate { Plc = plc, Family = _family.Name };
        Next();
    }

    /// <summary>Protected objects that differ; they are never written.</summary>
    public IReadOnlyList<string> ProtectedNames => _offered?.ProtectedNames ?? Array.Empty<string>();

    /// <summary>PLCs with objects that are not compiled; the copy compiles those PLCs first.</summary>
    public IReadOnlyList<CountInfo> NotCompiledTargets => _offered?.NotCompiled ?? Array.Empty<CountInfo>();

    /// <summary>Why the copy button is switched off; empty (null) when it may be used.</summary>
    public string? CopyRefusal
    {
        get
        {
            if (State != WindowState.Review || Overview == null) return null;
            // A short job makes the plan new right now: what the screen shows is not yet what a copy would do.
            if (IsBusy) return "One moment ...";
            if (Overview.Blocked || CommonProblems.Count > 0) return "Solve the problems above first.";
            if (TargetCount == 0) return "Tick at least one PLC that gets the copy.";
            if (TickedObjects.Count == 0) return "Tick at least one object to copy.";
            if (ProjectModified) return "The project is not saved in TIA Portal. Save the project in TIA Portal (Ctrl+S), then click 'I saved it, check again'.";
            if (NeedsValueCheck && (!ValueChecked || !_checkedValues.SequenceEqual(ValueChanges)))
                return "Tick 'I checked the values that will change' first.";
            return null;
        }
    }

    public bool CanCopy => CopyRefusal == null;

    public void ToggleTarget(string plc, bool on)
    {
        if (IsBusy || _offered == null) return;
        var target = _offered.AllTargets.FirstOrDefault(t => Same(t.Plc, plc));
        if (target == null) return;
        if (on && target.Problems.Count > 0) return;
        // Both sets are replaced, never changed in place: the window thread reads them while the plan is made new.
        _userTicked = SetWith(_userTicked, on ? target.Plc : null, on ? null : target.Plc);
        _userUnticked = SetWith(_userUnticked, on ? null : target.Plc, on ? target.Plc : null);
        Run("Calculating ...", RefreshPlan);
    }

    public void ToggleObject(string name, bool on)
    {
        if (IsBusy || _objects.Count == 0) return;
        UntickedWith(name, unticked: !on);
        Run("Calculating ...", RefreshPlan);
    }

    /// <summary>He ticked that he checked the values that change. The tick counts for the values that were shown then.</summary>
    public void SetValueChecked(bool on)
    {
        if (IsBusy) return;
        ValueChecked = on;
        _checkedValues = on ? ValueChanges.ToList() : Array.Empty<string>();
        Touch();
    }

    /// <summary>Clears the value check when the value changes have moved since he ticked them: the switch then
    /// shows unchecked again, because the tick counted for values that are no longer on offer.</summary>
    private void ExpireValueCheck()
    {
        if (ValueChecked && !_checkedValues.SequenceEqual(ValueChanges, StringComparer.Ordinal)) ValueChecked = false;
    }

    /// <summary>
    /// Puts an object on the protected list of its group for good (in the settings file) and makes a new plan:
    /// from now on it is never written, whatever differs in it.
    /// </summary>
    public void AlwaysKeep(string objectName)
    {
        if (IsBusy || _offered == null) return;
        Run("Making the plan ...", () =>
        {
            // A demo keeps its state folder and writes no settings file: the one it was given can be that of a real project.
            if (Config.ConfigFilePath.Length > 0 && !KeepStateFolder)
            {
                // The file is read again first, so that a change made in the meantime is not overwritten. The
                // rules go into the project's own folder file: a project that runs on the settings of another
                // folder (the same file name in a sister project) gets its own file with the first protected
                // object, keeps its state in its own folder, and stops inheriting the other's rules.
                var target = FoldersForProject?.Invoke(Project!.ProjectPath)?.SettingsFile ?? Config.ConfigFilePath;
                var config = TiaMergeConfig.Load(Config.ConfigFilePath);
                var family = config.GetFamily(_family.Name);
                if (family == null) config.Families.Add(family = _family);
                if (!family.Protected.Contains(objectName)) family.Protected.Add(objectName);
                config.ProjectPath = Project!.ProjectPath;
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
                config.Save(target);
                config.ConfigFilePath = Path.GetFullPath(target);
                Config = config;
                // The state moves to the project's own folder without dropping the reading: the window rules
                // reload from there, so the next save writes this project's rules, not the lender's.
                _store = new PlanStore(config.ResolveStateDir());
                _settings = WindowSettings.Load(_store.StateDir);
                _family = family;
                _history = new JournalImportHistory(_store.BackupsDir);
            }
            else
            {
                // Without a settings file the protection holds for this run of the window.
                if (Config.GetFamily(_family.Name) == null) Config.Families.Add(_family);
                if (!_family.Protected.Contains(objectName)) _family.Protected.Add(objectName);
            }
            _planCache = null;
            RefreshPlan();
        });
    }

    /// <summary>Reads the PLCs again and comes back here with the same PLC with the change.</summary>
    public void ReadAgain()
    {
        if (IsBusy) return;
        var plc = Source?.Plc;
        // The acceptance for a not-compiled PLC holds as long as he keeps the same PLC with the change:
        // it is his answer to the question for this reading, and the re-read asks it again only later.
        var accepted = _notCompiledAccepted;
        Read();
        _notCompiledAccepted = accepted;
        if (State != WindowState.Pick) return;
        var again = Candidates.FirstOrDefault(c => Same(c.Plc, plc));
        if (again == null)
        {
            Notice = (plc ?? "This PLC") + " is no longer different from the other PLCs. Choose the PLC that has the change.";
            Touch();
            return;
        }
        Source = again;
        Next();
    }

    private List<PlcInfo> Others() =>
        _snapshot!.Plcs.Where(p => Same(p.Family, _family.Name) && !Same(p.Plc, Source!.Plc))
            .Select(p => new PlcInfo { Plc = p.Plc, Device = p.Device, Family = _family.Name }).ToList();

    /// <summary>
    /// Makes everything of "What will change" new. The object filter counts for every PLC alike, so which PLCs
    /// can take the copy does not depend on which of them are ticked, and nothing has to go around.
    /// </summary>
    private void RefreshPlan()
    {
        var others = Others();
        // Everything that differs between the PLC with the change and the other PLCs: the complete list of objects.
        var everything = PlanBuilder.Build(_snapshot!, Source!.Plc, others, _family, Array.Empty<string>(), _snapshot!.ProjectPath, Placeholder, _history, _planCache, acceptUnreadableSource: _notCompiledAccepted);
        _allObjects = CopyObjects.Of(everything);
        _protectedProblems = everything.Targets.SelectMany(t => t.Problems)
            .Where(p => p.Kind == PlanProblemKind.ProtectedStructure).Select(p => p.Message).Distinct().ToList();
        _offered = CopyOverview.Make(_snapshot!, Source!.Plc, others, _family, Only(), _snapshot!.ProjectPath, Placeholder, _history, _planCache, NotAgain(), acceptUnreadableSource: _notCompiledAccepted);
        // The list he ticks in: every object, with what the ticked PLCs get of it. An object no ticked PLC gets stays
        // in the list (with nothing counted), so that he can see it and tick it.
        var ticked = new HashSet<string>(TickedTargets, StringComparer.OrdinalIgnoreCase);
        var ofTicked = CopyObjects.Of(new SyncPlan { Targets = everything.Targets.Where(t => ticked.Contains(t.Plc)).ToList() });
        _objects = _allObjects.Select(o => ofTicked.FirstOrDefault(t => Same(t.Name, o.Name)) ?? new CopyObject
        {
            Name = o.Name, What = o.What, SourceVersionPlcs = o.SourceVersionPlcs, TargetVersionPlcs = o.TargetVersionPlcs
        }).ToList();
        Overview = CopyOverview.Make(_snapshot!, Source!.Plc, TickedTargetsInfo(), _family, Only(), _snapshot!.ProjectPath, Placeholder, _history, _planCache, NotAgain(), acceptUnreadableSource: _notCompiledAccepted);
        ExpireValueCheck();
    }

    /// <summary>The plan as it is carried out: the ticked PLCs and ticked objects, with its own id.</summary>
    private SyncPlan MakePlan(string planId) =>
        PlanBuilder.Build(_snapshot!, Source!.Plc, TickedTargetsInfo(), _family, Only(), _snapshot!.ProjectPath, planId, _history, _planCache, notAgain: NotAgain(), acceptUnreadableSource: _notCompiledAccepted);

    /// <summary>
    /// What he unticked of the objects that are only copied again because they use a PLC data type the plan replaces:
    /// those are left out of the plan. (They differ in nothing, so the object filter alone would not keep them out.)
    /// </summary>
    private IReadOnlyList<string> NotAgain() => _untickedObjects.ToList();

    private List<PlcInfo> TickedTargetsInfo()
    {
        var ticked = new HashSet<string>(TickedTargets, StringComparer.OrdinalIgnoreCase);
        return _offered!.Plan.Targets.Where(t => ticked.Contains(t.Plc))
            .Select(t => new PlcInfo { Plc = t.Plc, Device = t.Device, Family = _family.Name }).ToList();
    }

    /// <summary>
    /// The object filter of the plan: every object that differs and is ticked, for every PLC alike.
    /// Nothing when every object is ticked.
    /// </summary>
    private IReadOnlyList<string> Only()
    {
        var names = _allObjects.Select(o => o.Name).Where(IsTicked).ToList();
        return names.Count == _allObjects.Count ? Array.Empty<string>() : names;
    }

    /// <summary>"a", "a and b", "a, b and c".</summary>
    internal static string Joined(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        2 => names[0] + " and " + names[1],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[names.Count - 1]
    };
}
