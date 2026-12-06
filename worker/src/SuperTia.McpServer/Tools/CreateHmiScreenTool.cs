using System.ComponentModel;
using System.Threading.Tasks;
using ModelContextProtocol.Server;
using SuperTia.McpServer.Safety;
using SuperTia.McpServer.Worker;

namespace SuperTia.McpServer.Tools;

[McpServerToolType]
public static class CreateHmiScreenTool
{
    [McpServerTool(Name = "preview_create_hmi_screen")]
    [Description("Preview creating an EMPTY screen on a WinCC Unified panel and return a short-lived safetyToken. The screen is created without any items; item population is not available via Openness. Pass the token to create_hmi_screen after reviewing the preview.")]
    public static Task<string> PreviewCreateHmiScreen(
        OpennessWorkerClient workerClient,
        [Description("Name of the WinCC Unified HMI device to create the screen on (e.g. 'PLF_01A_HMI').")] string deviceName,
        [Description("Name for the new screen (must not already exist on the device).")] string screenName,
        [Description("Optional screen group path ('/'-separated group names); the screen is created inside that group. If omitted, created at the root screens composition.")] string? folderPath = null,
        [Description("Optional project path.")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
    {
        var target = new { deviceName, screenName, folderPath };
        var requestedInput = new { deviceName, screenName, folderPath };

        return Task.FromResult(WriteSafetyTooling.CreatePreview(
            "create_hmi_screen",
            projectPath,
            target,
            "Create an EMPTY screen '" + screenName + "' on device '" + deviceName + "'" + (folderPath is null ? "." : " in screen group '" + folderPath + "'."),
            requestedInput,
            "no current state (creation)",
            null));
    }

    [McpServerTool(Name = "create_hmi_screen")]
    [Description("Create an EMPTY screen on a WinCC Unified panel. Requires confirm=true and a safetyToken from preview_create_hmi_screen. The screen is created without any items; item population is not available via Openness, and classic HMI compositions have no Create method (they refuse with an honest error).")]
    public static async Task<string> CreateHmiScreen(
        OpennessWorkerClient workerClient,
        [Description("Name of the WinCC Unified HMI device to create the screen on.")] string deviceName,
        [Description("Name for the new screen (must not already exist on the device).")] string screenName,
        [Description("Set to true to confirm the write operation. Required safety flag - operation is rejected when false.")] bool confirm = false,
        [Description("Safety token returned by preview_create_hmi_screen for this exact write request.")] string? safetyToken = null,
        [Description("Optional screen group path ('/'-separated group names); the screen is created inside that group. If omitted, created at the root screens composition.")] string? folderPath = null,
        [Description("Optional project path.")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
    {
        if (!confirm)
        {
            return "Operation not confirmed. Set confirm=true to proceed with the HMI screen creation.";
        }

        var target = new { deviceName, screenName, folderPath };
        var requestedInput = new { deviceName, screenName, folderPath };

        var safety = await WriteSafetyTooling.ValidateForApplyAsync(
            safetyToken,
            "preview_create_hmi_screen",
            "create_hmi_screen",
            projectPath,
            target,
            requestedInput,
            () => Task.FromResult("no current state (creation)")).ConfigureAwait(false);

        if (!safety.IsValid)
        {
            return safety.Error!;
        }

        var result = await workerClient.CreateHmiScreenAsync(deviceName, screenName, folderPath, projectPath, tiaVersion).ConfigureAwait(false);

        WriteSafetyService.Shared.AppendAudit(
            "create_hmi_screen",
            projectPath,
            target,
            requestedInput,
            safety.CurrentState,
            result);

        return result;
    }
}
