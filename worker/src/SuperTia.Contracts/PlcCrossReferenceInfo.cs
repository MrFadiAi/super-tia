using System.Collections.Generic;

namespace SuperTia.Contracts;

public class PlcCrossReferenceInfo
{
    public string PlcName { get; set; } = string.Empty;

    /// <summary>True when this PLC's walk stopped at a cap (source or locations budget);
    /// Messages then carry the stopped-note. Additive.</summary>
    public bool Truncated { get; set; }

    public List<CrossReferenceSourceInfo> Sources { get; set; } = new List<CrossReferenceSourceInfo>();

    public List<string> Messages { get; set; } = new List<string>();

    public int SourceCount { get; set; }

    public int ReferenceCount { get; set; }

    public int LocationCount { get; set; }
}
