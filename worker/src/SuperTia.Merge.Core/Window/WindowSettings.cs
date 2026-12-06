using System.Text.Json;

namespace SuperTia.Merge.Window;

/// <summary>
/// What the window remembers for a project: which PLC groups are ticked for the reading, whether it
/// copies PLCs or HMI tags, and which objects are always left out when copying from a PLC. Kept in
/// window-settings.json in the state folder of the settings in use.
/// </summary>
public sealed class WindowSettings
{
    public const string FileName = "window-settings.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    /// <summary>The groups that are not ticked. A group that is not named is ticked.</summary>
    public List<string> UntickedFamilies { get; set; } = new();

    /// <summary><see cref="CopyKinds.Plcs"/> or <see cref="CopyKinds.Hmi"/>.</summary>
    public string CopyKind { get; set; } = CopyKinds.Plcs;

    /// <summary>
    /// The project (its file name) whose second step of setting up is still to do: choosing the objects that hold
    /// each PLC's own values. That step comes after a reading; empty when there is none.
    /// </summary>
    public string OwnValuesStepOf { get; set; } = "";

    public static class CopyKinds
    {
        public const string Plcs = "Plcs";
        public const string Hmi = "HmiTags";
    }

    /// <summary>
    /// Per PLC with the change, the objects that are always left out when copying from it: exact names.
    /// Only the window for PLCs uses it.
    /// </summary>
    public Dictionary<string, List<string>> AlwaysLeftOut { get; set; } = new();

    /// <summary>
    /// The objects that are always left out when copying from this PLC; empty when there are none.
    /// It is the list as it is kept: a new rule puts another list in its place and never changes this
    /// one, so it is safe to go through this list while a rule is set.
    /// </summary>
    public IReadOnlyList<string> LeftOutFrom(string plc)
    {
        foreach (var pair in AlwaysLeftOut)
            if (string.Equals(pair.Key, plc, StringComparison.OrdinalIgnoreCase) && pair.Value != null) return pair.Value;
        return Array.Empty<string>();
    }

    /// <summary>What is always left out when copying from this PLC. Nothing: then the PLC is no longer named.</summary>
    public void SetLeftOutFrom(string plc, IReadOnlyList<string> objects)
    {
        // Every spelling of the PLC goes: a file edited by hand can name it twice.
        var spellings = AlwaysLeftOut.Keys.Where(k => string.Equals(k, plc, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var key in spellings) AlwaysLeftOut.Remove(key);
        if (objects.Count > 0) AlwaysLeftOut.Add(spellings.Count > 0 ? spellings[0] : plc, objects.ToList());
    }

    public bool IsTicked(string family) => !UntickedFamilies.Contains(family, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The settings of a state folder. A missing or unreadable file gives the defaults: every group ticked.
    /// Never throws.
    /// </summary>
    public static WindowSettings Load(string stateDir)
    {
        try
        {
            var file = Path.Combine(stateDir, FileName);
            if (!File.Exists(file)) return new WindowSettings();
            var settings = JsonSerializer.Deserialize<WindowSettings>(File.ReadAllText(file), JsonOptions);
            if (settings == null) return new WindowSettings();
            settings.UntickedFamilies ??= new List<string>();
            settings.AlwaysLeftOut ??= new();
            settings.OwnValuesStepOf ??= "";
            if (settings.CopyKind != CopyKinds.Hmi) settings.CopyKind = CopyKinds.Plcs;
            return settings;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException)
        {
            return new WindowSettings();
        }
    }

    /// <summary>
    /// Writes the settings. False when the file could not be written: the choice then counts for this run only.
    /// </summary>
    public bool Save(string stateDir)
    {
        try
        {
            Directory.CreateDirectory(stateDir);
            File.WriteAllText(Path.Combine(stateDir, FileName), JsonSerializer.Serialize(this, JsonOptions) + Environment.NewLine,
                new System.Text.UTF8Encoding(false));
            return true;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            return false;
        }
    }
}
