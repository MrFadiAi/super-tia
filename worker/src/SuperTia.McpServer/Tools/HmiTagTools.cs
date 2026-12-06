using System.ComponentModel;
using System.Threading.Tasks;
using ModelContextProtocol.Server;
using SuperTia.McpServer.Safety;
using SuperTia.McpServer.Worker;

namespace SuperTia.McpServer.Tools;

[McpServerToolType]
public static class HmiTagTools
{
    [McpServerTool(Name = "list_hmi_tags")]
    [Description("List the tags of one WinCC Unified HMI panel grouped by tag table, with the panel's HMI connections. " +
        "A tag's connection names the PLC link it reads/writes; '<Internal tag>' marks an internal tag (no PLC link; it has a data type and a scope instead). " +
        "WinCC Unified panels only (TIA Portal V18/V21): V16 has no WinCC Unified and classic HMI panels are refused with a clear error. " +
        "Bounded: pass tableName to filter one tag table; the result reports truncation.")]
    public static async Task<string> ListHmiTags(
        OpennessWorkerClient workerClient,
        [Description("Name of the WinCC Unified HMI device (e.g. 'PLF-01A-HMI_MTP700').")] string deviceName,
        [Description("Optional tag-table filter (one table of the panel).")] string? tableName = null,
        [Description("Optional single-tag filter: answers just this tag, or a not-found message naming available tags.")] string? name = null,
        [Description("Optional cap on the number of tags answered (default 200; the answer reports truncation).")] int? maxTags = null,
        [Description("Optional project path.")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
    {
        return await workerClient.ListHmiTagsAsync(deviceName, tableName, name, maxTags, projectPath, tiaVersion).ConfigureAwait(false);
    }

    [McpServerTool(Name = "preview_create_hmi_tag")]
    [Description("Preview creating an HMI tag on a WinCC Unified panel and return a short-lived safetyToken. " +
        "External tag: pass connection (a connection of the panel, see list_hmi_tags), plcTag (the PLC tag name), optional address and acquisitionCycle/acquisitionMode - " +
        "the HMI data type then follows from the PLC tag and cannot be set on its own. " +
        "Internal tag: omit connection (or pass '<Internal tag>'), pass dataType, optional scope ('Session'/'System'). " +
        "Pass the token to create_hmi_tag after reviewing the preview.")]
    public static async Task<string> PreviewCreateHmiTag(
        OpennessWorkerClient workerClient,
        [Description("Name of the WinCC Unified HMI device.")] string deviceName,
        [Description("Name for the new tag (must not exist on the panel).")] string name,
        [Description("Optional tag table (created tables are NOT supported; the table must exist or be 'Default').")] string? tagTableName = null,
        [Description("Connection name for an external tag; omit or pass '<Internal tag>' for an internal tag.")] string? connection = null,
        [Description("External tag: the PLC tag it reads/writes.")] string? plcTag = null,
        [Description("Internal tag: the data type (e.g. Bool, Int, Real).")] string? dataType = null,
        [Description("External tag: access mode (Read, Write, ReadWrite).")] string? accessMode = null,
        [Description("Internal tag: scope (Session or System).")] string? scope = null,
        [Description("External tag: acquisition mode (Cyclic, CyclicOnUse, OnUsage, Bipolar).")] string? acquisitionMode = null,
        [Description("External tag: acquisition cycle as the HMI time literal (e.g. '1 s', '100 ms').")] string? acquisitionCycle = null,
        [Description("Comment text; written in the languages the panel already knows.")] string? comment = null,
        [Description("Optional project path.")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
    {
        var target = new { deviceName, name, tagTableName, connection, plcTag, dataType, accessMode, scope, acquisitionMode, acquisitionCycle };
        var requestedInput = new { deviceName, name, tagTableName, connection, plcTag, dataType, accessMode, scope, acquisitionMode, acquisitionCycle, comment };
        var currentState = await workerClient.ListHmiTagsAsync(deviceName, tagTableName, name, 1, projectPath, tiaVersion).ConfigureAwait(false);
        return WriteSafetyTooling.CreatePreview(
            "create_hmi_tag",
            projectPath,
            target,
            $"Create HMI tag '{name}' on device '{deviceName}'.",
            requestedInput,
            currentState,
            WriteSafetyTooling.CreateLineDiff(currentState, System.Text.Json.JsonSerializer.Serialize(new
            {
                deviceName,
                name,
                tagTableName,
                connection = connection ?? "<Internal tag>",
                plcTag,
                dataType,
                accessMode,
                scope,
                acquisitionMode,
                acquisitionCycle,
                comment,
            })));
    }

    [McpServerTool(Name = "create_hmi_tag")]
    [Description("Create an HMI tag on a WinCC Unified panel. Requires confirm=true and a safetyToken from preview_create_hmi_tag. " +
        "The connection of an external tag must already exist on the panel. No compile is needed afterwards; TIA Portal applies HMI tag changes directly. " +
        "V16 and classic HMI panels are refused with an honest error.")]
    public static async Task<string> CreateHmiTag(
        OpennessWorkerClient workerClient,
        [Description("Name of the WinCC Unified HMI device.")] string deviceName,
        [Description("Name for the new tag.")] string name,
        [Description("Safety token returned by preview_create_hmi_tag for this exact write request.")] string? safetyToken = null,
        [Description("Set to true to confirm the write operation. Required safety flag - operation is rejected when false.")] bool confirm = false,
        [Description("Optional tag table ('Default' when omitted).")] string? tagTableName = null,
        [Description("Connection name for an external tag; omit or pass '<Internal tag>' for an internal tag.")] string? connection = null,
        [Description("External tag: the PLC tag it reads/writes.")] string? plcTag = null,
        [Description("Internal tag: the data type (e.g. Bool, Int, Real).")] string? dataType = null,
        [Description("External tag: access mode (Read, Write, ReadWrite).")] string? accessMode = null,
        [Description("Internal tag: scope (Session or System).")] string? scope = null,
        [Description("External tag: acquisition mode (Cyclic, CyclicOnUse, OnUsage, Bipolar).")] string? acquisitionMode = null,
        [Description("External tag: acquisition cycle as the HMI time literal (e.g. '1 s', '100 ms').")] string? acquisitionCycle = null,
        [Description("Comment text; written in the languages the panel already knows.")] string? comment = null,
        [Description("Optional project path.")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
    {
        if (!confirm) return "Operation not confirmed. Set confirm=true to proceed with the HMI tag creation.";
        var target = new { deviceName, name, tagTableName, connection, plcTag, dataType, accessMode, scope, acquisitionMode, acquisitionCycle };
        var requestedInput = new { deviceName, name, tagTableName, connection, plcTag, dataType, accessMode, scope, acquisitionMode, acquisitionCycle, comment };
        var safety = await WriteSafetyTooling.ValidateForApplyAsync(
            safetyToken, "preview_create_hmi_tag", "create_hmi_tag", projectPath, target, requestedInput,
            () => workerClient.ListHmiTagsAsync(deviceName, tagTableName, name, 1, projectPath, tiaVersion)).ConfigureAwait(false);
        if (!safety.IsValid) return safety.Error!;
        var result = await workerClient.CreateHmiTagAsync(deviceName, name, tagTableName, connection, plcTag, dataType,
            accessMode, scope, acquisitionMode, acquisitionCycle, comment, projectPath, tiaVersion).ConfigureAwait(false);
        WriteSafetyService.Shared.AppendAudit("create_hmi_tag", projectPath, target, requestedInput, safety.CurrentState, result);
        return result;
    }

    [McpServerTool(Name = "preview_update_hmi_tag")]
    [Description("Preview updating an HMI tag on a WinCC Unified panel and return a short-lived safetyToken. Only the attributes you pass change; " +
        "the preview shows the tag's current state. Setting only what a Unified tag allows: connection first, then access mode and PLC tag (external) " +
        "or data type and scope (internal); the scope of an external tag and the acquisition of an internal tag cannot be set, and clearing an existing " +
        "address may be refused by TIA Portal. Pass the token to update_hmi_tag after reviewing the preview.")]
    public static async Task<string> PreviewUpdateHmiTag(
        OpennessWorkerClient workerClient,
        [Description("Name of the WinCC Unified HMI device.")] string deviceName,
        [Description("Name of the tag to update.")] string name,
        [Description("Optional tag table filter.")] string? tagTableName = null,
        [Description("New connection for an external tag; '<Internal tag>' is refused (a tag cannot switch internal/external).")] string? connection = null,
        [Description("External tag: new PLC tag.")] string? plcTag = null,
        [Description("Refused on external tags (the data type follows from the PLC tag).")] string? dataType = null,
        [Description("External tag: new access mode (Read, Write, ReadWrite).")] string? accessMode = null,
        [Description("Internal tag: new scope (Session or System).")] string? scope = null,
        [Description("External tag: new acquisition mode.")] string? acquisitionMode = null,
        [Description("External tag: new acquisition cycle (e.g. '1 s').")] string? acquisitionCycle = null,
        [Description("New comment text.")] string? comment = null,
        [Description("Optional project path.")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
    {
        var target = new { deviceName, name, tagTableName, connection, plcTag, dataType, accessMode, scope, acquisitionMode, acquisitionCycle };
        var requestedInput = new { deviceName, name, tagTableName, connection, plcTag, dataType, accessMode, scope, acquisitionMode, acquisitionCycle, comment };
        var currentState = await workerClient.ListHmiTagsAsync(deviceName, tagTableName, name, 1, projectPath, tiaVersion).ConfigureAwait(false);
        return WriteSafetyTooling.CreatePreview(
            "update_hmi_tag",
            projectPath,
            target,
            $"Update HMI tag '{name}' on device '{deviceName}'.",
            requestedInput,
            currentState,
            WriteSafetyTooling.CreateLineDiff(currentState, HmiTagTools.RequestedText(deviceName, name, tagTableName, connection, plcTag, dataType, accessMode, scope, acquisitionMode, acquisitionCycle, comment)));
    }

    private static string RequestedText(string deviceName, string name, string? tagTableName, string? connection, string? plcTag, string? dataType,
        string? accessMode, string? scope, string? acquisitionMode, string? acquisitionCycle, string? comment) =>
        System.Text.Json.JsonSerializer.Serialize(new
        {
            deviceName,
            name,
            tagTableName,
            connection = connection ?? "(unchanged)",
            plcTag = plcTag ?? "(unchanged)",
            dataType = dataType ?? "(unchanged)",
            accessMode = accessMode ?? "(unchanged)",
            scope = scope ?? "(unchanged)",
            acquisitionMode = acquisitionMode ?? "(unchanged)",
            acquisitionCycle = acquisitionCycle ?? "(unchanged)",
            comment = comment ?? "(unchanged)",
        });

    [McpServerTool(Name = "update_hmi_tag")]
    [Description("Update an HMI tag on a WinCC Unified panel. Requires confirm=true and a safetyToken from preview_update_hmi_tag. " +
        "Rename is not supported (delete and recreate instead). No compile is needed afterwards. V16 and classic HMI panels are refused with an honest error.")]
    public static async Task<string> UpdateHmiTag(
        OpennessWorkerClient workerClient,
        [Description("Name of the WinCC Unified HMI device.")] string deviceName,
        [Description("Name of the tag to update.")] string name,
        [Description("Safety token returned by preview_update_hmi_tag for this exact write request.")] string? safetyToken = null,
        [Description("Set to true to confirm the write operation. Required safety flag - operation is rejected when false.")] bool confirm = false,
        [Description("Optional tag table filter.")] string? tagTableName = null,
        [Description("New connection for an external tag.")] string? connection = null,
        [Description("External tag: new PLC tag.")] string? plcTag = null,
        [Description("Refused on external tags (the data type follows from the PLC tag).")] string? dataType = null,
        [Description("External tag: new access mode.")] string? accessMode = null,
        [Description("Internal tag: new scope (Session or System).")] string? scope = null,
        [Description("External tag: new acquisition mode.")] string? acquisitionMode = null,
        [Description("External tag: new acquisition cycle (e.g. '1 s').")] string? acquisitionCycle = null,
        [Description("New comment text.")] string? comment = null,
        [Description("Optional project path.")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
    {
        if (!confirm) return "Operation not confirmed. Set confirm=true to proceed with the HMI tag update.";
        var target = new { deviceName, name, tagTableName, connection, plcTag, dataType, accessMode, scope, acquisitionMode, acquisitionCycle };
        var requestedInput = new { deviceName, name, tagTableName, connection, plcTag, dataType, accessMode, scope, acquisitionMode, acquisitionCycle, comment };
        var safety = await WriteSafetyTooling.ValidateForApplyAsync(
            safetyToken, "preview_update_hmi_tag", "update_hmi_tag", projectPath, target, requestedInput,
            () => workerClient.ListHmiTagsAsync(deviceName, tagTableName, name, 1, projectPath, tiaVersion)).ConfigureAwait(false);
        if (!safety.IsValid) return safety.Error!;
        var result = await workerClient.UpdateHmiTagAsync(deviceName, name, tagTableName, connection, plcTag, dataType,
            accessMode, scope, acquisitionMode, acquisitionCycle, comment, projectPath, tiaVersion).ConfigureAwait(false);
        WriteSafetyService.Shared.AppendAudit("update_hmi_tag", projectPath, target, requestedInput, safety.CurrentState, result);
        return result;
    }

    [McpServerTool(Name = "preview_delete_hmi_tag")]
    [Description("Preview deleting an HMI tag from a WinCC Unified panel and return a short-lived safetyToken. " +
        "The preview scans the panel's screens for items that bind or animate on the tag (direct bindings only - script-driven use is invisible to this check) " +
        "and reports where the tag is used. Usage does not block the delete; review it, then confirm. Pass the token to delete_hmi_tag.")]
    public static async Task<string> PreviewDeleteHmiTag(
        OpennessWorkerClient workerClient,
        [Description("Name of the WinCC Unified HMI device.")] string deviceName,
        [Description("Name of the tag to delete.")] string name,
        [Description("Optional project path.")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
    {
        var target = new { deviceName, name };
        var requestedInput = new { deviceName, name };
        var currentState = await workerClient.ListHmiTagsAsync(deviceName, null, name, 1, projectPath, tiaVersion).ConfigureAwait(false);
        return WriteSafetyTooling.CreatePreview(
            "delete_hmi_tag",
            projectPath,
            target,
            $"Delete HMI tag '{name}' from device '{deviceName}'. The preview names the screens that use it.",
            requestedInput,
            currentState,
            WriteSafetyTooling.CreateLineDiff(currentState, "deleted"));
    }

    [McpServerTool(Name = "delete_hmi_tag")]
    [Description("Delete an HMI tag from a WinCC Unified panel. Requires confirm=true and a safetyToken from preview_delete_hmi_tag. " +
        "The screen usage found by the preview is informational, not a block. V16 and classic HMI panels are refused with an honest error.")]
    public static async Task<string> DeleteHmiTag(
        OpennessWorkerClient workerClient,
        [Description("Name of the WinCC Unified HMI device.")] string deviceName,
        [Description("Name of the tag to delete.")] string name,
        [Description("Safety token returned by preview_delete_hmi_tag for this exact write request.")] string? safetyToken = null,
        [Description("Set to true to confirm the write operation. Required safety flag - operation is rejected when false.")] bool confirm = false,
        [Description("Optional project path.")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
    {
        if (!confirm) return "Operation not confirmed. Set confirm=true to proceed with the HMI tag deletion.";
        var target = new { deviceName, name };
        var requestedInput = new { deviceName, name };
        var safety = await WriteSafetyTooling.ValidateForApplyAsync(
            safetyToken, "preview_delete_hmi_tag", "delete_hmi_tag", projectPath, target, requestedInput,
            () => workerClient.ListHmiTagsAsync(deviceName, null, name, 1, projectPath, tiaVersion)).ConfigureAwait(false);
        if (!safety.IsValid) return safety.Error!;
        var result = await workerClient.DeleteHmiTagAsync(deviceName, name, projectPath, tiaVersion).ConfigureAwait(false);
        WriteSafetyService.Shared.AppendAudit("delete_hmi_tag", projectPath, target, requestedInput, safety.CurrentState, result);
        return result;
    }

    [McpServerTool(Name = "preview_delete_hmi_screen")]
    [Description("Preview deleting a screen from a WinCC Unified panel and return a short-lived safetyToken. " +
        "No usage check is possible via the Openness API: references from other screens (navigation buttons, faceplates, screen chains) are not enumerable - " +
        "check them in TIA Portal before confirming. Pass the token to delete_hmi_screen.")]
    public static async Task<string> PreviewDeleteHmiScreen(
        OpennessWorkerClient workerClient,
        [Description("Name of the WinCC Unified HMI device.")] string deviceName,
        [Description("Name of the screen to delete.")] string screenName,
        [Description("Optional project path.")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
    {
        var target = new { deviceName, screenName };
        var requestedInput = new { deviceName, screenName };
        var currentState = await workerClient.BrowseHmiScreensAsync(deviceName, projectPath, "detail", screenName, tiaVersion).ConfigureAwait(false);
        return WriteSafetyTooling.CreatePreview(
            "delete_hmi_screen",
            projectPath,
            target,
            $"Delete screen '{screenName}' from device '{deviceName}'. No usage check is possible via the Openness API - check navigation links in TIA Portal first.",
            requestedInput,
            currentState,
            WriteSafetyTooling.CreateLineDiff(currentState, "deleted"));
    }

    [McpServerTool(Name = "delete_hmi_screen")]
    [Description("Delete a screen from a WinCC Unified panel (HmiScreenBase.Delete). Requires confirm=true and a safetyToken from preview_delete_hmi_screen. " +
        "WinCC Unified panels only; classic HMI screens are refused with an honest error. Deleting a screen can leave dangling navigation links; the Openness API cannot list them.")]
    public static async Task<string> DeleteHmiScreen(
        OpennessWorkerClient workerClient,
        [Description("Name of the WinCC Unified HMI device.")] string deviceName,
        [Description("Name of the screen to delete.")] string screenName,
        [Description("Safety token returned by preview_delete_hmi_screen for this exact write request.")] string? safetyToken = null,
        [Description("Set to true to confirm the write operation. Required safety flag - operation is rejected when false.")] bool confirm = false,
        [Description("Optional project path.")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
    {
        if (!confirm) return "Operation not confirmed. Set confirm=true to proceed with the HMI screen deletion.";
        var target = new { deviceName, screenName };
        var requestedInput = new { deviceName, screenName };
        var safety = await WriteSafetyTooling.ValidateForApplyAsync(
            safetyToken, "preview_delete_hmi_screen", "delete_hmi_screen", projectPath, target, requestedInput,
            () => workerClient.BrowseHmiScreensAsync(deviceName, projectPath, "detail", screenName, tiaVersion)).ConfigureAwait(false);
        if (!safety.IsValid) return safety.Error!;
        var result = await workerClient.DeleteHmiScreenAsync(deviceName, screenName, projectPath, tiaVersion).ConfigureAwait(false);
        WriteSafetyService.Shared.AppendAudit("delete_hmi_screen", projectPath, target, requestedInput, safety.CurrentState, result);
        return result;
    }
}
