using System.ComponentModel;
using ModelContextProtocol.Server;
using SuperTia.McpServer.Analysis;

namespace SuperTia.McpServer.Tools;

/// <summary>
/// trace_tag / coverage_gap: connect a cached PLC extraction with a cached HMI extraction (ported
/// from the Python host's internal_tools/tools/trace_tag.py and coverage_gap.py, MIT; the pure
/// formatters live in SuperTia.McpServer.Analysis.Trace).
/// </summary>
[McpServerToolType]
public static class PlcAnalysisTraceTool
{
    [McpServerTool(Name = "trace_tag")]
    [Description(
        "Trace a single tag across BOTH a cached PLC extraction and a cached HMI extraction — connect " +
        "the HMI UI to the PLC logic. Pass the plc_cache_key (from extract_plc_blocks), the " +
        "hmi_cache_key (from extract_hmi_screens) and the tag name. Returns where the tag is used in " +
        "PLC blocks (address, data type) AND displayed/controlled on HMI screens (connection). Use this " +
        "to answer 'which HMI element drives this PLC tag' or 'where is this button's tag used in the code'.")]
    public static string TraceTag(
        [Description("cache_key returned by extract_plc_blocks.")] string plcCacheKey,
        [Description("cache_key returned by extract_hmi_screens.")] string hmiCacheKey,
        [Description("The PLC tag name to trace (case-insensitive).")] string tag)
    {
        var plc = ExtractionCache.GetCached(plcCacheKey);
        var hmi = ExtractionCache.GetCached(hmiCacheKey);

        if (plc is null)
        {
            return $"Error: No cached PLC extraction for key '{plcCacheKey}' (idle over 30 min - cache hits refresh them; re-run extract_plc_blocks).";
        }

        if (hmi is null)
        {
            return $"Error: No cached HMI extraction for key '{hmiCacheKey}' (idle over 30 min - cache hits refresh them; re-run extract_hmi_screens).";
        }

        if (plc is not PlcExtraction plcExtraction)
        {
            return $"Error: '{plcCacheKey}' is not a PLC extraction.";
        }

        if (hmi is not HmiExtraction hmiExtraction)
        {
            return $"Error: '{hmiCacheKey}' is not an HMI extraction.";
        }

        return Trace.FormatTagTrace(plcExtraction, hmiExtraction, tag);
    }

    [McpServerTool(Name = "coverage_gap")]
    [Description(
        "Commissioning gap analysis between a cached PLC extraction and a cached HMI extraction. Pass " +
        "the plc_cache_key (from extract_plc_blocks) and the hmi_cache_key (from extract_hmi_screens). " +
        "Reports tags bound in both, PLC tags with NO HMI binding (signals the operator can't see or " +
        "control), and HMI-referenced tags absent from the PLC (possible stale/orphan references). Use " +
        "it during commissioning to find missing HMI bindings or dead tag references.")]
    public static string CoverageGap(
        [Description("cache_key returned by extract_plc_blocks.")] string plcCacheKey,
        [Description("cache_key returned by extract_hmi_screens.")] string hmiCacheKey)
    {
        var plc = ExtractionCache.GetCached(plcCacheKey);
        var hmi = ExtractionCache.GetCached(hmiCacheKey);

        if (plc is null)
        {
            return $"Error: No cached PLC extraction for key '{plcCacheKey}' (idle over 30 min - cache hits refresh them; re-run extract_plc_blocks).";
        }

        if (hmi is null)
        {
            return $"Error: No cached HMI extraction for key '{hmiCacheKey}' (idle over 30 min - cache hits refresh them; re-run extract_hmi_screens).";
        }

        if (plc is not PlcExtraction plcExtraction)
        {
            return $"Error: '{plcCacheKey}' is not a PLC extraction.";
        }

        if (hmi is not HmiExtraction hmiExtraction)
        {
            return $"Error: '{hmiCacheKey}' is not an HMI extraction.";
        }

        return Trace.FormatCoverageGap(plcExtraction, hmiExtraction);
    }
}
