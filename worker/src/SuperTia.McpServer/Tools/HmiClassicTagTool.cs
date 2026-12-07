using System.ComponentModel;
using System.Threading.Tasks;
using ModelContextProtocol.Server;
using SuperTia.McpServer.Worker;

namespace SuperTia.McpServer.Tools;

[McpServerToolType]
public static class HmiClassicTagTool
{
    [McpServerTool(Name = "list_hmi_classic_tags")]
    [Description("Read the tag tables of a CLASSIC HMI panel (WinCC Comfort, V16-era HmiTarget): " +
        "tag name plus the PLC side each tag points at (connection, PLC tag, address) when the panel " +
        "exposes it. Capped at 500 rows with an honest truncated flag. WinCC Unified panels refuse " +
        "with a pointer to list_hmi_tags; a device that is not a classic panel answers with the reason. " +
        "Read-only; the tracer uses these rows to search PLC code by the tag's PLC operand forms.")]
    public static async Task<string> ListHmiClassicTags(
        OpennessWorkerClient workerClient,
        [Description("Name of the classic HMI device (e.g. 'PLF_01A_HMI'). Omit to use the first classic panel found.")] string? deviceName = null,
        [Description("Optional path to a TIA Portal project file (.ap16, .ap18, .ap19, .ap21). If omitted, uses the project currently open in TIA Portal.")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
    {
        return await workerClient.ListHmiClassicTagsAsync(deviceName, projectPath, tiaVersion).ConfigureAwait(false);
    }
}
