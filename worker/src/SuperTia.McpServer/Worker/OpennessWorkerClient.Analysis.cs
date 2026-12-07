using System.Text.Json;
using SuperTia.Contracts;
using SuperTia.McpServer.Analysis;

namespace SuperTia.McpServer.Worker;

/// <summary>
/// Client-side helpers of the analysis tools (extract_plc_blocks / extract_hmi_screens with a live
/// source): typed views of three existing worker payloads, and the name of the open project for
/// the cache keys of live extractions. Nothing here talks to TIA Portal beyond what the wrapped
/// methods already do.
/// </summary>
public partial class OpennessWorkerClient
{
    private static readonly TimeSpan OpenProjectScanTimeout = TimeSpan.FromSeconds(60);

    /// <summary>extract_plc_blocks: every block of one PLC with its readable source and its Openness XML.</summary>
    public async Task<(IReadOnlyList<LiveBlockInfo>? Blocks, string? Error)> ExtractPlcBlocksTypedAsync(
        string? plcName, string? projectPath, int? tiaVersion, Action<WorkerProgress>? onProgress = null)
    {
        var payload = await ExtractPlcBlocksAsync(plcName, projectPath, tiaVersion, onProgress).ConfigureAwait(false);
        return LiveExtraction.ParseExtractedBlocks(payload);
    }

    /// <summary>list_tag_tables: the PLC tags of one PLC, in the Python plc_tags shape.</summary>
    public async Task<(IReadOnlyList<TagTableInfo>? Tables, string? Error)> ListTagTablesTypedAsync(
        string? plcName, string? projectPath, int? tiaVersion)
    {
        var payload = await ListTagTablesAsync(plcName, projectPath, tiaVersion).ConfigureAwait(false);
        return LiveExtraction.ParseTagTables(payload);
    }

    /// <summary>browse_hmi_screens in detail mode: the parsed screen structure of one HMI device.</summary>
    public async Task<(IReadOnlyList<HmiDeviceInfo>? Devices, string? Error)> BrowseHmiScreensTypedAsync(
        string? deviceName, string? projectPath, string? screenName, int? tiaVersion)
    {
        var payload = await BrowseHmiScreensAsync(deviceName, projectPath, "detail", screenName, tiaVersion).ConfigureAwait(false);
        return LiveExtraction.ParseHmiDevices(payload);
    }

    /// <summary>
    /// Name of the project that is open in TIA Portal, for the "plc:&lt;name&gt;@&lt;project&gt;" cache
    /// key of a live extraction made without a projectPath. Uses scan_project on the requested
    /// version, or on every installed version in turn (like scan_open_projects). Best effort:
    /// "open project" when no scan yields a project.
    /// </summary>
    public async Task<string> FindOpenProjectNameAsync(int? tiaVersion)
    {
        var versions = new List<int>();
        if (tiaVersion is int requested)
        {
            versions.Add(requested);
        }
        else
        {
            var versionResult = await GetTiaVersionAsync().ConfigureAwait(false);
            if (!versionResult.StartsWith("Error:", StringComparison.Ordinal))
            {
                try
                {
                    using var doc = JsonDocument.Parse(versionResult);
                    if (doc.RootElement.TryGetProperty("installedVersions", out var installed))
                    {
                        foreach (var v in installed.EnumerateArray())
                        {
                            if (v.TryGetProperty("majorVersion", out var major) && major.TryGetInt32(out var number))
                            {
                                versions.Add(number);
                            }
                        }
                    }
                }
                catch (JsonException)
                {
                    // fall through: no version known
                }
            }
        }

        foreach (var version in versions)
        {
            string scan;
            try
            {
                scan = await ScanProjectAsync(version, OpenProjectScanTimeout).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
            {
                continue;
            }

            if (scan.StartsWith("Error:", StringComparison.Ordinal))
            {
                continue;
            }

            var project = ScanResultMapper.Map(scan, version, string.Empty);
            if (project.Error is null && !string.IsNullOrWhiteSpace(project.Name))
            {
                return project.Name;
            }
        }

        return "open project";
    }
}
