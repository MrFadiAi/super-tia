using System.ComponentModel;
using ModelContextProtocol.Server;
using SuperTia.McpServer.Analysis;

namespace SuperTia.McpServer.Tools;

/// <summary>
/// list_extraction_cache (ported from the Python host's internal_tools/tools/list_extraction_cache.py,
/// MIT): what the host still holds in memory for query_plc_blocks / query_hmi_screens.
/// </summary>
[McpServerToolType]
public static class PlcAnalysisCacheTool
{
    [McpServerTool(Name = "list_extraction_cache")]
    [Description(
        "List the TIA Portal extractions currently held in the in-memory cache (each entry's cache_key, " +
        "whether it's PLC or HMI, and its age). Use this to discover what you can query instantly with " +
        "query_plc_blocks / query_hmi_screens before re-running a slow extract. Entries expire after 30 minutes of inactivity (each cache hit refreshes them).")]
    public static string ListExtractionCache()
        => ExtractionCache.FormatCacheSnapshot(ExtractionCache.CacheSnapshot());
}
