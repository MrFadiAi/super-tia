using System;

namespace SuperTia.Openness.Openness;

/// <summary>How a download was asked to answer the download dialog's questions.</summary>
public sealed class DownloadPromptOptions
{
    /// <summary>"consistent" (default, proven): answer ConsistentBlocksDownload →
    /// ConsistentDownload — the WHOLE consistent program transfers, DBs reinitialize with
    /// start values. "changed": leave the block-scope configs unanswered so TIA performs its
    /// default DELTA download — only changed blocks transfer and unchanged DBs (values
    /// included) are not touched, matching the TIA UI behavior.</summary>
    public string Scope { get; set; } = "consistent";

    public bool KeepActualValues { get; set; } = true;
    public bool StartAfterDownload { get; set; } = true;
    public bool StopBeforeDownload { get; set; } = true;
    public bool ConsistentBlocksOnly { get; set; } = true;

    /// <summary>Accept cancelling active test and commissioning functions (a running trace,
    /// a forced value, a commissioning session) so the download can go ahead.</summary>
    public bool AbortActiveTests { get; set; }

    public bool IsDeltaScope => string.Equals(Scope, "changed", StringComparison.OrdinalIgnoreCase);

    /// <summary>Shield mode: global DBs are exported+deleted offline before the download
    /// (out of the transfer scope) and re-imported after — online DB values untouched.
    /// The deletion breaks offline consistency on purpose, so the download MUST take the
    /// all-blocks route and must never recompile.</summary>
    public bool IsShieldScope => string.Equals(Scope, "shield", StringComparison.OrdinalIgnoreCase);
}

public sealed class DownloadPromptDecision
{
    public string TypeName { get; set; } = "";
    public string? Selection { get; set; }
    public bool? Checked { get; set; }
    public string Why { get; set; } = "";

    /// <summary>Abort the download instead of answering — used when answering cannot
    /// guarantee the user's intent (e.g. keep-actual-values is requested but the program
    /// cannot load without reinitializing). Guessing enum semantics here WIPED a user's
    /// live DBs once (2026-10-20); this flag makes refusal explicit.</summary>
    public bool AbortRequested { get; set; }

    public bool Answers => Selection != null || Checked != null;
}

/// <summary>
/// The answers a download gives to TIA's pre/post-download prompts, keyed by configuration
/// type name. Pure (no Siemens dependency) so the decisions are unit-testable. Selection
/// names are the enum members documented in the Openness manual ("Download configurations"),
/// applied via reflection on the prompt object's CurrentSelection/Checked properties (the
/// prompt types are not on the compile-time reference for every worker version).
/// Prompt-answer table adapted from the MIT-licensed TIA_Portal_Openness_MCP
/// (bulaofen0036-coder), Siemens/DownloadPromptPolicy.cs — verified against the V21 manual.
/// </summary>
public static class DownloadPromptPolicy
{
    public static DownloadPromptDecision Decide(string typeName, DownloadPromptOptions o)
    {
        if (o == null) throw new ArgumentNullException(nameof(o));
        var d = new DownloadPromptDecision { TypeName = typeName ?? "" };
        switch (typeName)
        {
            case "StopModules":
                return Select(d, o.StopBeforeDownload ? "StopAll" : "NoAction", "stopBeforeDownload=" + o.StopBeforeDownload);
            case "StopHSystemOrModule":
                return Select(d, o.StopBeforeDownload ? "StopModule" : "NoAction", "stopBeforeDownload=" + o.StopBeforeDownload);
            case "StopHSystem":
                return Select(d, o.StopBeforeDownload ? "StopHSystem" : "NoAction", "stopBeforeDownload=" + o.StopBeforeDownload);
            case "StartModules":
            case "StartBackupModules":
                return Select(d, o.StartAfterDownload ? "StartModule" : "NoAction", "startAfterDownload=" + o.StartAfterDownload);
            case "DataBlockReinitialization":
                // Asked when the program CANNOT load without reinitializing. The old answer
                // ("NoAction" = decline, download refused) was an unverified interpretation —
                // live, it let the download proceed and the user's DBs were reinitialized
                // (2026-10-20). With keep=true we now ABORT explicitly instead of trusting
                // enum semantics; only keep=false consents to the wipe.
                if (o.KeepActualValues)
                {
                    d.AbortRequested = true;
                    d.Why = "keeping actual values is requested, but this download requires reinitialization — aborting rather than risk wiping DB values (retry with Keep actual values OFF to consent)";
                    return d;
                }
                return Select(d, "StopPlcAndReinitialize", "keepActualValues=false: stop the PLC and reset all values, including retain data");
            case "DataBlockReinitializationOrKeepActualValues":
                return Select(d, o.KeepActualValues ? "KeepActualValues" : "StopPlcAndReinitialize", "keepActualValues=" + o.KeepActualValues);
            case "ConsistentBlocksDownload":
                if (o.IsShieldScope)
                {
                    d.Why = "shield scope: left unanswered — the DBs are out of the offline software, consistency is deliberately broken; the all-blocks route carries the transfer";
                    return d;
                }
                if (o.IsDeltaScope)
                {
                    // DELTA download: left unanswered on purpose — answering ConsistentDownload
                    // forces the WHOLE program (every DB reinitialized with start values; the
                    // live wipe, 2026-10-20). Unanswered, TIA performs its default changed-only
                    // transfer: unchanged DBs are not touched and keep their values, exactly
                    // like the TIA UI download.
                    d.Why = "delta scope: left unanswered — TIA downloads changed blocks only";
                    return d;
                }
                return Select(d, "ConsistentDownload", "download the consistent program");
            case "AllBlocksDownload":
                if (o.IsShieldScope)
                {
                    return Select(d, "DownloadAllBlocks", "shield scope: download everything present offline (DBs are shielded out) as-is, without recompiling");
                }
                if (o.IsDeltaScope)
                {
                    d.Why = "delta scope: left unanswered — changed-only transfer";
                    return d;
                }
                if (o.ConsistentBlocksOnly)
                {
                    d.Why = "consistentBlocksOnly=true: left unanswered";
                    return d;
                }
                return Select(d, "DownloadAllBlocks", "consistentBlocksOnly=false");
            case "CheckBeforeDownload":
                // The only one of these that is a check box (DownloadCheckConfiguration).
                d.Checked = true;
                d.Why = "include in the download";
                return d;
            case "AlarmTextLibrariesDownload":
                return Select(d, "ConsistentDownload", "download the alarm text libraries with the program");
            case "UserManagementDownload":
                // Users and passwords on the CPU are not the program's to overwrite.
                return Select(d, "KeepOnlineUserManagementData", "keep the user management data already on the CPU");
            case "DownloadCertificate":
                d.Why = "information only, nothing to answer";
                return d;
            case "DifferentTargetConfiguration":
                return Select(d, "AcceptAll", "download although the online modules differ from the configured ones");
            case "ActiveTestCanBeAborted":
            case "ActiveTestCanPreventDownload":
                // Somebody else's live session on the machine — cancelling is opt-in.
                return o.AbortActiveTests
                    ? Select(d, "AcceptAll", "abortActiveTests=true: active tests/commissioning functions are cancelled")
                    : Select(d, "NoAction", "abortActiveTests=false: the download stops rather than cancel active tests");
            default:
                d.Why = "not handled: TIA's default applies (the download may be refused)";
                return d;
        }
    }

    private static DownloadPromptDecision Select(DownloadPromptDecision d, string selection, string why)
    {
        d.Selection = selection;
        d.Why = why;
        return d;
    }
}
