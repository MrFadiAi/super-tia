using System.Text;

namespace SuperTia.Merge.Hmi;

/// <summary>One property of a tag that differs on the target, as "AcquisitionCycle": the value there and the one it must get.</summary>
public sealed class HmiPropertyChange
{
    public string Property { get; set; } = "";
    public string Old { get; set; } = "";
    public string New { get; set; } = "";
}

public static class HmiTagCompare
{
    /// <summary>
    /// The connection of a tag as the PLC it leads to apart from the cell code: PLF-01A-PLC and PLF-03B-PLC are
    /// the same PLC to the tags. The internal tag stays what it is.
    /// </summary>
    public static string PartnerRole(HmiInfo hmi, string connection)
    {
        if (string.Equals(connection, HmiTagInfo.Internal, StringComparison.OrdinalIgnoreCase)) return HmiTagInfo.Internal;
        var partner = hmi.PartnerOf(connection);
        return partner.Length > 0 ? HmiConnectionMap.WithoutCellCode(partner) : connection;
    }

    /// <summary>
    /// Everything that is compared, as one text: two panels with the same tag (on the connection to the same
    /// PLC) give the same key, whatever their connections are named.
    /// </summary>
    public static string ContentKey(HmiInfo hmi, HmiTagInfo tag)
    {
        var parts = new List<string> { "Connection=" + PartnerRole(hmi, tag.Connection) };
        foreach (var property in HmiTagProperties.Compared(tag)) parts.Add(property + "=" + tag.Get(property));
        foreach (var language in Languages(tag.Comment.Keys)) parts.Add("Comment:" + language + "=" + Comment(tag, language));
        return string.Join("|", parts);
    }

    /// <summary>
    /// What differs between a tag of the source and a tag of the target with the same name: every compared
    /// property as old (target) and new (source), the comment per language, and the connection when the tag of
    /// the target is not on the connection that was matched.
    /// </summary>
    public static List<HmiPropertyChange> Differences(HmiTagInfo source, HmiTagInfo target, string? matchedConnection)
    {
        var changes = new List<HmiPropertyChange>();
        foreach (var property in HmiTagProperties.Compared(source).Concat(HmiTagProperties.Compared(target)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var old = target.Get(property);
            var now = source.Get(property);
            if (!string.Equals(old, now, StringComparison.Ordinal)) changes.Add(new HmiPropertyChange { Property = property, Old = old, New = now });
        }
        foreach (var language in Languages(target.Comment.Keys.Concat(source.Comment.Keys)))
        {
            var old = Comment(target, language);
            var now = Comment(source, language);
            if (!string.Equals(old, now, StringComparison.Ordinal)) changes.Add(new HmiPropertyChange { Property = "Comment:" + language, Old = old, New = now });
        }
        if (matchedConnection != null && !string.Equals(target.Connection, matchedConnection, StringComparison.Ordinal))
            changes.Add(new HmiPropertyChange { Property = "Connection", Old = target.Connection, New = matchedConnection });
        return changes;
    }

    /// <summary>The tag of the source as it must be on the target: the same, with the connection that was matched and in the table given.</summary>
    public static HmiTagInfo Wanted(HmiTagInfo source, string? matchedConnection, string table)
    {
        var wanted = source.Clone();
        if (matchedConnection != null) wanted.Connection = matchedConnection;
        wanted.Table = table;
        return wanted;
    }

    /// <summary>Sets a compared property, the connection, or a comment ("Comment:de-DE") of a tag to a value; empty removes a comment.</summary>
    public static void Apply(HmiTagInfo tag, string property, string value)
    {
        if (property == "Connection")
        {
            tag.Connection = value;
            return;
        }
        if (property.StartsWith("Comment:", StringComparison.Ordinal))
        {
            var language = property.Substring(8);
            if (value.Length == 0) tag.Comment.Remove(language);
            else tag.Comment[language] = value;
            return;
        }
        tag.Set(property, value);
    }

    private static string Comment(HmiTagInfo tag, string language) => tag.Comment.TryGetValue(language, out var text) ? text : "";

    private static IEnumerable<string> Languages(IEnumerable<string> languages) =>
        languages.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(language => language, StringComparer.OrdinalIgnoreCase);
}

public static class HmiFingerprint
{
    /// <summary>One hash over the connections of a panel, in the order of their names.</summary>
    public static string Connections(HmiInfo hmi)
    {
        var lines = hmi.Connections.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(c => c.Name + "|" + c.Partner + "|" + c.Station);
        return Hashing.Sha256Hex(Encoding.UTF8.GetBytes(string.Join("\n", lines)));
    }

    /// <summary>
    /// One hash over the connections and every compared value of every tag of a panel, in the order of the
    /// names. It tells whether a panel is still as it was when it was read.
    /// </summary>
    public static string Of(HmiInfo hmi)
    {
        var lines = new List<string> { "connections" };
        foreach (var connection in hmi.Connections.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
            lines.Add(connection.Name + "|" + connection.Partner + "|" + connection.Station);
        lines.Add("tags");
        foreach (var tag in hmi.Tags.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
        {
            var parts = new List<string> { tag.Name, tag.Table, tag.Connection };
            foreach (var property in HmiTagProperties.All) parts.Add(tag.Get(property));
            foreach (var language in tag.Comment.Keys.OrderBy(language => language, StringComparer.OrdinalIgnoreCase))
                parts.Add("Comment:" + language + "=" + tag.Comment[language]);
            lines.Add(string.Join("|", parts));
        }
        return Hashing.Sha256Hex(Encoding.UTF8.GetBytes(string.Join("\n", lines)));
    }
}
