using System.Text.Json;
using System.Text.RegularExpressions;

namespace SuperTia.Merge.Config;

public sealed class FamilyConfig
{
    public string Name { get; set; } = "";

    /// <summary>Regular expression matched against the PLC software name.</summary>
    public string PlcNamePattern { get; set; } = "";

    /// <summary>Object names (glob) that sync never writes.</summary>
    public List<string> Protected { get; set; } = new();

    /// <summary>Object names (glob) that every command ignores.</summary>
    public List<string> Exclude { get; set; } = new();

    public bool MatchesPlc(string plcName) =>
        PlcNamePattern.Length > 0 && Regex.IsMatch(plcName, PlcNamePattern, RegexOptions.IgnoreCase);

    public bool IsProtected(string objectName) => Protected.Any(p => Glob.Matches(p, objectName));
    public bool IsExcluded(string objectName) => Exclude.Any(p => Glob.Matches(p, objectName));
}

public sealed class SyncSettings
{
    public bool Compile { get; set; } = true;
    public bool RollbackPlcOnCompileError { get; set; } = true;
}

/// <summary>Content of tiamerge.json.</summary>
public sealed class TiaMergeConfig
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public string ProjectPath { get; set; } = "";
    public int TiaVersion { get; set; } = 18;

    /// <summary>Folder for snapshots, reports and logs; relative paths are relative to the config file.</summary>
    public string StateDir { get; set; } = "state";

    public List<FamilyConfig> Families { get; set; } = new();
    public SyncSettings Sync { get; set; } = new();

    /// <summary>Absolute path of the file this configuration was loaded from; empty for a new configuration. Not part of the file.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string ConfigFilePath { get; set; } = "";

    public string FamilyOf(string plcName) =>
        Families.Where(f => f.MatchesPlc(plcName)).Select(f => f.Name).FirstOrDefault() ?? "";

    public FamilyConfig? GetFamily(string name) =>
        Families.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The family as the configuration spells its name, in any letter case; a configuration error when there is none.</summary>
    public FamilyConfig RequiredFamily(string name) =>
        GetFamily(name) ?? throw new ConfigException("Family '" + name + "' is not defined in tiamerge.json.");

    public string ResolveStateDir()
    {
        if (Path.IsPathRooted(StateDir)) return Path.GetFullPath(StateDir);
        var baseDir = ConfigFilePath.Length > 0 ? Path.GetDirectoryName(ConfigFilePath)! : Directory.GetCurrentDirectory();
        return Path.GetFullPath(Path.Combine(baseDir, StateDir));
    }

    public static TiaMergeConfig Load(string path)
    {
        if (!File.Exists(path)) throw new ConfigException("Configuration file not found: " + path);
        TiaMergeConfig config;
        try
        {
            config = JsonSerializer.Deserialize<TiaMergeConfig>(File.ReadAllText(path), JsonOptions) ?? new TiaMergeConfig();
        }
        catch (JsonException ex)
        {
            throw new ConfigException(path + " is not valid JSON: " + ex.Message);
        }
        config.ConfigFilePath = Path.GetFullPath(path);
        config.Normalize();
        config.Validate();
        return config;
    }

    public void Save(string path) =>
        File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions) + Environment.NewLine, new System.Text.UTF8Encoding(false));

    /// <summary>Throws ConfigException with a message for the user when the configuration cannot be used.</summary>
    public void Validate()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var family in Families)
        {
            if (family.Name.Trim().Length == 0) throw new ConfigException("Every family needs a name.");
            if (!names.Add(family.Name)) throw new ConfigException("Family name '" + family.Name + "' is used twice.");
            if (family.PlcNamePattern.Trim().Length == 0)
                throw new ConfigException("Family '" + family.Name + "' needs plcNamePattern.");
            try { Regex.IsMatch("x", family.PlcNamePattern, RegexOptions.IgnoreCase); }
            catch (ArgumentException ex)
            {
                throw new ConfigException("Family '" + family.Name + "' has an invalid plcNamePattern: " + ex.Message);
            }
        }
    }

    private void Normalize()
    {
        Families ??= new List<FamilyConfig>();
        Sync ??= new SyncSettings();
        foreach (var family in Families)
        {
            family.Protected ??= new List<string>();
            family.Exclude ??= new List<string>();
        }
    }
}
