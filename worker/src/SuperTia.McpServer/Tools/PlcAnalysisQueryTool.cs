using System.ComponentModel;
using ModelContextProtocol.Server;
using SuperTia.McpServer.Analysis;

namespace SuperTia.McpServer.Tools;

/// <summary>
/// query_plc_blocks / query_hmi_screens: read a cached extraction (ported from the Python host's
/// internal_tools/tools/query_plc.py and query_hmi.py, MIT). The formatters live in
/// SuperTia.McpServer.Analysis (PlcQuery / HmiQuery) and produce the Python output texts.
/// </summary>
[McpServerToolType]
public static class PlcAnalysisQueryTool
{
    [McpServerTool(Name = "query_plc_blocks")]
    [Description(
        "Query a CACHED PLC extraction for instant follow-ups — no XML re-parse. After " +
        "extract_plc_blocks returns a cache_key, pass it here with detail='summary' (stats), " +
        "'call_tree' (caller -> callees map), 'dead_code' (FB/FC blocks with zero callers), " +
        "'block' + name (full reconstructed code + interface + calls), 'calls' / 'callers' + block " +
        "name, 'tag' + tag name (every block that uses the tag), 'search' + term (free-text grep " +
        "across all reconstructed block code), 'path' + block name (call chain from an entry OB down " +
        "to the block), 'mermaid' + optional root block (call graph as a Mermaid flowchart) or " +
        "'cycles' (mutually-recursive block groups). Use this instead of re-running extract_plc_blocks " +
        "for any question about an already-extracted PLC.")]
    public static string QueryPlcBlocks(
        [Description("The cache_key returned by extract_plc_blocks.")] string cacheKey,
        [Description("What to retrieve: 'summary', 'call_tree', 'dead_code', 'block', 'calls', 'callers', 'tag', 'search', 'path', 'mermaid' or 'cycles'.")] string detail,
        [Description("Block name (for 'block'/'calls'/'callers'/'path'), tag name (for 'tag'), search term (for 'search') or the root block (for 'mermaid'). Case-insensitive, exact name first. Not needed for 'summary'/'call_tree'/'dead_code'/'cycles'.")] string? name = null)
    {
        var result = ExtractionCache.GetCached(cacheKey);
        if (result is null)
        {
            return $"Error: No cached extraction for key '{cacheKey}'. The cache expires after 30 minutes of inactivity — re-run extract_plc_blocks to refresh it.";
        }

        if (result is not PlcExtraction plc)
        {
            return $"Error: cache_key '{cacheKey}' holds an HMI extraction, not PLC. Use the HMI extraction tool for screen queries.";
        }

        return PlcQuery.FormatPlcQuery(plc, detail, name);
    }

    [McpServerTool(Name = "query_hmi_screens")]
    [Description(
        "Query a CACHED HMI extraction for instant follow-ups — no re-parse. After extract_hmi_screens " +
        "returns a cache_key, pass it here with detail='summary' (stats), 'navigation' (screen -> target " +
        "map), 'screens' (all screens with element counts), 'orphans' (screens with no inbound " +
        "navigation), 'screen' + screen name (elements, tag bindings hmi -> plc, events, navigation), " +
        "'tag' + tag name (which screens use the PLC tag + connection/data type) or 'mermaid' + optional " +
        "root screen (navigation graph as a Mermaid flowchart). Use this instead of re-running " +
        "extract_hmi_screens for any question about an already-extracted HMI.")]
    public static string QueryHmiScreens(
        [Description("The cache_key returned by extract_hmi_screens.")] string cacheKey,
        [Description("What to retrieve: 'summary', 'navigation', 'screens', 'orphans', 'screen', 'tag' or 'mermaid'.")] string detail,
        [Description("Screen name (for 'screen'), PLC tag name (for 'tag') or the root screen (for 'mermaid'). Case-insensitive, exact name first. Not needed for 'summary'/'navigation'/'screens'/'orphans'.")] string? name = null)
    {
        var result = ExtractionCache.GetCached(cacheKey);
        if (result is null)
        {
            return $"Error: No cached extraction for key '{cacheKey}'. The cache expires after 30 minutes of inactivity — re-run extract_hmi_screens to refresh it.";
        }

        if (result is not HmiExtraction hmi)
        {
            return $"Error: cache_key '{cacheKey}' holds a PLC extraction, not HMI. Use query_plc_blocks for block queries.";
        }

        return HmiQuery.FormatHmiQuery(hmi, detail, name);
    }
}
