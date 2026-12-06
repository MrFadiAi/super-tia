using System.Collections.Generic;

namespace SuperTia.Contracts;

/// <summary>Result of ONE PLC's download (or readiness preview) — the per-item shape of
/// the batch download_plcs result.</summary>
public class PlcDownloadResultInfo
{
    public string PlcName { get; set; } = string.Empty;

    /// <summary>preview = readiness only (no CPU touched); apply = download performed.</summary>
    public string Mode { get; set; } = "preview";

    public bool Ok { get; set; }
    public string Message { get; set; } = string.Empty;

    public bool HasDownloadProvider { get; set; }
    public bool HasConfiguration { get; set; }
    public bool IsConsistent { get; set; }

    /// <summary>Blocks/types not compiled (blocks a consistentBlocksOnly download).</summary>
    public List<string> StaleBlocks { get; set; } = new();

    /// <summary>Items auto-compiled before the download (autoCompile on).</summary>
    public List<string> CompiledBlocks { get; set; } = new();

    /// <summary>Shield mode: DBs exported+deleted offline (out of the download scope) and
    /// re-imported after — their online values were never in the transfer.</summary>
    public int ShieldedDbs { get; set; }
    public int ShieldRestored { get; set; }
    public string? ShieldNotes { get; set; }

    /// <summary>Value protect: global DBs snapshotted over S7 before the download and
    /// written back byte-exactly after — live values survive the full-program transfer.</summary>
    public int ValuesProtected { get; set; }
    public int ValuesRestored { get; set; }
    public string? ValueNotes { get; set; }

    /// <summary>PG/PC routes, best-first (preview diagnostics).</summary>
    public List<string> Routes { get; set; } = new();

    /// <summary>Distinct PG/PC interface names available for this PLC (for the UI's
    /// interface picker — the plant may only be reachable via a specific adapter, e.g.
    /// a TAP/VPN adapter whose subnet shares nothing with the PLC subnet, so automatic
    /// ranking cannot know).</summary>
    public List<string> RouteInterfaces { get; set; } = new();

    /// <summary>The route the download actually used.</summary>
    public string? Route { get; set; }

    public string? State { get; set; }
    public int ErrorCount { get; set; }
    public int WarningCount { get; set; }
    public List<string> Errors { get; set; } = new();
    public List<string> Warnings { get; set; } = new();

    /// <summary>Every prompt TIA asked and how it was answered (apply mode).</summary>
    public List<PlcDownloadPromptInfo> Prompts { get; set; } = new();

    /// <summary>Password-handler state for apply mode: attached / no password provided /
    /// attach failed: … — names the broken link when a password prompt goes unhandled.</summary>
    public string? PasswordHandler { get; set; }
}

public class PlcDownloadPromptInfo
{
    public string Phase { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string Answer { get; set; } = string.Empty;
    public bool Applied { get; set; }
    public string Why { get; set; } = string.Empty;
}
