using System.Collections.Generic;

namespace SuperTia.Contracts;

public class CodeMatchInfo
{
    public string PlcName { get; set; } = string.Empty;

    public string BlockName { get; set; } = string.Empty;

    public string BlockType { get; set; } = string.Empty;

    public string ProgrammingLanguage { get; set; } = string.Empty;

    public int LineNumber { get; set; }

    public string Line { get; set; } = string.Empty;

    public List<string> ContextBefore { get; set; } = new();

    public List<string> ContextAfter { get; set; } = new();
}

public class CodeSearchResultInfo
{
    /// <summary>True when the 200-match cap stopped the search before the index was fully
    /// walked; MatchCount then says how many were returned. Additive, first in the payload.</summary>
    public bool Truncated { get; set; }

    public string Pattern { get; set; } = string.Empty;

    public string? PlcName { get; set; }

    public int SearchedBlockCount { get; set; }

    public int SkippedProtectedCount { get; set; }

    public int MatchCount { get; set; }

    public List<CodeMatchInfo> Matches { get; set; } = new();

    /// <summary>Named skip list ("NAME (reason)") for blocks the underlying code index
    /// could not read (know-how protected / UDT-inconsistent / unreadable) — discloses
    /// exactly what this result did NOT cover, instead of a bare count.</summary>
    public List<string> SkippedBlocks { get; set; } = new();
}
