using System.Collections.Generic;

namespace SuperTia.Contracts;

public class CrossReferenceReport
{
    /// <summary>Top-of-payload notices (coverage, cap stops) so client truncation cannot hide
    /// them. Additive; declared first so it serializes before plcs/sources.</summary>
    public List<string> Notices { get; set; } = new List<string>();

    /// <summary>True when any per-PLC walk stopped at a cap (source or locations budget).</summary>
    public bool Truncated { get; set; }

    public string Filter { get; set; } = CrossReferenceFilterNames.Default;

    public List<PlcCrossReferenceInfo> Plcs { get; set; } = new List<PlcCrossReferenceInfo>();

    public int TotalSourceCount { get; set; }

    public int TotalReferenceCount { get; set; }

    public int TotalLocationCount { get; set; }
}
