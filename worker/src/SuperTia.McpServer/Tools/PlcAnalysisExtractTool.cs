using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using SuperTia.Contracts;
using SuperTia.McpServer.Analysis;
using SuperTia.McpServer.Worker;

namespace SuperTia.McpServer.Tools;

/// <summary>
/// extract_plc_blocks / extract_hmi_screens: parse a PLC or an HMI once, cache the rich result and
/// return a compact summary with the cache key (ported from the Python host's
/// internal_tools/tools/extract_plc.py and extract_hmi.py, MIT). Each tool has two data sources:
/// the classic offline one (folder of exported XML / project folder with compiled HMI screens) and
/// the live one (PLC or HMI device of the open TIA Portal project, read through the worker).
/// </summary>
[McpServerToolType]
public static class PlcAnalysisExtractTool
{
    [McpServerTool(Name = "extract_plc_blocks")]
    [Description(
        "Extract and analyze the PLC program blocks of one PLC — either live from the open TIA Portal " +
        "project (plcName, no export needed) or from a folder of exported Openness XML (blocksPath, " +
        "typically the 'DATA_Program blocks' folder). Parses block interfaces, SCL/STL code, tag " +
        "cross-references and call trees, caches the result for 30 minutes of inactivity and returns a summary table " +
        "of all blocks. Use the returned cache_key with query_plc_blocks to read a block's code, trace " +
        "a tag or draw the call tree.")]
    public static async Task<string> ExtractPlcBlocks(
        OpennessWorkerClient workerClient,
        RequestContext<CallToolRequestParams>? context = null,
        [Description("PLC to read live from the open TIA Portal project (device or PLC-software name, e.g. 'PLC_1' or 'PLF-01A-PLC_2'). Omit to use blocksPath instead.")] string? plcName = null,
        [Description("Optional path to a TIA Portal project file (.ap16, .ap18, .ap21). If omitted, uses the project currently open in TIA Portal.")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null,
        [Description("Folder with exported TIA Portal block XML files (the 'DATA_Program blocks' folder of an export). When given, the folder is analysed instead of a live PLC — no TIA Portal contact.")] string? blocksPath = null,
        [Description("PLC tags folder that belongs to blocksPath (tag table XML exports). Defaults to '<blocksPath>/PLC tags' when not specified.")] string? tagsPath = null)
    {
        // --- Source 1: a folder of exported Openness XML (the Python tool's only source) ---------
        if (!string.IsNullOrWhiteSpace(blocksPath))
        {
            if (!Directory.Exists(blocksPath))
            {
                return $"Error: Directory not found: {blocksPath}";
            }

            try
            {
                var result = await Task.Run(() => PlcParser.ParsePlcDirectory(blocksPath, tagsPath)).ConfigureAwait(false);
                var fullBlocksPath = Path.GetFullPath(blocksPath);
                var cacheKey = ExtractionCache.CacheResult(fullBlocksPath, result, "plc", fullBlocksPath, null);
                return LiveExtraction.FormatExtractPlcSummary(result, cacheKey, LiveExtraction.BaseName(blocksPath));
            }
            catch (Exception ex)
            {
                return $"Error extracting PLC blocks: {ex.Message}";
            }
        }

        if (string.IsNullOrWhiteSpace(plcName))
        {
            return "Error: extract_plc_blocks needs blocksPath (a folder of exported Openness XML) or plcName (a PLC of the open project).";
        }

        // --- Source 2: a PLC of the open project, read live through the worker -------------------
        Action<WorkerProgress>? onProgress = null;
        var token = context?.Params?.ProgressToken;
        if (token.HasValue)
        {
            onProgress = p =>
            {
                try
                {
                    context!.Server.NotifyProgressAsync(token.Value, new ProgressNotificationValue
                    {
                        Progress = p.Done,
                        Total = p.Total,
                        Message = p.Message,
                    }).GetAwaiter().GetResult();
                }
                catch
                {
                    // a lost progress tick must never fail the operation
                }
            };
        }
        var (blocks, error) = await workerClient.ExtractPlcBlocksTypedAsync(plcName, projectPath, tiaVersion, onProgress).ConfigureAwait(false);
        if (error is not null)
        {
            return error;
        }

        if (blocks is null || blocks.Count == 0)
        {
            return $"Error: No blocks found for PLC '{plcName}'. Check the exact name with list_plcs.";
        }

        var (tables, tagsError) = await workerClient.ListTagTablesTypedAsync(plcName, projectPath, tiaVersion).ConfigureAwait(false);
        if (tagsError is not null)
        {
            // The extraction still works; tag references just stay "(not in tag table)".
            Console.Error.WriteLine($"[EXTRACT_PLC_BLOCKS] tag tables of '{plcName}' not read: {tagsError}");
        }

        var project = string.IsNullOrWhiteSpace(projectPath)
            ? await workerClient.FindOpenProjectNameAsync(tiaVersion).ConfigureAwait(false)
            : projectPath.Trim();
        // Provenance: explicit path (normalized) wins, else the session binding's path, else the scanned name.
        var provenance = !string.IsNullOrWhiteSpace(projectPath)
            ? Path.GetFullPath(projectPath.Trim())
            : (workerClient.BoundProjectPath ?? project);
        var sourceName = $"plc:{plcName}@{provenance}";

        var liveResult = LiveExtraction.BuildLiveExtraction(sourceName, plcName, blocks, tables ?? Array.Empty<SuperTia.Contracts.TagTableInfo>());
        var liveCacheKey = ExtractionCache.CacheResult(sourceName, liveResult, "plc", provenance, tiaVersion);
        return LiveExtraction.FormatExtractPlcSummary(liveResult, liveCacheKey, plcName);
    }

    [McpServerTool(Name = "extract_hmi_screens")]
    [Description(
        "Extract and analyze HMI screens — either live from one HMI device of the open TIA Portal project " +
        "(deviceName) or scraped from the compiled screen files under a project folder's IM/HMI tree " +
        "(projectPath, no TIA Portal contact). Parses UI elements, events, real screen names, navigation " +
        "(ChangeScreen and OpenScreenInPopup), and PLC tag bindings (HMITags.xlsx when present; otherwise " +
        "the compiled tag-name catalog in dpIdentification.rdf proves presence, connection/PLC tag unknown). " +
        "Saved/deltas change-set copies are excluded, a newest instance without screens no longer blanks " +
        "the extraction (Context/screens is used when Saved has none), and a Compile.dirty marker newer " +
        "than the newest screen file surfaces as a staleness warning. Screens are addressable by file name " +
        "(screen_<id>.rdf). Caches for 30 minutes of inactivity; use the returned cache_key with " +
        "query_hmi_screens for follow-up questions.")]
    public static async Task<string> ExtractHmiScreens(
        OpennessWorkerClient workerClient,
        [Description("HMI device to read live from the open TIA Portal project (e.g. 'HMI_1'). When given, the live device is used instead of a project folder.")] string? deviceName = null,
        [Description("Project root directory containing 'IM/HMI/I/' with compiled screen RDF files (or the project file .ap16/.ap18/.ap21 — its folder is used); with deviceName, the project the device lives in. If omitted for a live extraction, the project currently open in TIA Portal is used.")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21) for the live extraction. Omit for auto-detect.")] int? tiaVersion = null,
        [Description("Path to HMITags.xlsx (the TIA tag export). If not specified, DATA_HMI/HMITags.xlsx then HMITags.xlsx under the project folder are probed.")] string? hmiTagsPath = null,
        [Description("HMI instance ID to extract from the project folder's IM/HMI/I tree. Auto-detects the latest instance if not specified.")] int? instanceId = null)
    {
        try
        {
            // --- Source 1: one HMI device of the open project, read live through the worker --------
            if (!string.IsNullOrWhiteSpace(deviceName))
            {
                var (devices, error) = await workerClient.BrowseHmiScreensTypedAsync(deviceName, projectPath, null, tiaVersion).ConfigureAwait(false);
                if (error is not null)
                {
                    return error;
                }

                if (devices is null || devices.Count == 0)
                {
                    return $"Error: No HMI device named '{deviceName}' found in the project.";
                }

                var project = string.IsNullOrWhiteSpace(projectPath)
                    ? await workerClient.FindOpenProjectNameAsync(tiaVersion).ConfigureAwait(false)
                    : projectPath.Trim();

                var hmiTags = new Dictionary<string, HmiTagRow>(StringComparer.Ordinal);
                if (!string.IsNullOrWhiteSpace(projectPath))
                {
                    hmiTags = HmiParser.LoadHmiTags(LiveExtraction.ResolveHmiTagsPath(LiveExtraction.ResolveProjectDirectory(projectPath), hmiTagsPath));
                }
                else if (!string.IsNullOrWhiteSpace(hmiTagsPath))
                {
                    hmiTags = HmiParser.LoadHmiTags(hmiTagsPath);
                }

                // Provenance: explicit path wins, else the binding's path, else the scanned name.
                var hmiProvenance = !string.IsNullOrWhiteSpace(projectPath)
                    ? Path.GetFullPath(projectPath.Trim())
                    : (workerClient.BoundProjectPath ?? project);
                var sourceName = $"hmi:{deviceName}@{hmiProvenance}";
                var liveResult = HmiParser.FromLiveDevices(devices, hmiTags, HmiParser.ProjectName(project));
                var liveCacheKey = ExtractionCache.CacheResult(sourceName, liveResult, "hmi", hmiProvenance, tiaVersion);
                return LiveExtraction.FormatExtractHmiSummary(liveResult, liveCacheKey, deviceName);
            }

            // --- Source 2: the compiled runtime files under <project>\IM\HMI\I\<id>\...\*.rdf -------
            if (string.IsNullOrWhiteSpace(projectPath))
            {
                return "Error: extract_hmi_screens needs projectPath (a project folder or file with compiled HMI screens) or deviceName (an HMI device of the open project).";
            }

            var projectDirectory = LiveExtraction.ResolveProjectDirectory(projectPath);
            if (!Directory.Exists(projectDirectory))
            {
                return $"Error: Directory not found: {projectPath}";
            }

            var result = await Task.Run(() => HmiParser.ParseHmiProject(projectDirectory, LiveExtraction.ResolveHmiTagsPath(projectDirectory, hmiTagsPath), instanceId)).ConfigureAwait(false);
            var fullProjectDir = Path.GetFullPath(projectDirectory);
            var cacheKey = ExtractionCache.CacheResult(fullProjectDir, result, "hmi", fullProjectDir, null);
            return LiveExtraction.FormatExtractHmiSummary(result, cacheKey, LiveExtraction.BaseName(projectPath));
        }
        catch (Exception ex)
        {
            return $"Error extracting HMI screens: {ex.Message}";
        }
    }
}
