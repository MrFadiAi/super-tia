using System.Text.Json;
using System.Text.Json.Serialization;

namespace SuperTia.Merge.Service;

/// <summary>
/// The JSON of the roll-out actions: camelCase names, enums as their C# names (WindowState "Start", "Pick",
/// "Review"; PlcSyncState "Succeeded"; HmiPanelState "PutBack"), a job's state as "running", "done", "failed" or
/// "stopped", null left out. Every screen model the actions return is serialized with it.
/// </summary>
public static class MergeJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string Serialize(object? value) => JsonSerializer.Serialize(value, Options);

    /// <summary>A model that carries other models: a dictionary is serialized as a JSON object with these names.</summary>
    public static Dictionary<string, object?> Model(params (string Name, object? Value)[] members)
    {
        var model = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, value) in members) model[name] = value;
        return model;
    }
}
