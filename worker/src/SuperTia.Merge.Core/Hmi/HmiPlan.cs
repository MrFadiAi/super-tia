namespace SuperTia.Merge.Hmi;

/// <summary>One tag of the source as it goes to one target panel: made or changed.</summary>
public sealed class HmiTagOperation
{
    public string Name { get; set; } = "";

    /// <summary>True when the target lacks the tag.</summary>
    public bool Create { get; set; }

    /// <summary>The tag as it must be on the target: the tag of the source with the connection that was matched.</summary>
    public HmiTagInfo Wanted { get; set; } = new();

    /// <summary>The tag of the target as it is; null for one that is made.</summary>
    public HmiTagInfo? Before { get; set; }

    /// <summary>What differs, for the screen: every property as old and new.</summary>
    public List<HmiPropertyChange> Changes { get; set; } = new();

    /// <summary>
    /// True when the target has a version of its own: neither the source's nor the one most other panels have.
    /// It is not ticked and gets nothing until the user ticks it.
    /// </summary>
    public bool OwnVersion { get; set; }

    /// <summary>Why TiaMerge cannot change this tag; empty when it can.</summary>
    public string Problem { get; set; } = "";

    public bool TickedByDefault => !OwnVersion && Problem.Length == 0;
}

/// <summary>What the copy does to one target panel.</summary>
public sealed class HmiPlanTarget
{
    public string Hmi { get; set; } = "";
    public string SoftwareName { get; set; } = "";
    public List<HmiTagOperation> Operations { get; set; } = new();

    /// <summary>The tags of the source that are not copied: their connection has no match on this panel.</summary>
    public List<string> NotCopied { get; set; } = new();

    /// <summary>The connections of the source that have no connection on this panel.</summary>
    public List<string> Unmatched { get; set; } = new();

    /// <summary>How many tags the panel has that the source lacks. They stay.</summary>
    public int ExtraInTarget { get; set; }

    /// <summary>The state of the panel when it was read: before the copy it must still be the same.</summary>
    public string Fingerprint { get; set; } = "";

    /// <summary>The connections of the panel when it was read: before the copy they must still be the same.</summary>
    public string ConnectionsFingerprint { get; set; } = "";

    /// <summary>The connections of the panel its tags will use, as "HMI_PLF_03B_MTP700 (PLF-03B-PLC)".</summary>
    public List<string> ConnectionsUsed { get; set; } = new();

    public bool TickedByDefault => Unmatched.Count == 0 && Operations.Any(o => o.TickedByDefault);

    /// <summary>
    /// The same panel of the plan with only these operations: what the engine gets for the ticked tags.
    /// Everything else stays, also what is added later: before the engine writes, it checks the panel against this.
    /// </summary>
    public HmiPlanTarget WithOperations(IEnumerable<HmiTagOperation> operations)
    {
        var copy = new HmiPlanTarget
        {
            Hmi = Hmi, SoftwareName = SoftwareName, NotCopied = NotCopied.ToList(), Unmatched = Unmatched.ToList(),
            ExtraInTarget = ExtraInTarget, Fingerprint = Fingerprint, ConnectionsFingerprint = ConnectionsFingerprint,
            ConnectionsUsed = ConnectionsUsed.ToList()
        };
        copy.Operations.AddRange(operations);
        return copy;
    }
}

/// <summary>A roll-out of HMI tags: from one panel to every other panel of the reading.</summary>
public sealed class HmiPlan
{
    public string PlanId { get; set; } = "";
    public string ProjectPath { get; set; } = "";

    /// <summary>The panel that has the change (its device name).</summary>
    public string Source { get; set; } = "";
    public string ReadingDir { get; set; } = "";
    public string CreatedUtc { get; set; } = "";
    public List<HmiPlanTarget> Targets { get; set; } = new();
}

public static class HmiPlanBuilder
{
    /// <summary>The plan of a roll-out from one panel of the reading to every other panel.</summary>
    public static HmiPlan Build(HmiReading reading, string source, string planId)
    {
        var from = reading.Find(source) ?? throw new ArgumentException("The reading has no HMI named '" + source + "'.");
        var others = reading.Hmis.Where(h => !Same(h.Name, from.Name)).ToList();
        var common = CommonVersions(others);
        var plan = new HmiPlan
        {
            PlanId = planId, ProjectPath = reading.ProjectPath, Source = from.Name, ReadingDir = reading.Dir,
            CreatedUtc = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")
        };
        var namesOfSource = from.TagsByName();
        var keyOfSource = from.Tags.ToDictionary(t => t.Name, t => HmiTagCompare.ContentKey(from, t), StringComparer.OrdinalIgnoreCase);
        foreach (var target in others)
        {
            var map = HmiConnectionMap.Between(from, target);
            var tagsOfTarget = target.TagsByName();
            var row = new HmiPlanTarget
            {
                Hmi = target.Name, SoftwareName = target.SoftwareName, Unmatched = map.Unmatched.ToList(),
                ExtraInTarget = target.Tags.Count(t => !namesOfSource.ContainsKey(t.Name)), Fingerprint = HmiFingerprint.Of(target),
                ConnectionsFingerprint = HmiFingerprint.Connections(target)
            };
            row.ConnectionsUsed = from.Connections
                .Select(c => map.For(c.Name))
                .Where(c => c != null && c != HmiTagInfo.Internal)
                .Select(c => c + " (" + target.PartnerOf(c ?? "") + ")").ToList();
            foreach (var tag in from.Tags)
            {
                var matched = map.For(tag.Connection);
                if (matched == null)
                {
                    row.NotCopied.Add(tag.Name);
                    continue;
                }
                HmiTagOperation operation;
                if (!tagsOfTarget.TryGetValue(tag.Name, out var existing))
                {
                    operation = new HmiTagOperation { Name = tag.Name, Create = true, Wanted = HmiTagCompare.Wanted(tag, matched, tag.Table) };
                    operation.Changes = ChangesOfANewTag(operation.Wanted);
                }
                else
                {
                    var changes = HmiTagCompare.Differences(tag, existing, matched);
                    if (changes.Count == 0) continue;
                    operation = new HmiTagOperation
                    {
                        Name = tag.Name, Wanted = HmiTagCompare.Wanted(tag, matched, existing.Table), Before = existing.Clone(), Changes = changes
                    };
                    var own = HmiTagCompare.ContentKey(target, existing);
                    if (own != keyOfSource[tag.Name] && common.TryGetValue(tag.Name, out var most) && own != most) operation.OwnVersion = true;
                    if (!existing.IsInternal && existing.PlcTag == tag.PlcTag && existing.DataType != tag.DataType)
                        operation.Problem = "The PLC tag is the same but the data type differs (on this panel " + existing.DataType
                            + ", on the source " + tag.DataType + "). V18 takes the data type from the PLC tag, so Super Tia cannot change it here.";
                }
                row.Operations.Add(operation);
            }
            plan.Targets.Add(row);
        }
        return plan;
    }

    /// <summary>Everything a tag that is made gets, as changes from nothing: for the screen.</summary>
    private static List<HmiPropertyChange> ChangesOfANewTag(HmiTagInfo wanted)
    {
        var changes = HmiTagProperties.Compared(wanted).Select(p => new HmiPropertyChange { Property = p, Old = "", New = wanted.Get(p) })
            .Where(c => c.New.Length > 0).ToList();
        foreach (var language in wanted.Comment.Keys.OrderBy(language => language, StringComparer.OrdinalIgnoreCase))
            changes.Add(new HmiPropertyChange { Property = "Comment:" + language, Old = "", New = wanted.Comment[language] });
        return changes;
    }

    /// <summary>Per tag name, the version most other panels have (on a tie, the one that comes first).</summary>
    private static Dictionary<string, string> CommonVersions(IEnumerable<HmiInfo> others)
    {
        var counts = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var panel in others)
            foreach (var tag in panel.Tags)
            {
                if (!counts.TryGetValue(tag.Name, out var versions)) counts[tag.Name] = versions = new Dictionary<string, int>();
                var key = HmiTagCompare.ContentKey(panel, tag);
                versions[key] = versions.TryGetValue(key, out var count) ? count + 1 : 1;
            }
        return counts.ToDictionary(pair => pair.Key,
            pair => pair.Value.Aggregate((best, next) => next.Value > best.Value ? next : best).Key, StringComparer.OrdinalIgnoreCase);
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
