using System.Text.Json;
using System.Text.Json.Serialization;

namespace SuperTia.Merge.Hmi;

/// <summary>What is read and compared on a tag. The connection and the comment are handled apart.</summary>
public static class HmiTagProperties
{
    public static readonly string[] All =
        { "DataType", "AccessMode", "PlcTag", "Address", "Scope", "AcquisitionMode", "AcquisitionCycle", "MaxLength", "TagType" };

    /// <summary>
    /// What counts as a difference on this tag: only what V18 lets a program set (measured on the project copy,
    /// 2026-11-27). The acquisition of an internal tag and the scope of an external tag cannot be set; the maximum
    /// length follows from the data type; the address only counts when the tag has one.
    /// </summary>
    public static IReadOnlyList<string> Compared(HmiTagInfo tag)
    {
        var properties = new List<string> { "DataType", "AccessMode", "PlcTag" };
        if (tag.IsInternal) properties.Add("Scope");
        else
        {
            properties.Add("AcquisitionMode");
            properties.Add("AcquisitionCycle");
        }
        if (tag.Address.Length > 0) properties.Add("Address");
        properties.Add("TagType");
        return properties;
    }
}

/// <summary>One tag of a Unified panel, with everything TiaMerge compares and copies.</summary>
public sealed class HmiTagInfo
{
    /// <summary>What a tag has as its connection when it is not bound to a PLC.</summary>
    public const string Internal = "<Internal tag>";

    public string Name { get; set; } = "";

    /// <summary>The tag table the tag lies in. Not compared: where a tag lives is no change.</summary>
    public string Table { get; set; } = "";

    public string DataType { get; set; } = "";
    public string AccessMode { get; set; } = "";

    /// <summary>The name of the connection of the panel; <see cref="Internal"/> for an internal tag.</summary>
    public string Connection { get; set; } = "";

    public string PlcTag { get; set; } = "";
    public string Address { get; set; } = "";
    public string Scope { get; set; } = "";
    public string AcquisitionMode { get; set; } = "";
    public string AcquisitionCycle { get; set; } = "";
    public string MaxLength { get; set; } = "";
    public string TagType { get; set; } = "";

    /// <summary>The comment per language (culture name, as "de-DE").</summary>
    public Dictionary<string, string> Comment { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IsInternal => string.Equals(Connection, Internal, StringComparison.OrdinalIgnoreCase);

    /// <summary>One of the properties of <see cref="HmiTagProperties.All"/> by name.</summary>
    public string Get(string property) => property switch
    {
        "DataType" => DataType,
        "AccessMode" => AccessMode,
        "PlcTag" => PlcTag,
        "Address" => Address,
        "Scope" => Scope,
        "AcquisitionMode" => AcquisitionMode,
        "AcquisitionCycle" => AcquisitionCycle,
        "MaxLength" => MaxLength,
        "TagType" => TagType,
        _ => throw new ArgumentException("Not a compared property of a tag: " + property)
    };

    public void Set(string property, string value)
    {
        switch (property)
        {
            case "DataType": DataType = value; break;
            case "AccessMode": AccessMode = value; break;
            case "PlcTag": PlcTag = value; break;
            case "Address": Address = value; break;
            case "Scope": Scope = value; break;
            case "AcquisitionMode": AcquisitionMode = value; break;
            case "AcquisitionCycle": AcquisitionCycle = value; break;
            case "MaxLength": MaxLength = value; break;
            case "TagType": TagType = value; break;
            default: throw new ArgumentException("Not a compared property of a tag: " + property);
        }
    }

    public HmiTagInfo Clone() => new()
    {
        Name = Name, Table = Table, DataType = DataType, AccessMode = AccessMode, Connection = Connection, PlcTag = PlcTag,
        Address = Address, Scope = Scope, AcquisitionMode = AcquisitionMode, AcquisitionCycle = AcquisitionCycle,
        MaxLength = MaxLength, TagType = TagType, Comment = new Dictionary<string, string>(Comment, StringComparer.OrdinalIgnoreCase)
    };
}

/// <summary>A connection of a Unified panel: its name and the PLC it leads to.</summary>
public sealed class HmiConnectionInfo
{
    public string Name { get; set; } = "";

    /// <summary>The PLC software of the partner, for example PLF-03B-PLC; empty when the connection has none.</summary>
    public string Partner { get; set; } = "";

    /// <summary>The device (station) of the partner, for example PLF-01B-PLC_2, which is often not the device the PLC is named by.</summary>
    public string Station { get; set; } = "";
}

/// <summary>A Unified panel as TiaMerge reads it: its connections and its tags.</summary>
public sealed class HmiInfo
{
    /// <summary>The device name of the panel, as "PLF-03B-HMI_MTP700": what the user knows it by.</summary>
    public string Name { get; set; } = "";

    /// <summary>The name of the software unit in TIA Portal, as "HMI_RT_10".</summary>
    public string SoftwareName { get; set; } = "";

    public List<HmiConnectionInfo> Connections { get; set; } = new();
    public List<HmiTagInfo> Tags { get; set; } = new();

    /// <summary>The tags by name, in any letter case; the first one wins.</summary>
    public Dictionary<string, HmiTagInfo> TagsByName()
    {
        var byName = new Dictionary<string, HmiTagInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in Tags)
            if (!byName.ContainsKey(tag.Name)) byName[tag.Name] = tag;
        return byName;
    }

    /// <summary>The PLC a connection of this panel leads to; empty when the panel has no such connection.</summary>
    public string PartnerOf(string connection) =>
        Connections.FirstOrDefault(c => string.Equals(c.Name, connection, StringComparison.OrdinalIgnoreCase))?.Partner ?? "";
}

/// <summary>One reading of the HMIs of a project: every Unified panel with its connections and tags.</summary>
public sealed class HmiReading
{
    public const string FileName = "hmi.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public string ProjectPath { get; set; } = "";
    public string ReadUtc { get; set; } = "";
    public string ToolVersion { get; set; } = "";
    public List<HmiInfo> Hmis { get; set; } = new();

    /// <summary>The folder of the reading. Not in the file.</summary>
    [JsonIgnore] public string Dir { get; set; } = "";

    /// <summary>Whether the project had changes that were not saved when it was read. Not in the file.</summary>
    [JsonIgnore] public bool IsModified { get; set; }

    public HmiInfo? Find(string hmi) => Hmis.FirstOrDefault(h => string.Equals(h.Name, hmi, StringComparison.OrdinalIgnoreCase));

    public void Save(string dir)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, FileName), JsonSerializer.Serialize(this, JsonOptions) + Environment.NewLine,
            new System.Text.UTF8Encoding(false));
        Dir = dir;
    }

    /// <summary>Loads a reading. Throws <see cref="InvalidDataException"/> when the folder holds no reading.</summary>
    public static HmiReading Load(string dir)
    {
        var file = Path.Combine(dir, FileName);
        if (!File.Exists(file)) throw new InvalidDataException("Not a reading of the HMIs: " + file + " is missing.");
        try
        {
            return JsonSerializer.Deserialize<HmiReading>(File.ReadAllText(file), JsonOptions)
                ?? throw new InvalidDataException(file + " is not a reading of the HMIs: it is empty.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(file + " is not a reading of the HMIs: " + ex.Message);
        }
    }
}
