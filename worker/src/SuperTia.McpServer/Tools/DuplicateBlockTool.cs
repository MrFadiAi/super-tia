using System;
using System.ComponentModel;
using System.Threading.Tasks;
using ModelContextProtocol.Server;
using SuperTia.McpServer.Safety;
using SuperTia.McpServer.Worker;
using SuperTia.Contracts;

namespace SuperTia.McpServer.Tools
{
    /// <summary>
    /// duplicate_block: copy an existing block the way TIA Portal copies (CreateFrom + rename).
    /// The target name must not exist yet (never replaces - update_block_logic is the update
    /// path); a requested number is disclosed, never claimed. Know-how-protected sources refuse.
    /// </summary>
    [McpServerToolType]
    public static class DuplicateBlockTool
    {
        [McpServerTool(Name = "preview_duplicate_block")]
        [Description("Preview duplicating a PLC block (a native TIA copy: CreateFrom + rename) and return a short-lived safetyToken. The copy's name must not exist yet - duplicate_block never replaces an existing block. Know-how-protected sources refuse. Pass the token to duplicate_block after reviewing.")]
        public static async Task<string> PreviewDuplicateBlock(
            OpennessWorkerClient workerClient,
            [Description("Source block path: 'BlockName' or 'PLC/Blocks/Folder/BlockName' (from list_blocks).")] string blockPath,
            [Description("The copy's name; must not exist in the target group yet.")] string newName,
            [Description("Optional requested block number. TIA assigns numbers itself - the result discloses the ACTUAL number; the request is never claimed.")] int? newNumber = null,
            [Description("Optional target path 'PLC/Blocks/Folder/NewName' (cross-PLC or another folder); omit to copy within the source's own PLC and group. The folder must exist.")] string? targetBlockPath = null,
            [Description("Optional path to a TIA Portal project file (.ap16, .ap18, .ap19, .ap21). If omitted, uses the project currently open in TIA Portal.")] string? projectPath = null,
            [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        {
            // The preview hashes the SOURCE block's real content: it proves the source is readable
            // (know-how-protected sources refuse here) and the hash pins the source at apply time.
            var rawState = await workerClient.GetBlockContentAsync(blockPath, projectPath, tiaVersion, forceRefresh: true).ConfigureAwait(false);
            if (rawState.StartsWith("Error:", StringComparison.Ordinal))
            {
                return $"Cannot duplicate '{blockPath}': {rawState}";
            }

            var target = new { blockPath, newName, newNumber, targetBlockPath };
            var requestedInput = new { blockPath, newName, newNumber, targetBlockPath };

            return WriteSafetyTooling.CreatePreview(
                "duplicate_block",
                projectPath,
                target,
                $"Duplicate '{blockPath}' as '{newName}'"
                    + (newNumber is int n ? $" (requested number {n}, disclosed not claimed)" : "")
                    + (targetBlockPath is null ? " within its own PLC and group." : $" into '{targetBlockPath}'."),
                requestedInput,
                rawState,
                null);
        }

        [McpServerTool(Name = "duplicate_block")]
        [Description("Duplicate a PLC block (native TIA copy: CreateFrom + rename). The copy's name must not exist yet - never replaces; a requested number is disclosed, never claimed (the result reports the actual number); know-how-protected sources refuse. Requires confirm=true and a safetyToken from preview_duplicate_block.")]
        public static async Task<string> DuplicateBlock(
            OpennessWorkerClient workerClient,
            [Description("Source block path: 'BlockName' or 'PLC/Blocks/Folder/BlockName' (from list_blocks).")] string blockPath,
            [Description("The copy's name; must not exist in the target group yet.")] string newName,
            [Description("Set to true to confirm the write. Required safety flag - operation is rejected when false.")] bool confirm = false,
            [Description("Safety token returned by preview_duplicate_block for this exact request.")] string? safetyToken = null,
            [Description("Optional requested block number. Disclosed, never claimed - the result reports the actual number.")] int? newNumber = null,
            [Description("Optional target path 'PLC/Blocks/Folder/NewName'; omit to copy within the source's own PLC and group. The folder must exist.")] string? targetBlockPath = null,
            [Description("Optional path to a TIA Portal project file (.ap16, .ap18, .ap19, .ap21). If omitted, uses the project currently open in TIA Portal.")] string? projectPath = null,
            [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        {
            if (!confirm)
            {
                return "Operation not confirmed. Set confirm=true and pass the preview_duplicate_block safetyToken.";
            }

            var target = new { blockPath, newName, newNumber, targetBlockPath };
            var requestedInput = new { blockPath, newName, newNumber, targetBlockPath };
            var safety = await WriteSafetyTooling.ValidateForApplyAsync(
                safetyToken,
                "preview_duplicate_block",
                "duplicate_block",
                projectPath,
                target,
                requestedInput,
                () => workerClient.GetBlockContentAsync(blockPath, projectPath, tiaVersion, forceRefresh: true)).ConfigureAwait(false);
            if (!safety.IsValid)
            {
                return safety.Error!;
            }

            var result = await workerClient.DuplicateBlockAsync(blockPath, newName, newNumber, targetBlockPath, projectPath, tiaVersion).ConfigureAwait(false);

            WriteSafetyService.Shared.AppendAudit(
                "duplicate_block",
                projectPath,
                target,
                requestedInput,
                safety.CurrentState,
                result);

            return WriteSafetyTooling.BuildApplyResult("duplicate_block", result);
        }
    }
}
