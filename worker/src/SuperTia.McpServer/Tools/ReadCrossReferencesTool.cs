using System.ComponentModel;
using ModelContextProtocol.Server;
using SuperTia.McpServer.Worker;

namespace SuperTia.McpServer.Tools
{
    [McpServerToolType]
    public static class ReadCrossReferencesTool
    {
        [McpServerTool(Name = "read_cross_references")]
        [Description("Export TIA Portal cross-reference diagnostics for PLC software. Returns a bounded JSON answer (default 30 top-level sources, about 300 locations) with source objects, referenced objects, locations, access types, reference types, and skip messages; use plcName and filter to narrow further. Not available on TIA Portal V16 (its Openness API has no cross-reference service); on V16 use search_code and tag_usage instead.")]
        public static async Task<string> ReadCrossReferences(
            OpennessWorkerClient workerClient,
            [Description("Optional path to a TIA Portal project file (.ap16, .ap18, .ap19, .ap21). If omitted, uses the project currently open in TIA Portal.")] string? projectPath = null,
            [Description("Optional PLC device name. If omitted, reads cross references from all PLC software in the project.")] string? plcName = null,
            [Description("Optional cross-reference filter. Allowed values: AllObjects, ObjectsWithReferences, ObjectsWithoutReferences, UnusedObjects. Defaults to ObjectsWithReferences.")] string? filter = null,
            [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null,
            [Description("Stop after this many top-level cross-reference sources; a separate locations budget of about 10 locations per source can stop the answer earlier, and the answer names which budget stopped it. Children ride along. Default 30 — a bounded overview; raise it for a deeper export.")] int? maxSources = null)
        {
            return await workerClient.ReadCrossReferencesAsync(projectPath, plcName, filter, tiaVersion, maxSources).ConfigureAwait(false);
        }
    }
}
