using System.Text.Json;

namespace SuperTia.Merge.Service;

/// <summary>
/// The arguments of a roll-out action: a JSON object (MergeArgs of the worker request). Names match regardless
/// of letter case. A missing argument gives null, false or 0; a list may be a JSON array or a string with commas.
/// Never throws on a malformed value: the action then sees it as absent.
/// </summary>
public sealed class MergeArgs
{
    private readonly JsonElement? _root;

    private MergeArgs(JsonElement? root) => _root = root;

    public static MergeArgs Empty { get; } = new(null);

    /// <summary>Parses a JSON object; null, empty, whitespace or no object gives empty arguments.</summary>
    public static MergeArgs Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Empty;
        try
        {
            using var document = JsonDocument.Parse(json!);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return Empty;
            return new MergeArgs(document.RootElement.Clone());
        }
        catch (JsonException)
        {
            return Empty;
        }
    }

    /// <summary>The names given, in the letter case they were given.</summary>
    public IReadOnlyList<string> Names =>
        _root is JsonElement root ? root.EnumerateObject().Select(p => p.Name).ToList() : new List<string>();

    public bool Has(string name) => Find(name) != null;

    /// <summary>The raw value of an argument; null when it is absent or JSON null.</summary>
    public JsonElement? Raw(string name) => Find(name);

    public string? String(string name)
    {
        var element = Find(name);
        if (element == null) return null;
        try
        {
            return element.Value.ValueKind switch
            {
                JsonValueKind.String => element.Value.GetString(),
                JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => element.Value.GetRawText(),
                _ => null
            };
        }
        catch (InvalidOperationException) { return null; }
    }

    public bool Bool(string name, bool fallback = false)
    {
        var element = Find(name);
        if (element == null) return fallback;
        try
        {
            return element.Value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.String when bool.TryParse(element.Value.GetString(), out var parsed) => parsed,
                JsonValueKind.Number => element.Value.GetInt64() != 0,
                _ => fallback
            };
        }
        catch (InvalidOperationException) { return fallback; }
    }

    public int? Int(string name)
    {
        var element = Find(name);
        if (element == null) return null;
        try
        {
            return element.Value.ValueKind switch
            {
                JsonValueKind.Number => element.Value.GetInt32(),
                JsonValueKind.String when int.TryParse(element.Value.GetString(), out var parsed) => parsed,
                _ => null
            };
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or OverflowException) { return null; }
    }

    /// <summary>A list of names: a JSON array of strings, or a string with commas.</summary>
    public IReadOnlyList<string> Strings(string name)
    {
        var element = Find(name);
        if (element == null) return new List<string>();
        var result = new List<string>();
        try
        {
            if (element.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.Value.EnumerateArray())
                    if (item.ValueKind == JsonValueKind.String) Add(result, item.GetString());
            }
            else if (element.Value.ValueKind == JsonValueKind.String)
            {
                foreach (var part in (element.Value.GetString() ?? "").Split(',')) Add(result, part);
            }
        }
        catch (InvalidOperationException) { }
        return result;
    }

    private static void Add(List<string> list, string? value)
    {
        var text = (value ?? "").Trim();
        if (text.Length > 0 && !list.Contains(text, StringComparer.OrdinalIgnoreCase)) list.Add(text);
    }

    private JsonElement? Find(string name)
    {
        if (_root is not JsonElement root) return null;
        foreach (var property in root.EnumerateObject())
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) return property.Value;
        return null;
    }
}
