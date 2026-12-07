using System.ComponentModel;
using ModelContextProtocol.Server;
using SuperTia.McpServer.Worker;

namespace SuperTia.McpServer.Tools;

[McpServerToolType]
public static class ProtectionTools
{
    [McpServerTool(Name = "protection_report")]
    [Description("Read-only per-PLC security report for a live CPU: protection level and the full SZL security record, the behavioral PUT/GET verdict (a probe read decides, not a guess), CPU run/stop, order code, know-how-protected block count and the external-writable tag share (from the project when the CPU is targeted by name; counts are omitted when targeted by explicit IP). User names are reported; passwords are never read.")]
    public static async Task<string> ProtectionReport(
        OpennessWorkerClient workerClient,
        [Description("The PLC's device or software name; resolves IP/rack/slot from the project's hardware configuration.")] string? cpu = null,
        [Description("Explicit CPU IP; skips the project session (block/tag counts are then omitted honestly).")] string? ip = null,
        [Description("Rack number (S7-1500 default 0).")] int? rack = null,
        [Description("Slot number (S7-1500 default 1).")] int? slot = null,
        [Description("Session password for protection levels 2+ (read-enabling only).")] string? password = null,
        [Description("Optional path to a TIA Portal project file.")] string? projectPath = null,
        [Description("Optional audit actor; the app overwrites this per session, so scripts cannot spoof it.")] string? actor = null,
        [Description("TIA Portal major version (16, 18, 21).")] int? tiaVersion = null)
    {
        return await workerClient.ProtectionReportAsync(cpu, ip, rack, slot, password, projectPath, tiaVersion).ConfigureAwait(false);
    }

    [McpServerTool(Name = "hmi_users_read")]
    [Description("Read-only: the webserver, simple-webserver and OPC UA users of the project's HMI/PC devices, with permission structure. User names are reported; passwords are never read, set, or echoed. Unified and classic devices alike; per-item honest refusals where a feature is absent.")]
    public static async Task<string> HmiUsersRead(
        OpennessWorkerClient workerClient,
        [Description("Optional device name to scope the read to one device.")] string? deviceName = null,
        [Description("Optional path to a TIA Portal project file.")] string? projectPath = null,
        [Description("Optional audit actor; the app overwrites this per session.")] string? actor = null,
        [Description("TIA Portal major version (16, 18, 21).")] int? tiaVersion = null)
    {
        return await workerClient.HmiUsersReadAsync(deviceName, projectPath, tiaVersion).ConfigureAwait(false);
    }

    [McpServerTool(Name = "project_users_read")]
    [Description("Read-only: the project users, roles and anonymous-user presence via the Umac configurator (TIA V17+; V16 refuses honestly). Names and structure only - passwords are never read.")]
    public static async Task<string> ProjectUsersRead(
        OpennessWorkerClient workerClient,
        [Description("Optional path to a TIA Portal project file.")] string? projectPath = null,
        [Description("Optional audit actor; the app overwrites this per session.")] string? actor = null,
        [Description("TIA Portal major version (16, 18, 21).")] int? tiaVersion = null)
    {
        return await workerClient.ProjectUsersReadAsync(projectPath, tiaVersion).ConfigureAwait(false);
    }
}
