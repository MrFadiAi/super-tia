namespace SuperTia.Contracts;

/// <summary>One system-constant row of a PLC's system-constants tables (list_system_constants).</summary>
public sealed class SystemConstantEntry
{
    public SystemConstantEntry(string table, string name, string value, string? dataType)
    {
        Table = table;
        Name = name;
        Value = value;
        DataType = dataType;
    }

    public string Table { get; }
    public string Name { get; }
    public string Value { get; }
    public string? DataType { get; }
}

/// <summary>The pure filter+cap core of list_system_constants: case-insensitive substring on
/// name or value, then the top cap. Total counts the FILTERED entries (the honest "how many
/// matched"); Truncated says whether the cap cut any of them (A16).</summary>
public static class SystemConstantFilter
{
    public static (int Total, IReadOnlyList<SystemConstantEntry> Constants, bool Truncated) FilterAndCap(
        IReadOnlyList<SystemConstantEntry> entries, string? filter, int? top)
    {
        var matched = entries;
        if (!string.IsNullOrWhiteSpace(filter))
        {
            matched = entries.Where(e =>
                e.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                e.Value.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        }

        var cap = top is > 0 ? Math.Min(top.Value, matched.Count) : matched.Count;
        var list = matched.Take(cap).ToList();
        return (matched.Count, list, matched.Count > list.Count);
    }
}
