using SuperTia.Merge.Exports;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Diff;

/// <summary>
/// Tag tables are not compared table by table but over all tables of a PLC: tags and constants are matched by
/// name, and in which table they live is only information. The result is one pseudo object per PLC.
/// </summary>
public static class TagSummary
{
    public const string Name = "Tags and constants (all tag tables)";
    public const string Description = "PLC-wide, by name";

    public static readonly ObjectRef Ref = new(ObjectKind.TagTable, "", Name);
}

public enum TagChangeKind
{
    TagAdded,
    TagChanged,
    TagRemoved,
    ConstantAdded,
    ConstantChanged,
    ConstantRemoved
}

/// <summary>What differs between two tags or constants. Tags have no Value; constants have no Address and no ExternalWritable.</summary>
public enum TagField
{
    DataType,
    Address,
    Comment,
    ExternalWritable,
    Value
}

public sealed class TagFieldChange
{
    internal TagFieldChange(TagField field, string target, string source)
    {
        Field = field;
        Target = target;
        Source = source;
    }

    public TagField Field { get; }

    /// <summary>The value in the target.</summary>
    public string Target { get; }

    /// <summary>The value in the source: what the tag or constant has after a sync.</summary>
    public string Source { get; }

    /// <summary>The language of a comment that differs, for example "nl-NL"; empty for other fields.</summary>
    public string Culture { get; internal set; } = "";
}

/// <summary>One tag or constant that differs between a source and a target, with everything a sync needs to write it.</summary>
public sealed class TagChange
{
    public TagChangeKind Kind { get; set; }

    public string Name { get; set; } = "";

    /// <summary>The table of the tag in the target; the table of the source when the target lacks the tag.</summary>
    public string Table { get; set; } = "";

    /// <summary>The table of the tag in the source. It differs from Table when the tag lives in another table there; that is not a change.</summary>
    public string SourceTable { get; set; } = "";

    /// <summary>Data type, address, value, comment and ExternalWritable ("true", "false") of the source; what the tag has after a sync.</summary>
    public string DataType { get; set; } = "";
    public string Address { get; set; } = "";
    public string Value { get; set; } = "";
    public string Comment { get; set; } = "";

    /// <summary>As TagSet.Writable writes it: "true" or "false".</summary>
    public string Writable { get; set; } = "";

    /// <summary>The fields that differ, in the order in which they are reported.</summary>
    public List<TagFieldChange> Changes { get; } = new();

    public IEnumerable<TagField> Fields => Changes.Select(c => c.Field);

    public bool IsTag =>
        Kind == TagChangeKind.TagAdded || Kind == TagChangeKind.TagChanged || Kind == TagChangeKind.TagRemoved;

    public bool IsAdded => Kind == TagChangeKind.TagAdded || Kind == TagChangeKind.ConstantAdded;

    /// <summary>The change lines of this tag or constant, as TagSetDiff.Describe reports them.</summary>
    public List<string> Lines()
    {
        var lines = new List<string>();
        var word = IsTag ? "tag" : "constant";
        var value = IsTag ? DataType + " " + Address : DataType + " := " + Value;
        switch (Kind)
        {
            case TagChangeKind.TagAdded:
            case TagChangeKind.ConstantAdded:
                lines.Add("+ " + word + " " + Name + " : " + value + " (table " + Table + ")");
                break;
            case TagChangeKind.TagRemoved:
            case TagChangeKind.ConstantRemoved:
                lines.Add("- " + word + " " + Name + " : " + value + " (table " + Table + ")");
                break;
            default:
                foreach (var change in Changes)
                {
                    // A comment that exists in several languages says which language changed.
                    var label = Label(change.Field) + (change.Culture.Length > 0 ? " (" + change.Culture + ")" : "");
                    lines.Add("~ " + word + " " + Name + " : " + label + " " + Render(change.Field, change.Target) + " -> " + Render(change.Field, change.Source));
                }
                if (!string.Equals(Table, SourceTable, StringComparison.OrdinalIgnoreCase))
                    lines.Add("i " + word + " '" + Name + "' is in table '" + SourceTable + "' (source) and '" + Table + "' (target)");
                break;
        }
        return lines;
    }

    private static string Label(TagField field)
    {
        switch (field)
        {
            case TagField.DataType: return "data type";
            case TagField.Address: return "address";
            case TagField.Comment: return "comment";
            case TagField.ExternalWritable: return "writable from outside";
            default: return "value";
        }
    }

    private static string Render(TagField field, string value) =>
        field == TagField.Comment ? MemberDiff.Quote(value) : value;
}

/// <summary>Compares tags and user constants by name. "i" lines are information, not changes.</summary>
public static class TagSetDiff
{
    public static List<string> Describe(TagSet source, TagSet target, int maxLines = 200)
    {
        var lines = new List<string>();
        foreach (var change in Changes(source, target)) lines.AddRange(change.Lines());
        return DiffLimits.Apply(lines, maxLines);
    }

    /// <summary>
    /// Every tag and constant that the source and the target do not share, in the order of the report: tags of
    /// the source (by name), tags only in the target, then the constants likewise. A tag that only lives in
    /// another table is included with no changed field, so that the report can note it.
    /// </summary>
    public static List<TagChange> Changes(TagSet source, TagSet target)
    {
        var changes = new List<TagChange>();

        foreach (var s in source.Tags.Values.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (!target.Tags.TryGetValue(s.Name, out var t))
            {
                changes.Add(new TagChange
                {
                    Kind = TagChangeKind.TagAdded, Name = s.Name, Table = s.Table, SourceTable = s.Table,
                    DataType = s.DataType, Address = s.Address, Comment = s.Comment, Writable = TagSet.Writable(s)
                });
                continue;
            }
            var change = new TagChange
            {
                Kind = TagChangeKind.TagChanged, Name = s.Name, Table = t.Table, SourceTable = s.Table,
                DataType = s.DataType, Address = s.Address, Comment = s.Comment, Writable = TagSet.Writable(s)
            };
            if (s.DataType != t.DataType) change.Changes.Add(new TagFieldChange(TagField.DataType, t.DataType, s.DataType));
            if (s.Address != t.Address) change.Changes.Add(new TagFieldChange(TagField.Address, t.Address, s.Address));
            // Comments are compared language by language: a text that changed only in German or Dutch is a change too.
            var languages = s.Comments.Count > 1;
            foreach (var text in s.Comments)
            {
                var had = t.Comments.Where(c => string.Equals(c.Key, text.Key, StringComparison.OrdinalIgnoreCase))
                    .Select(c => c.Value).FirstOrDefault();
                if (had != text.Value)
                {
                    var comment = new TagFieldChange(TagField.Comment, had ?? "", text.Value) { Culture = languages ? text.Key : "" };
                    change.Changes.Add(comment);
                }
            }
            if (TagSet.Writable(s) != TagSet.Writable(t))
                change.Changes.Add(new TagFieldChange(TagField.ExternalWritable, TagSet.Writable(t), TagSet.Writable(s)));
            if (change.Changes.Count > 0 || !string.Equals(s.Table, t.Table, StringComparison.OrdinalIgnoreCase))
                changes.Add(change);
        }
        foreach (var t in target.Tags.Values.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (!source.Tags.ContainsKey(t.Name))
                changes.Add(new TagChange
                {
                    Kind = TagChangeKind.TagRemoved, Name = t.Name, Table = t.Table, SourceTable = t.Table,
                    DataType = t.DataType, Address = t.Address, Comment = t.Comment, Writable = TagSet.Writable(t)
                });
        }

        foreach (var s in source.Constants.Values.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (!target.Constants.TryGetValue(s.Name, out var t))
            {
                changes.Add(new TagChange
                {
                    Kind = TagChangeKind.ConstantAdded, Name = s.Name, Table = s.Table, SourceTable = s.Table,
                    DataType = s.DataType, Value = s.Value, Comment = s.Comment
                });
                continue;
            }
            var change = new TagChange
            {
                Kind = TagChangeKind.ConstantChanged, Name = s.Name, Table = t.Table, SourceTable = s.Table,
                DataType = s.DataType, Value = s.Value, Comment = s.Comment
            };
            if (s.DataType != t.DataType) change.Changes.Add(new TagFieldChange(TagField.DataType, t.DataType, s.DataType));
            if (s.Value != t.Value) change.Changes.Add(new TagFieldChange(TagField.Value, t.Value, s.Value));
            if (change.Changes.Count > 0 || !string.Equals(s.Table, t.Table, StringComparison.OrdinalIgnoreCase))
                changes.Add(change);
        }
        foreach (var t in target.Constants.Values.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (!source.Constants.ContainsKey(t.Name))
                changes.Add(new TagChange
                {
                    Kind = TagChangeKind.ConstantRemoved, Name = t.Name, Table = t.Table, SourceTable = t.Table,
                    DataType = t.DataType, Value = t.Value, Comment = t.Comment
                });
        }
        return changes;
    }
}
