using System.ComponentModel;
using System.Threading.Tasks;
using ModelContextProtocol.Server;
using SuperTia.McpServer.Worker;

namespace SuperTia.McpServer.Tools;

[McpServerToolType]
public static class ListSystemConstantsTool
{
    [McpServerTool(Name = "list_system_constants")]
    [Description("Read a PLC's system-constants tables - the hardware identifiers TIA Portal generates " +
        "(HW_LADDR, HW_ANY values, module addresses). Use it to name hard-coded literals found with search_code " +
        "(for example the input 283 names the module it addresses). Read-only; no compile, no attach side effects. " +
        "V16, V18 and V21.")]
    public static async Task<string> ListSystemConstants(
        OpennessWorkerClient workerClient,
        [Description("Optional PLC device name; a wrong name is refused with the PLCs that exist. If omitted, the project must hold exactly one PLC.")] string? plcName = null,
        [Description("Optional case-insensitive substring filter on constant name or value (for example 'HW_LADDR' or '283').")] string? filter = null,
        [Description("Stop after this many constant entries; the answer reports total and truncated so nothing is silently missing. Default: all.")] int? top = null,
        [Description("Optional path to a TIA Portal project file. If omitted, the session binding or the open project is used.")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
    {
        return await workerClient.ListSystemConstantsAsync(plcName, filter, top, projectPath, tiaVersion).ConfigureAwait(false);
    }
}
