using System.Text;
using SuperTia.Merge.Window;

namespace SuperTia.Merge.Hmi;

/// <summary>One panel as the review lists it: what the copy will do to it.</summary>
public sealed class HmiTargetRow
{
    public string Hmi { get; set; } = "";
    public string SoftwareName { get; set; } = "";
    public bool Ticked { get; set; }
    public int Made { get; set; }
    public int Changed { get; set; }

    /// <summary>How many tags the panel has that the source lacks; they stay.</summary>
    public int Extra { get; set; }

    /// <summary>The tags that are not copied to this panel: their connection has no match here.</summary>
    public IReadOnlyList<string> NotCopied { get; set; } = Array.Empty<string>();
    public IReadOnlyList<string> Unmatched { get; set; } = Array.Empty<string>();

    /// <summary>The connections of the panel its tags will use, as "HMI_PLF_03B_MTP700 (PLF-03B-PLC)".</summary>
    public IReadOnlyList<string> ConnectionsUsed { get; set; } = Array.Empty<string>();

    /// <summary>The tags the copy will make or change on this panel, as it is ticked now.</summary>
    public IReadOnlyList<string> CopiedNames { get; set; } = Array.Empty<string>();
}

/// <summary>One tag as the review lists it, over every panel that is ticked.</summary>
public sealed class HmiTagRow
{
    public string Name { get; set; } = "";
    public bool Ticked { get; set; }
    public int Made { get; set; }
    public int Changed { get; set; }
    public bool OwnVersion { get; set; }
    public string Problem { get; set; } = "";

    /// <summary>What changes on the tag, in words: "cycle: T1s → T100ms".</summary>
    public string Text { get; set; } = "";
}

public sealed partial class HmiFlow
{
    private readonly Dictionary<string, bool> _targetTicks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _tagTicks = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The panels whose tags differ from the other panels, the most likely source first.</summary>
    public IReadOnlyList<HmiCandidate> Candidates { get; private set; } = Array.Empty<HmiCandidate>();

    /// <summary>The panel that has the change.</summary>
    public HmiCandidate? Source { get; private set; }

    /// <summary>The plan of the review; null before "Next".</summary>
    public HmiPlan? Plan => _plan;

    /// <summary>He chose another panel as the one with the change. A panel that is no candidate changes nothing.</summary>
    public void Pick(string hmi)
    {
        if (IsBusy) return;
        var candidate = Candidates.FirstOrDefault(c => string.Equals(c.Hmi, hmi, StringComparison.OrdinalIgnoreCase));
        if (candidate != null) Source = candidate;
        Notice = "";
        Error = "";
        Touch();
    }

    /// <summary>From the choice of the panel to "What will change": makes the plan.</summary>
    public void Next()
    {
        if (IsBusy) return;
        if (Source == null || _reading == null)
        {
            Error = "Choose the HMI that has the change.";
            Touch();
            return;
        }
        try
        {
            _plan = HmiPlanBuilder.Build(_reading, Source.Hmi, _newPlanId());
        }
        catch (Exception ex) when (ex is ArgumentException)
        {
            Error = ex.Message;
            Touch();
            return;
        }
        ClearTicks();
        Notice = "";
        Error = "";
        State = WindowState.Review;
        Touch();
    }

    /// <summary>One step back: from the review to the choice, from the choice and the list of earlier copies to the start.</summary>
    public void Back()
    {
        if (IsBusy) return;
        switch (State)
        {
            case WindowState.Review: State = WindowState.Pick; break;
            case WindowState.Pick:
            case WindowState.Undo: State = WindowState.Start; break;
        }
        Notice = "";
        Error = "";
        Touch();
    }

    /// <summary>Reads the HMIs again (something may have changed since the reading).</summary>
    public void ReadAgain()
    {
        if (IsBusy) return;
        Read();
    }

    private void ClearTicks()
    {
        _targetTicks.Clear();
        _tagTicks.Clear();
    }

    private bool IsTicked(HmiTagOperation operation) =>
        _tagTicks.TryGetValue(operation.Name, out var on) ? on : operation.TickedByDefault;

    private bool IsTargetTicked(HmiPlanTarget target) =>
        _targetTicks.TryGetValue(target.Hmi, out var on) ? on : target.TickedByDefault;

    /// <summary>Every other panel of the reading with what the copy will do to it, as it is ticked now.</summary>
    public IReadOnlyList<HmiTargetRow> Targets
    {
        get
        {
            if (_plan == null) return Array.Empty<HmiTargetRow>();
            return _plan.Targets.Select(target =>
            {
                var copied = target.Operations.Where(IsTicked).ToList();
                return new HmiTargetRow
                {
                    Hmi = target.Hmi, SoftwareName = target.SoftwareName, Ticked = IsTargetTicked(target),
                    Made = copied.Count(o => o.Create), Changed = copied.Count(o => !o.Create), Extra = target.ExtraInTarget,
                    NotCopied = target.NotCopied, Unmatched = target.Unmatched, ConnectionsUsed = target.ConnectionsUsed,
                    CopiedNames = copied.Select(o => o.Name).ToList()
                };
            }).ToList();
        }
    }

    /// <summary>Every tag of the plan, over the panels that are ticked, as it is ticked now.</summary>
    public IReadOnlyList<HmiTagRow> Tags
    {
        get
        {
            if (_plan == null) return Array.Empty<HmiTagRow>();
            var rows = new Dictionary<string, HmiTagRow>(StringComparer.OrdinalIgnoreCase);
            foreach (var target in _plan.Targets.Where(IsTargetTicked))
                foreach (var operation in target.Operations)
                {
                    if (!rows.TryGetValue(operation.Name, out var row))
                        rows[operation.Name] = row = new HmiTagRow { Name = operation.Name, Text = TextOf(operation) };
                    if (IsTicked(operation))
                    {
                        row.Ticked = true;
                        if (operation.Create) row.Made++;
                        else row.Changed++;
                    }
                    row.OwnVersion |= operation.OwnVersion;
                    if (row.Problem.Length == 0) row.Problem = operation.Problem;
                }
            return rows.Values.ToList();
        }
    }

    /// <summary>What changes on a tag, in words.</summary>
    private static string TextOf(HmiTagOperation operation)
    {
        if (operation.Create)
            return operation.Wanted.IsInternal ? "make the tag (an internal tag)" : "make the tag for PLC tag " + operation.Wanted.PlcTag;
        var text = new StringBuilder();
        foreach (var change in operation.Changes)
        {
            if (text.Length > 0) text.Append(";  ");
            text.Append(Word(change.Property)).Append(": ").Append(change.Old.Length > 0 ? change.Old + " → " : "").Append(change.New);
        }
        return text.ToString();
    }

    private static string Word(string property) => property switch
    {
        "DataType" => "data type",
        "AccessMode" => "access mode",
        "PlcTag" => "PLC tag",
        "AcquisitionCycle" => "cycle",
        "AcquisitionMode" => "acquisition",
        "MaxLength" => "maximum length",
        "TagType" => "tag type",
        "Connection" => "connection",
        _ => property.StartsWith("Comment:", StringComparison.Ordinal) ? "comment (" + property.Substring(8) + ")" : property.ToLowerInvariant()
    };

    /// <summary>Tick off a panel: it gets nothing, whatever its tags say.</summary>
    public void ToggleTarget(string hmi, bool on)
    {
        if (IsBusy || _plan == null) return;
        _targetTicks[hmi] = on;
        Touch();
    }

    /// <summary>Tick a tag on or off for every panel.</summary>
    public void ToggleTag(string name, bool on)
    {
        if (IsBusy || _plan == null) return;
        _tagTicks[name] = on;
        Touch();
    }

    /// <summary>The ticked panels that get at least one tag.</summary>
    public IReadOnlyList<string> TickedTargets =>
        _plan == null ? Array.Empty<string>()
            : _plan.Targets.Where(t => IsTargetTicked(t) && t.Operations.Any(IsTicked)).Select(t => t.Hmi).ToList();

    /// <summary>Why Copy is switched off; empty (null) when it may be used.</summary>
    public string? CopyRefusal
    {
        get
        {
            if (_plan == null) return "Choose the HMI that has the change.";
            if (ProjectModified) return "The project is not saved in TIA Portal yet. Save it there (Ctrl+S), then click 'I saved it, check again'.";
            return TickedTargets.Count == 0 ? "Tick at least one panel and one tag." : null;
        }
    }

    public bool CanCopy => !IsBusy && State == WindowState.Review && CopyRefusal == null;

    public WindowConfirmation CopyConfirmation()
    {
        var panels = TickedTargets.Count;
        var tags = Tags.Count(t => t.Ticked);
        return new WindowConfirmation
        {
            Title = "Copy to " + Panels(panels) + "?",
            Text = "Copy " + TagsCount(tags) + " from " + (Source?.Hmi ?? "") + " to " + Panels(panels)
                + ". Every tag is bound to the connections of the panel it goes to, so it points at that panel's own PLCs.\n"
                + "Nothing is downloaded, and the project is not saved: you check it in TIA Portal.",
            YesButton = "Copy to " + Panels(panels)
        };
    }

    public static string Panels(int count) => count + (count == 1 ? " panel" : " panels");

    private static string TagsCount(int count) => count + (count == 1 ? " tag" : " tags");

    /// <summary>The plan with only the ticked panels and their ticked tags: what the engine gets.</summary>
    private HmiPlan TickedPlan()
    {
        var plan = new HmiPlan
        {
            PlanId = _plan!.PlanId, ProjectPath = _plan.ProjectPath, Source = _plan.Source, ReadingDir = _plan.ReadingDir, CreatedUtc = _plan.CreatedUtc
        };
        foreach (var target in _plan.Targets.Where(IsTargetTicked))
        {
            var copy = target.WithOperations(target.Operations.Where(IsTicked));
            if (copy.Operations.Count > 0) plan.Targets.Add(copy);
        }
        return plan;
    }
}

/// <summary>Finds the panels of a reading whose tags differ from the other panels.</summary>
public static class HmiCandidates
{
    public static List<HmiCandidate> Find(HmiReading reading)
    {
        var panels = reading.Hmis;

        // Per tag name: how many panels have it, and which version most of them have.
        var having = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var versions = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var panel in panels)
            foreach (var tag in panel.Tags)
            {
                having[tag.Name] = having.TryGetValue(tag.Name, out var count) ? count + 1 : 1;
                if (!versions.TryGetValue(tag.Name, out var keys)) versions[tag.Name] = keys = new Dictionary<string, int>();
                var key = HmiTagCompare.ContentKey(panel, tag);
                keys[key] = keys.TryGetValue(key, out var seen) ? seen + 1 : 1;
            }
        string Most(string name) => versions[name].Aggregate((best, next) => next.Value > best.Value ? next : best).Key;

        var result = new List<HmiCandidate>();
        foreach (var panel in panels)
        {
            var names = panel.TagsByName();
            var extra = 0;
            var different = 0;
            foreach (var tag in panel.Tags)
            {
                // A tag most panels lack is a tag this panel has extra.
                if (having[tag.Name] * 2 <= panels.Count) extra++;
                else if (HmiTagCompare.ContentKey(panel, tag) != Most(tag.Name)) different++;
            }
            foreach (var name in having.Keys.Where(name => having[name] * 2 > panels.Count && !names.ContainsKey(name))) different++;
            if (extra + different > 0) result.Add(new HmiCandidate { Hmi = panel.Name, Extra = extra, Different = different });
        }
        return result.OrderByDescending(c => c.Extra).ThenByDescending(c => c.Different).ThenBy(c => c.Hmi, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
