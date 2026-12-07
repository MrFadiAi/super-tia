using System.Text.Json;

namespace SuperTia.McpServer.Worker;

/// <summary>
/// One PLC of a scanned project, carrying BOTH names:
/// the hardware DEVICE name (what tools key on — browse_project_tree paths, call_graph,
/// block paths) and the PLC SOFTWARE name (what users see and know — a copied device
/// keeps the stale software name of its source, so the two can differ, e.g.
/// device "PLF-01A-PLC_9" containing software "PLF-00A-PLC_MASTER").
/// </summary>
public sealed record PlcDevicePair(string DeviceName, string SoftwareName);

/// <summary>Summary of one open project produced by <c>scan_open_projects</c>.</summary>
public sealed class ScannedProject
{
    public string Name { get; set; } = "";
    public int Version { get; set; }
    public string DisplayName { get; set; } = "";
    public List<string> PlcNames { get; set; } = new();
    public List<string> DeviceNames { get; set; } = new();
    /// <summary>Device↔software mapping per PLC (aligned with <see cref="PlcNames"/> by tree order).</summary>
    public List<PlcDevicePair> PlcDevices { get; set; } = new();
    /// <summary>Additive: device↔software mapping per HMI panel (HmiSoftware/HmiTarget/Unified
    /// software). An older worker's payload carries no hmiDevices field; JSON binding then leaves
    /// this an empty list, which the picker treats as its fallback signal.</summary>
    public List<PlcDevicePair> HmiDevices { get; set; } = new();
    public int DeviceCount { get; set; }
    public int BlockCount { get; set; }
    public int TagTableCount { get; set; }
    public string? Error { get; set; }

    /// <summary>True with an error that says the TIA Portal of the version does not trust the worker: nothing was read, and the person can approve Super Tia or let TIA Portal ask (see TrustQuestion).</summary>
    public bool NeedsApproval { get; set; }

    /// <summary>The open project itself, from the scan payload; the picker shows the card without a second attach.</summary>
    public string? ProjectName { get; set; }

    public string? ProjectPath { get; set; }

    public bool? IsModified { get; set; }
}

/// <summary>
/// Maps the worker's lightweight <c>scan_project</c> payload (ProjectScanReader output:
/// names + pairing + counts) to a <see cref="ScannedProject"/>. The payload already
/// matches the historical contract shape (camelCase), so this is deserialize + version
/// stamping — pure and Siemens-free, link-compiled into the test project.
/// </summary>
public static class ScanResultMapper
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static ScannedProject Map(string scanJson, int version, string displayName)
    {
        try
        {
            var project = JsonSerializer.Deserialize<ScannedProject>(scanJson, JsonOptions)
                          ?? new ScannedProject();
            project.Version = version;
            project.DisplayName = displayName;
            // The worker payload carries the lists; DeviceCount is derived here exactly as
            // the old tree parser derived it (deviceNames.Count).
            project.DeviceCount = project.DeviceNames.Count;
            // An empty ProjectName means the payload carried none (an older worker): the caller then reads it itself.
            if (string.IsNullOrEmpty(project.ProjectName)) project.ProjectName = null;
            if (string.IsNullOrEmpty(project.ProjectPath)) project.ProjectPath = null;
            return project;
        }
        catch (JsonException)
        {
            return new ScannedProject
            {
                Name = "Unknown Project",
                Version = version,
                DisplayName = displayName
            };
        }
    }
}
