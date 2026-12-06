namespace SuperTia.Merge.Model;

/// <summary>A PLC software container of the project, as listed in snapshot.json.</summary>
public sealed class PlcInfo
{
    /// <summary>PLC software name, for example PLF-02A-PLC.</summary>
    public string Plc { get; set; } = "";

    /// <summary>Name of the device that contains the PLC software; often different from Plc.</summary>
    public string Device { get; set; } = "";

    public string Family { get; set; } = "";
}
