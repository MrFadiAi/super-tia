using System.Collections.Generic;

namespace SuperTia.Contracts;

/// <summary>One HMI tag of a WinCC Unified panel, as the read back rendered it.</summary>
public class HmiTagEntryInfo
{
    public string Name { get; set; } = string.Empty;
    public string Table { get; set; } = string.Empty;
    public string DataType { get; set; } = string.Empty;
    public string AccessMode { get; set; } = string.Empty;
    /// <summary>The connection name, or the internal sentinel "&lt;Internal tag&gt;".</summary>
    public string Connection { get; set; } = string.Empty;
    public string PlcTag { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string Scope { get; set; } = string.Empty;
    public string AcquisitionMode { get; set; } = string.Empty;
    public string AcquisitionCycle { get; set; } = string.Empty;
    public string MaxLength { get; set; } = string.Empty;
    public string TagType { get; set; } = string.Empty;
    public Dictionary<string, string> Comment { get; set; } = new();
    /// <summary>Derived from the connection sentinel: an internal tag has no PLC link.</summary>
    public bool Internal { get; set; }
}

/// <summary>One tag table of a panel with its tags (bounded).</summary>
public class HmiTagTableInfo
{
    public string Name { get; set; } = string.Empty;
    public List<HmiTagEntryInfo> Tags { get; set; } = new();
}

/// <summary>The list_hmi_tags answer: connections + tags grouped by table, bounded.</summary>
public class HmiTagsResultInfo
{
    public string DeviceName { get; set; } = string.Empty;
    public string SoftwareName { get; set; } = string.Empty;
    public List<HmiConnectionEntryInfo> Connections { get; set; } = new();
    public List<HmiTagTableInfo> TagTables { get; set; } = new();
    public int TotalCount { get; set; }
    /// <summary>True when the answer was capped (maxTags); the count shown is then not the whole panel.</summary>
    public bool Truncated { get; set; }
    /// <summary>When a single tag was requested (name filter): just that tag, or a not-found message.</summary>
    public string? NotFound { get; set; }
}

/// <summary>One HMI connection of a panel (name + partner; driver properties are never read - they crash headless TIA).</summary>
public class HmiConnectionEntryInfo
{
    public string Name { get; set; } = string.Empty;
    public string Partner { get; set; } = string.Empty;
    public string Station { get; set; } = string.Empty;
}
