using System.ComponentModel;
using ModelContextProtocol.Server;
using SuperTia.McpServer.Worker;

namespace SuperTia.McpServer.Tools
{
    [McpServerToolType]
    public static class GetBlockContentTool
    {
        [McpServerTool(Name = "get_block_content")]
        [Description("Export a PLC block to its SIMATIC SD (YAML) representation. Supports all block languages: SCL, LAD, FBD, GRAPH, STL, and Data Blocks.")]
        public static async Task<string> GetBlockContent(
            OpennessWorkerClient workerClient,
            [Description("Block path: 'BlockName' for first PLC, or 'PLC_1/BlockName' to target a specific PLC. Optional suffix like ' [OB1]' is stripped automatically.")] string blockPath,
            [Description("Optional path to a TIA Portal project file (.ap16, .ap18, .ap19, .ap21). If omitted, uses the project currently open in TIA Portal.")] string? projectPath = null,
            [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null,
            [Description("DIAGNOSTIC ONLY: return the raw tokenized Openness export XML BEFORE source reconstruction, to inspect why reconstruction drops content (e.g. a CALL losing its parameter pins). Output is large and unreadable — do NOT use for normal reads.")] bool raw = false,
            [Description("DIAGNOSTIC: return TIA Portal's own source text of the block (what 'generate externals' produces — the text TIA itself renders in the editor) instead of Super Tia's reconstruction. For the accuracy comparison of the two. Read-only beyond the consistency compile a stale block may get.")] bool source = false)
        {
            return await workerClient.GetBlockContentAsync(blockPath, projectPath, tiaVersion, raw: raw, source: source).ConfigureAwait(false);
        }
    }
}
