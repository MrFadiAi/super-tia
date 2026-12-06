using System.Text;
using System.Xml.Linq;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Exports;

public sealed class TagDef
{
    public string Name { get; set; } = "";
    public string Table { get; set; } = "";
    public string DataType { get; set; } = "";
    public string Address { get; set; } = "";
    public string Comment { get; set; } = "";

    /// <summary>The comment in every language the export holds, as "en-US" to text. Sync writes it language by language.</summary>
    public List<KeyValuePair<string, string>> Comments { get; set; } = new();

    /// <summary>ExternalWritable of the export: "true", "false", or empty when the default (true) is not written.</summary>
    public string ExternalWritable { get; set; } = "";
}

public sealed class ConstantDef
{
    public string Name { get; set; } = "";
    public string Table { get; set; } = "";
    public string DataType { get; set; } = "";
    public string Value { get; set; } = "";
    public string Comment { get; set; } = "";

    /// <summary>The comment in every language the export holds, as "en-US" to text.</summary>
    public List<KeyValuePair<string, string>> Comments { get; set; } = new();
}

/// <summary>One exported tag table file.</summary>
public sealed class TableSource
{
    public string GroupPath { get; set; } = "";
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
}

/// <summary>All tags and user constants of a set of tag tables, keyed by name.</summary>
public sealed class TagSet
{
    public Dictionary<string, TagDef> Tags { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, ConstantDef> Constants { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Names of the tables that were read, in order.</summary>
    public List<string> Tables { get; } = new();

    public static TagSet Read(IEnumerable<TableSource> tables)
    {
        var set = new TagSet();
        foreach (var table in tables) set.AddTable(table);
        return set;
    }

    public void AddTable(TableSource table)
    {
        // Document > SW.Tags.PlcTagTable > AttributeList (Name) + ObjectList (tags and user constants)
        var items = XDocument.Load(table.Path).Root?.Elements()
            .FirstOrDefault(e => e.Name.LocalName.StartsWith("SW.Tags.", StringComparison.Ordinal))
            ?.Child("ObjectList");
        if (!Tables.Contains(table.Name)) Tables.Add(table.Name);
        if (items == null) return;
        foreach (var item in items.Elements())
        {
            var attributes = item.Child("AttributeList");
            if (attributes == null) continue;
            var commentContainer = item.Child("ObjectList")?.Elements()
                .FirstOrDefault(e => e.Name.LocalName == "MultilingualText" && e.Attr("CompositionName") == "Comment");
            var comments = (commentContainer?.AllTexts() ?? new List<KeyValuePair<string, string>>())
                .Select(c => new KeyValuePair<string, string>(c.Key, Clean(c.Value))).ToList();
            var comment = comments.Count > 0 ? XmlExt.Pick(comments) : "";
            var name = attributes.ValueOf("Name");
            if (item.Name.LocalName == "SW.Tags.PlcTag")
                Tags[name] = new TagDef
                {
                    Name = name, Table = table.Name, DataType = attributes.ValueOf("DataTypeName"),
                    Address = attributes.ValueOf("LogicalAddress"), Comment = comment, Comments = comments,
                    ExternalWritable = attributes.ValueOf("ExternalWritable").Trim()
                };
            else if (item.Name.LocalName == "SW.Tags.PlcUserConstant")
                Constants[name] = new ConstantDef
                {
                    Name = name, Table = table.Name, DataType = attributes.ValueOf("DataTypeName"),
                    Value = attributes.ValueOf("Value"), Comment = comment, Comments = comments
                };
        }
    }

    /// <summary>
    /// The content of the set as one text, independent of the table the tags and constants live in.
    /// Two PLCs with the same fingerprint have the same tags and constants.
    /// </summary>
    public string Fingerprint()
    {
        var text = new StringBuilder();
        foreach (var t in Tags.Values.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
            text.Append("T|").Append(t.Name).Append('|').Append(t.DataType).Append('|').Append(t.Address)
                .Append('|').Append(t.Comment).Append('|').Append(Writable(t)).Append('\n');
        foreach (var c in Constants.Values.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
            text.Append("C|").Append(c.Name).Append('|').Append(c.DataType).Append('|').Append(c.Value).Append('|').Append(c.Comment).Append('\n');
        return text.ToString();
    }

    /// <summary>ExternalWritable as the source shows it; an absent attribute means writable.</summary>
    public static string Writable(TagDef tag) => tag.ExternalWritable.Length > 0 ? tag.ExternalWritable.ToLowerInvariant() : "true";

    private static string Clean(string value) => value.Replace("\r", " ").Replace("\n", " ").Trim();
}

public static class TagSetReader
{
    /// <summary>
    /// Tags and constants of all exported tag tables of one PLC in a snapshot. Tables for which skip returns
    /// true (for example protected tag tables) are left out.
    /// </summary>
    public static TagSet ReadPlc(Snapshot snapshot, string plc, Func<ManifestEntry, bool>? skip = null) =>
        TagSet.Read(snapshot.EntriesOf(plc)
            .Where(e => e.Kind == ObjectKind.TagTable && e.IsExported && !(skip?.Invoke(e) ?? false))
            .Select(e => new TableSource { GroupPath = e.GroupPath, Name = e.Name, Path = snapshot.ObjectPath(e.Hash) }));
}
