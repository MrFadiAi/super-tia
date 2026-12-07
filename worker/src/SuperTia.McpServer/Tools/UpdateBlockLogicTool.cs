using System.ComponentModel;
using ModelContextProtocol.Server;
using SuperTia.Contracts;
using SuperTia.McpServer.Safety;
using SuperTia.McpServer.Worker;

namespace SuperTia.McpServer.Tools
{
    [McpServerToolType]
    public static class UpdateBlockLogicTool
    {
        [McpServerTool(Name = "preview_update_block_logic")]
        [Description("Preview a PLC block update OR CREATE and return a short-lived safetyToken. When the block does not exist yet, the preview is a creation: it verifies the XML declares an importable block kind, the matching name and a positive number, and shows an all-additions diff. Pass the token to update_block_logic after reviewing the diff. A bare block name (no folder) creates in the PLC's root block group; the folder must already exist (create_block_group makes one).")]
        public static async Task<string> PreviewUpdateBlockLogic(
            OpennessWorkerClient workerClient,
            [Description("Block path: 'BlockName' for first PLC, or 'PLC_1/BlockName' to target a specific PLC. For a creation, use the deterministic path ('PLC/Blocks/Folder/Name') so the folder is unambiguous.")] string blockPath,
            [Description("PLC code in the block's export format: TIA export XML on V16-V20, SIMATIC SD (YAML) on V21+. A creation needs SimaticML XML declaring kind, matching <Name> and a positive <Number>; YAML creation on V21 is not supported yet.")] string yamlContent,
            [Description("Optional path to a TIA Portal project file (.ap16, .ap18, .ap19, .ap21). If omitted, uses the project currently open in TIA Portal.")] string? projectPath = null,
            [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        {
            // forceRefresh: the preview must diff against the REAL current content. Without
            // it, a re-read of an unchanged block returns the skip-note, so every requested
            // line shows as an addition and the currentStateHash hashes the note, not the block.
            var rawState = await workerClient.GetBlockContentAsync(blockPath, projectPath, tiaVersion, forceRefresh: true).ConfigureAwait(false);
            var currentState = BlockWriteCreationState.Normalize(rawState, blockPath);
            var creating = currentState == BlockWriteCreationState.Sentinel;
            if (creating)
            {
                var preflightError = BlockXmlPreflight.ValidateForCreation(yamlContent, BlockWriteCreationState.PreferredName(blockPath));
                if (preflightError is not null)
                {
                    return $"Cannot create '{blockPath}': {preflightError}";
                }
            }
            else
            {
                // The update gate: plain STL/SCL must be rejected at preview time with the honest
                // why - the importers take SimaticML XML (V16-V20) or SD text (V21), not mnemonic text.
                var gateError = BlockXmlPreflight.ValidateForUpdateFormat(yamlContent, tiaVersion);
                if (gateError is not null)
                {
                    return $"Cannot update '{blockPath}': {gateError}";
                }
            }
            var target = new { blockPath };
            var requestedInput = new { blockPath, yamlContent };

            var diff = creating
                ? WriteSafetyTooling.CreateLineDiff(currentState, yamlContent)
                : await BuildUpdateDiffAsync(workerClient, blockPath, projectPath, tiaVersion, currentState, yamlContent).ConfigureAwait(false);

            var conventionWarnings = NamingConvention.Scan(yamlContent);
            return WriteSafetyTooling.CreatePreview(
                "update_block_logic",
                projectPath,
                target,
                creating
                    ? $"Create PLC block '{blockPath}'. TIA may assign a different free number than the XML states when it is taken - the result reports the actual number."
                    : $"Update PLC block '{blockPath}'.",
                requestedInput,
                currentState,
                diff,
                conventionWarnings);
        }

        /// <summary>
        /// The like-for-like update diff. The safety hash input stays the normalized reconstructed
        /// text (unchanged contract); the DIFF VIEW compares raw export XML against the submitted
        /// XML, both canonicalized (UIds + export metadata stripped) so a one-line change renders
        /// one small hunk instead of a whole-block remove/re-add. When either side is not XML (V21
        /// SIMATIC SD), the diff is textual like-for-like; when the raw fetch fails, it degrades to
        /// the previous behavior with an honest note line.
        /// </summary>
        private static async Task<string> BuildUpdateDiffAsync(
            OpennessWorkerClient workerClient,
            string blockPath,
            string? projectPath,
            int? tiaVersion,
            string currentState,
            string yamlContent)
        {
            var rawCurrent = await workerClient.GetBlockContentAsync(blockPath, projectPath, tiaVersion, raw: true, forceRefresh: true).ConfigureAwait(false);
            if (rawCurrent.StartsWith("Error:", StringComparison.OrdinalIgnoreCase))
            {
                return "note: the current block could not be read in raw form for a like-for-like diff (" +
                    rawCurrent.Trim() + "); the diff below compares the readable text against the submission.\n" +
                    WriteSafetyTooling.CreateLineDiff(currentState, yamlContent);
            }

            var beforeCanonical = SuperTia.Merge.Exports.ExportCanonical.CanonicalText(rawCurrent);
            var afterCanonical = SuperTia.Merge.Exports.ExportCanonical.CanonicalText(yamlContent);
            if (beforeCanonical is not null && afterCanonical is not null)
            {
                if (beforeCanonical == afterCanonical)
                {
                    return "no content change (only export metadata / UIds)";
                }
                return WriteSafetyTooling.CreateLineDiff(beforeCanonical, afterCanonical);
            }

            // At least one side is not XML (SIMATIC SD on V21): textual diff of the raw texts.
            return WriteSafetyTooling.CreateLineDiff(rawCurrent, yamlContent);
        }

        [McpServerTool(Name = "update_block_logic")]
        [Description("Import PLC block source to update or create a block, in the block's export format: TIA export XML on V16-V20, SIMATIC SD (YAML) on V21+. A creation (block does not exist) needs SimaticML XML declaring an importable kind, the matching <Name> and a positive <Number>; the folder must already exist, a bare name creates in the PLC's root group, and TIA may assign a different free number when the stated one is taken (the result discloses the actual number). Requires confirm=true and a safetyToken from preview_update_block_logic.")]
        public static async Task<string> UpdateBlockLogic(
            OpennessWorkerClient workerClient,
            [Description("Block path: 'BlockName' for first PLC, or 'PLC_1/BlockName' to target a specific PLC. For a creation, use the deterministic path ('PLC/Blocks/Folder/Name') so the folder is unambiguous.")] string blockPath,
            [Description("PLC code in the block's export format: TIA export XML on V16-V20, SIMATIC SD (YAML) on V21+. A creation needs SimaticML XML declaring kind, matching <Name> and a positive <Number>.")] string yamlContent,
            [Description("Set to true to confirm the write operation. Required safety flag — operation is rejected when false.")] bool confirm = false,
            [Description("Safety token returned by preview_update_block_logic for this exact write request.")] string? safetyToken = null,
            [Description("Optional path to a TIA Portal project file (.ap16, .ap18, .ap19, .ap21). If omitted, uses the project currently open in TIA Portal.")] string? projectPath = null,
            [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        {
            if (!confirm)
                return "Operation not confirmed. Set confirm=true to proceed with the block update.";

            var target = new { blockPath };
            var requestedInput = new { blockPath, yamlContent };
            var safety = await WriteSafetyTooling.ValidateForApplyAsync(
                safetyToken,
                "preview_update_block_logic",
                "update_block_logic",
                projectPath,
                target,
                requestedInput,
                async () =>
                {
                    var state = await workerClient.GetBlockContentAsync(blockPath, projectPath, tiaVersion, forceRefresh: true).ConfigureAwait(false);
                    var normalized = BlockWriteCreationState.Normalize(state, blockPath);
                    if (normalized == BlockWriteCreationState.Sentinel)
                    {
                        var preflightError = BlockXmlPreflight.ValidateForCreation(yamlContent, BlockWriteCreationState.PreferredName(blockPath));
                        if (preflightError is not null)
                        {
                            throw new InvalidOperationException($"Cannot create '{blockPath}': {preflightError}");
                        }
                    }
                    return normalized;
                }).ConfigureAwait(false);
            if (!safety.IsValid)
            {
                return safety.Error!;
            }

            var result = await workerClient.UpdateBlockLogicAsync(blockPath, yamlContent, projectPath, tiaVersion).ConfigureAwait(false);
            var compileResult = result.StartsWith("Error:", StringComparison.OrdinalIgnoreCase)
                ? null
                : await workerClient.CompileCheckAsync(blockPath, null, projectPath, tiaVersion).ConfigureAwait(false);

            // Warn-only naming-convention notice on the same submitted content; never blocks.
            var conventionWarnings = NamingConvention.Scan(yamlContent);
            if (conventionWarnings.Count > 0 && !result.StartsWith("Error:", StringComparison.OrdinalIgnoreCase))
            {
                var warningLine = "⚠ Naming convention: " + conventionWarnings[0];
                result = warningLine + "\n" + result;
            }

            WriteSafetyService.Shared.AppendAudit(
                "update_block_logic",
                projectPath,
                target,
                requestedInput,
                safety.CurrentState,
                result);

            return WriteSafetyTooling.BuildApplyResult("update_block_logic", result, "compile_check", compileResult);
        }
    }
}
