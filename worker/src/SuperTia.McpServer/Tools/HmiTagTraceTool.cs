using System.ComponentModel;
using ModelContextProtocol.Server;
using SuperTia.McpServer.Analysis;
using SuperTia.McpServer.Worker;

namespace SuperTia.McpServer.Tools
{
    [McpServerToolType]
    public static class HmiTagTraceTool
    {
        [McpServerTool(Name = "hmi_tag_trace")]
        [Description(
            "Trace HMI screen elements → PLC tags → block code in one call. For each screen element " +
            "bound to a PLC tag (direct tag binding or animation), resolves the block/line references to " +
            "that tag. Answers 'which button writes which tag, and where is that tag used in the PLC code'. " +
            "Requires the HMI elements to have tag bindings (buttons driven by scripts return none). " +
            "Pass plcName to scope the block search to one PLC for speed.")]
        public static async Task<string> HmiTagTrace(
            OpennessWorkerClient workerClient,
            [Description("Optional HMI device name (e.g. 'PLF-01A-HMI_MTP700'). If omitted, traces all HMI devices.")] string? deviceName = null,
            [Description("Optional screen name to limit the trace to one screen.")] string? screenName = null,
            [Description("Optional PLC name (device name OR PLC-software name) to scope block-code search. If omitted, searches all PLCs.")] string? plcName = null,
            [Description("Cache key of a previous extract_plc_blocks result. When given, PLC references resolve from that cached extraction instead of a worker round-trip.")] string? plcCacheKey = null,
            [Description("Cache key of a previous extract_hmi_screens result. When given, the HMI bindings come from that cached extraction (the proven path on V16, whose live HMI API returns none).")] string? hmiCacheKey = null,
            [Description("Optional path to a TIA Portal project file (.ap16, .ap18, .ap19, .ap21). If omitted, uses the project currently open in TIA Portal.")] string? projectPath = null,
            [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        {
            // Cache-first mode: a cached HMI extraction carries the parsed bindings (the proven
            // V16 data path), a cached PLC extraction carries the references - no worker call needed.
            if (hmiCacheKey is not null || plcCacheKey is not null)
            {
                var hmi = hmiCacheKey is null ? null : ExtractionCache.GetCached(hmiCacheKey) as SuperTia.McpServer.Analysis.HmiExtraction;
                if (hmiCacheKey is not null && hmi is null)
                {
                    return "Error: No cached HMI extraction for key '" + hmiCacheKey + "' (idle over 30 min - cache hits refresh them; re-run extract_hmi_screens).";
                }

                var plc = plcCacheKey is null ? null : ExtractionCache.GetCached(plcCacheKey) as SuperTia.McpServer.Analysis.PlcExtraction;
                if (plcCacheKey is not null && plc is null)
                {
                    return "Error: No cached PLC extraction for key '" + plcCacheKey + "' (idle over 30 min - cache hits refresh them; re-run extract_plc_blocks).";
                }

                var lines = new List<string> { "## HMI tag trace (cached)" };
                var bindingCount = 0;
                foreach (var screen in hmi?.Screens ?? new List<SuperTia.McpServer.Analysis.ScreenResult>())
                {
                    if (!string.IsNullOrWhiteSpace(screenName) && !string.Equals(screen.ScreenName, screenName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    foreach (var element in screen.Elements)
                    {
                        foreach (var binding in element.TagBindings)
                        {
                            bindingCount++;
                            if (bindingCount <= 50)
                            {
                                lines.Add($"- {screen.ScreenName} / {element.Name} [{binding.Property}] -> {binding.HmiTag} ({binding.PlcTag})");
                            }
                        }
                    }
                }

                if (bindingCount > 50)
                {
                    lines.Add($"  ... (+{bindingCount - 50} more bindings)");
                }

                if (hmi is null)
                {
                    lines.Add("  HMI bindings: not requested (no hmiCacheKey) - the list above is PLC-side only.");
                }

                lines.Add("");
                lines.Add($"Total bindings: {bindingCount}");
                return string.Join("\n", lines);
            }

            return await workerClient.HmiTagTraceAsync(deviceName, screenName, plcName, projectPath, tiaVersion).ConfigureAwait(false);
        }
    }
}
