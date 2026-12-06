using System.Text.Json;

namespace SuperTia.McpServer.Safety;

/// <summary>
/// Builds the old-to-new preview diff for tag and user-constant writes from the hashed current
/// state (the TagTableInfo list JSON the previews already fetch). Before this, every tag/constant
/// preview shipped diff:null - the reviewer saw a summary but not what changes. The diff names the
/// changed fields only ("dataType: Bool -> Int") and is honest when the table or tag is missing:
/// a creation names the addition, a missing table names the table count. Siemens-free.
/// </summary>
public static class PreviewDiffBuilder
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static string? TagDiff(
        string currentStateJson,
        string tableName,
        string? folderPath,
        string name,
        string? newName = null,
        string? dataType = null,
        string? logicalAddress = null)
    {
        var tag = FindTag(currentStateJson, tableName, folderPath, name);
        if (tag is null)
        {
            return TableExists(currentStateJson, tableName, folderPath)
                ? "+ " + name + " " + (dataType ?? "?")
                    + (string.IsNullOrEmpty(logicalAddress) ? "" : " " + logicalAddress)
                    + " (new in '" + tableName + "')"
                : TableMissingText(tableName, CountTables(currentStateJson));
        }
        var lines = new List<string>();
        if (newName is not null && newName != tag.Name) lines.Add("name: " + tag.Name + " -> " + newName);
        if (dataType is not null && dataType != tag.DataType) lines.Add("dataType: " + tag.DataType + " -> " + dataType);
        if (logicalAddress is not null && logicalAddress != tag.LogicalAddress)
            lines.Add("logicalAddress: " + tag.LogicalAddress + " -> " + logicalAddress);
        if (lines.Count == 0) return "the request changes no readable field (name, dataType, logicalAddress)";
        return string.Join("\n", lines);
    }

    public static string? TagDeleteDiff(string currentStateJson, string tableName, string? folderPath, string name)
    {
        var tag = FindTag(currentStateJson, tableName, folderPath, name);
        if (tag is null)
        {
            return TableExists(currentStateJson, tableName, folderPath)
                ? "- " + name + " (removed from '" + tableName + "')"
                : TableMissingText(tableName, CountTables(currentStateJson));
        }
        return "- " + tag.Name + " " + tag.DataType + " " + tag.LogicalAddress + " (removed)";
    }

    public static string? ConstantDiff(
        string currentStateJson,
        string tableName,
        string? folderPath,
        string name,
        string? dataType = null,
        string? value = null)
    {
        var constant = FindConstant(currentStateJson, tableName, folderPath, name);
        if (constant is null)
        {
            return TableExists(currentStateJson, tableName, folderPath)
                ? "+ " + name + " " + (dataType ?? "?") + " := " + (value ?? "?") + " (new in '" + tableName + "')"
                : TableMissingText(tableName, CountTables(currentStateJson));
        }
        var lines = new List<string>();
        if (dataType is not null && dataType != constant.DataType) lines.Add("dataType: " + constant.DataType + " -> " + dataType);
        if (value is not null && value != constant.Value) lines.Add("value: " + constant.Value + " -> " + value);
        if (lines.Count == 0) return "the request changes no readable field (dataType, value)";
        return string.Join("\n", lines);
    }

    public static string? ConstantDeleteDiff(string currentStateJson, string tableName, string? folderPath, string name)
    {
        var constant = FindConstant(currentStateJson, tableName, folderPath, name);
        if (constant is null)
        {
            return TableExists(currentStateJson, tableName, folderPath)
                ? "- " + name + " (removed from '" + tableName + "')"
                : TableMissingText(tableName, CountTables(currentStateJson));
        }
        return "- " + constant.Name + " " + constant.DataType + " := " + constant.Value + " (removed)";
    }

    private static TagSnapshot? FindTag(string state, string tableName, string? folderPath, string name)
    {
        var tables = Deserialize(state);
        if (tables is null) return null;
        var table = FindTable(tables, tableName, folderPath);
        if (table is null) return null;
        foreach (var tag in table.Tags ?? new List<TagSnapshot>())
        {
            if (string.Equals(tag.Name, name, StringComparison.Ordinal)) return tag;
        }
        return null;
    }

    private static TagSnapshot? FindConstant(string state, string tableName, string? folderPath, string name)
    {
        var tables = Deserialize(state);
        if (tables is null) return null;
        var table = FindTable(tables, tableName, folderPath);
        if (table is null) return null;
        foreach (var constant in table.UserConstants ?? new List<TagSnapshot>())
        {
            if (string.Equals(constant.Name, name, StringComparison.Ordinal)) return constant;
        }
        return null;
    }

    private static List<TagTableSnapshot>? Deserialize(string state)
    {
        if (string.IsNullOrWhiteSpace(state) || state.TrimStart().StartsWith("Error:", StringComparison.Ordinal)) return null;
        try
        {
            return JsonSerializer.Deserialize<List<TagTableSnapshot>>(state, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static TagTableSnapshot? FindTable(List<TagTableSnapshot> tables, string tableName, string? folderPath)
    {
        foreach (var table in tables)
        {
            if (!string.Equals(table.Name, tableName, StringComparison.OrdinalIgnoreCase)) continue;
            if (folderPath is not null
                && !string.Equals(table.FolderPath ?? "", folderPath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            return table;
        }
        return null;
    }

    private static bool TableExists(string state, string tableName, string? folderPath) =>
        FindTable(Deserialize(state) ?? new List<TagTableSnapshot>(), tableName, folderPath) is not null;

    private static int CountTables(string state) => Deserialize(state)?.Count ?? 0;

    private static string TableMissingText(string tableName, int count) =>
        "tag table '" + tableName + "' was not found in the current state (" + count + " table(s) read)";

    private sealed class TagTableSnapshot
    {
        public string Name { get; set; } = "";
        public string FolderPath { get; set; } = "";
        public List<TagSnapshot>? Tags { get; set; }
        public List<TagSnapshot>? UserConstants { get; set; }
    }

    private sealed class TagSnapshot
    {
        public string Name { get; set; } = "";
        public string DataType { get; set; } = "";
        public string LogicalAddress { get; set; } = "";
        public string? Value { get; set; }
    }
}
