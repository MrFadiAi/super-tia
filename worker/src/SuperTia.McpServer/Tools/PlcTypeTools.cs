using System;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using ModelContextProtocol.Server;
using SuperTia.McpServer.Safety;
using SuperTia.McpServer.Worker;
using SuperTia.Contracts;

namespace SuperTia.McpServer.Tools
{
    /// <summary>
    /// PLC type (UDT) content tools. get_type_content is the READABLE read; update_type_content
    /// writes a type from export XML - update OR create (the XML's declared <Name> must match,
    /// which prevents creating a stray type), guarded by preview -> safetyToken -> apply.
    /// </summary>
    [McpServerToolType]
    public static class PlcTypeTools
    {
        /// <summary>True when the get_type_content error is exactly the type-not-found shape -
        /// the legitimate creation case; anything else stays an error.</summary>
        private static bool IsTypeCreation(string? errorText, string typeName)
        {
            return errorText is not null
                && errorText.StartsWith("Error:", StringComparison.Ordinal)
                && errorText.IndexOf("PLC type '" + typeName + "' not found", StringComparison.Ordinal) >= 0;
        }

        private static string NormalizeTypeState(string stateText, string typeName)
        {
            return IsTypeCreation(stateText, typeName) ? BlockWriteCreationState.Sentinel : stateText;
        }

        private static string? DeclaredNameOf(string? xmlContent)
        {
            if (string.IsNullOrWhiteSpace(xmlContent))
            {
                return null;
            }
            try
            {
                var document = XDocument.Parse(xmlContent);
                foreach (var element in document.Descendants())
                {
                    if (string.Equals(element.Name.LocalName, "Name", StringComparison.Ordinal))
                    {
                        var value = element.Value.Trim();
                        if (value.Length > 0)
                        {
                            return value;
                        }
                    }
                }
                return null;
            }
            catch (System.Xml.XmlException)
            {
                return null;
            }
        }

        [McpServerTool(Name = "preview_update_type_content")]
        [Description(
            "Preview writing a PLC type (UDT) from TIA type export XML - update or CREATE - and " +
            "return a short-lived safetyToken. The XML's declared <Name> must equal typeName (this " +
            "is what prevents creating a different type); the folder must exist. Pass the token to " +
            "update_type_content after reviewing.")]
        public static async Task<string> PreviewUpdateTypeContent(
            OpennessWorkerClient workerClient,
            [Description("Type name, e.g. 'AnalogInputSettings' (from list_plc_types). For a creation, the XML's declared <Name> must equal this.")] string typeName,
            [Description("The complete TIA type export XML (as export_plc_type returns), with edits applied.")] string xmlContent,
            [Description("Optional PLC name to disambiguate when the project has several PLCs.")] string? plcName = null,
            [Description("Optional type-folder path when the type lives in a subfolder (from list_plc_types).")] string? folderPath = null,
            [Description("Optional path to a TIA Portal project file (.ap16, .ap18, .ap19, .ap21). If omitted, uses the project currently open in TIA Portal.")] string? projectPath = null,
            [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        {
            var declaredName = DeclaredNameOf(xmlContent);
            if (declaredName is null)
            {
                return "The XML declares no <Name> element with a non-empty value - pass a genuine " +
                    "TIA type export (see export_plc_type).";
            }
            if (!string.Equals(declaredName, typeName, StringComparison.Ordinal))
            {
                return "The XML declares type '" + declaredName + "' but the request targets '" + typeName +
                    "'. Pass XML whose declared <Name> matches the target (this guard prevents " +
                    "accidentally creating a different type).";
            }

            var rawState = await workerClient.GetTypeContentAsync(typeName, plcName, folderPath, projectPath, tiaVersion).ConfigureAwait(false);
            var currentState = NormalizeTypeState(rawState, typeName);
            var creating = currentState == BlockWriteCreationState.Sentinel;
            var target = new { typeName, plcName, folderPath };
            var requestedInput = new { typeName, plcName, folderPath, xmlContent };

            return WriteSafetyTooling.CreatePreview(
                "update_type_content",
                projectPath,
                target,
                creating
                    ? "Create PLC type '" + typeName + "' from XML."
                    : "Update PLC type '" + typeName + "' from XML.",
                requestedInput,
                currentState,
                WriteSafetyTooling.CreateLineDiff(currentState, xmlContent));
        }

        [McpServerTool(Name = "update_type_content")]
        [Description(
            "Write a PLC type (UDT) from a TIA type export XML - update or CREATE. Two guards run " +
            "before anything is written: (1) the XML's declared <Name> must equal typeName (prevents " +
            "accidentally creating a different type), (2) the type folder must exist (create folders " +
            "in TIA Portal). When the type does not exist yet it is created and the result says so. " +
            "Workflow: export_plc_type -> edit the XML -> preview_update_type_content -> pass the " +
            "token here with confirm=true. Blocks using the type need recompiling afterward " +
            "(compile_check).")]
        public static async Task<string> UpdateTypeContent(
            OpennessWorkerClient workerClient,
            [Description("Type name the XML declares, e.g. 'AnalogInputSettings'.")] string typeName,
            [Description("The complete TIA type export XML (as returned by export_plc_type), with edits applied.")] string xmlContent,
            [Description("Set to true to confirm the write. Required safety flag - operation is rejected when false.")] bool confirm = false,
            [Description("Safety token returned by preview_update_type_content for this exact write request.")] string? safetyToken = null,
            [Description("Optional PLC name to disambiguate when the project has several PLCs.")] string? plcName = null,
            [Description("Optional type-folder path when the type lives in a subfolder (from list_plc_types).")] string? folderPath = null,
            [Description("Optional path to a TIA Portal project file (.ap16, .ap18, .ap19, .ap21). If omitted, uses the project currently open in TIA Portal.")] string? projectPath = null,
            [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        {
            if (!confirm)
            {
                return "Operation not confirmed. Set confirm=true and pass the preview_update_type_content safetyToken.";
            }

            var target = new { typeName, plcName, folderPath };
            var requestedInput = new { typeName, plcName, folderPath, xmlContent };
            var safety = await WriteSafetyTooling.ValidateForApplyAsync(
                safetyToken,
                "preview_update_type_content",
                "update_type_content",
                projectPath,
                target,
                requestedInput,
                async () =>
                {
                    var raw = await workerClient.GetTypeContentAsync(typeName, plcName, folderPath, projectPath, tiaVersion).ConfigureAwait(false);
                    return NormalizeTypeState(raw, typeName);
                }).ConfigureAwait(false);
            if (!safety.IsValid)
            {
                return safety.Error!;
            }

            var result = await workerClient.UpdateTypeContentAsync(typeName, plcName, folderPath, xmlContent, projectPath, tiaVersion).ConfigureAwait(false);

            WriteSafetyService.Shared.AppendAudit(
                "update_type_content",
                projectPath,
                target,
                requestedInput,
                safety.CurrentState,
                result);

            return WriteSafetyTooling.BuildApplyResult("update_type_content", result);
        }
    }
}
