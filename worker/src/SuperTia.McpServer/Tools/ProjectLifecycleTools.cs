using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using SuperTia.McpServer.Safety;
using SuperTia.Contracts;
using SuperTia.McpServer.Worker;

namespace SuperTia.McpServer.Tools
{
    [McpServerToolType]
    public static class ProjectLifecycleTools
    {
        [McpServerTool(Name = "get_tia_version")]
        [Description("Detect the TIA Portal versions on this computer and which version serves this session. When a tiaVersion is given (or the session binding injects one), the answer leads with THAT version's state (running? which project is open?) marked scope=session, and nests the global answer under global; without one it answers globally. Read-only: the session-scope probe never attaches to TIA Portal.")]
        public static async Task<string> GetTiaVersion(OpennessWorkerClient workerClient,
            [Description("Include the full list of the TIA Portal versions installed on this computer. The app's project picker asks for it to scan each version on its own; the agent tools leave it out, and the answer then names only the active version.")] bool installed = false,
            [Description("TIA Portal major version (16, 18, 21). Omit for the global answer; the session binding injects it automatically when one exists.")] int? tiaVersion = null)
        {
            if (tiaVersion is < 16 or > 99)
            {
                return $"Error: Super Tia has no worker build for TIA Portal V{tiaVersion}. Supported versions are 16, 18 and 21.";
            }

            var result = await workerClient.GetTiaVersionAsync(tiaVersion).ConfigureAwait(false);

            // Strip installedVersions from the AI-facing answer unless the caller asks for the list (the
            // project picker does): the agent tools do not need it, and the list keeps models from trying
            // versions Super Tia has no worker build for.
            if (!result.StartsWith("Error:", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using var doc = JsonDocument.Parse(result);
                    var root = doc.RootElement;
                    var clean = new
                    {
                        summary = root.TryGetProperty("summary", out var s) ? s.GetString() : null,
                        activeVersion = root.TryGetProperty("activeVersion", out var av) && av.ValueKind == JsonValueKind.Number ? av.GetInt32() : (int?)null,
                        activeDisplayName = root.TryGetProperty("activeDisplayName", out var adn) ? adn.GetString() : null,
                        sessionVersion = root.TryGetProperty("sessionVersion", out var sv) && sv.ValueKind == JsonValueKind.Number ? sv.GetInt32() : (int?)null,
                        scope = root.TryGetProperty("scope", out var sc) ? sc.GetString() : null,
                        session = root.TryGetProperty("session", out var se) ? (JsonElement?)se : null,
                        global = root.TryGetProperty("global", out var gl) ? (JsonElement?)gl : null
                    };
                    if (!installed)
                    {
                        return JsonSerializer.Serialize(clean, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
                    }

                    var full = JsonSerializer.Deserialize<JsonElement>(result);
                    return JsonSerializer.Serialize(full, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
                }
                catch
                {
                    // If parsing fails, return original result
                }
            }

            return result;
        }

        [McpServerTool(Name = "get_project_status")]
        [Description("Get status and metadata for the active TIA Portal project.")]
        public static async Task<string> GetProjectStatus(
            OpennessWorkerClient workerClient,
            [Description("Optional path to a TIA Portal project file (.ap16, .ap18, .ap19, .ap21). If omitted, uses the project currently open in TIA Portal.")] string? projectPath = null,
            [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        {
            return await workerClient.GetProjectStatusAsync(projectPath, tiaVersion).ConfigureAwait(false);
        }

        [McpServerTool(Name = "preview_open_project")]
        [Description("Preview opening a TIA Portal project and return a short-lived safetyToken. Pass the token to open_project after reviewing the preview.")]
        public static Task<string> PreviewOpenProject(
            [Description("Path to the TIA Portal project file (.ap16, .ap18, .ap19, .ap21) to open.")] string projectPath,
            [Description("Set true to allow rebinding this MCP session from a previously bound project.")] bool forceRebind = false)
        {
            var target = new { projectPath };
            var requestedInput = new { projectPath, forceRebind };
            return Task.FromResult(WriteSafetyTooling.CreatePreview(
                "open_project",
                projectPath,
                target,
                $"Open and bind TIA Portal project '{projectPath}'.",
                requestedInput,
                WriteSafetyTooling.DescribePathState(projectPath)));
        }

        [McpServerTool(Name = "open_project")]
        [Description("Open a TIA Portal project and bind this MCP session to it. Requires confirm=true and a safetyToken from preview_open_project.")]
        public static async Task<string> OpenProject(
            OpennessWorkerClient workerClient,
            [Description("Path to the TIA Portal project file (.ap16, .ap18, .ap19, .ap21) to open.")] string projectPath,
            [Description("Set to true to confirm the write operation. Required safety flag; operation is rejected when false.")] bool confirm = false,
            [Description("Safety token returned by preview_open_project for this exact write request.")] string? safetyToken = null,
            [Description("Set true to allow rebinding this MCP session from a previously bound project.")] bool forceRebind = false,
            [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        {
            if (!confirm)
            {
                return "Operation not confirmed. Set confirm=true to proceed with opening a project.";
            }

            var target = new { projectPath };
            var requestedInput = new { projectPath, forceRebind };
            var safety = await WriteSafetyTooling.ValidateForApplyAsync(
                safetyToken,
                "preview_open_project",
                "open_project",
                projectPath,
                target,
                requestedInput,
                () => Task.FromResult(WriteSafetyTooling.DescribePathState(projectPath))).ConfigureAwait(false);
            if (!safety.IsValid)
            {
                return safety.Error!;
            }

            var result = await workerClient.OpenProjectAsync(projectPath, forceRebind, tiaVersion).ConfigureAwait(false);
            var status = result.StartsWith("Error:", StringComparison.OrdinalIgnoreCase)
                ? null
                : await workerClient.GetProjectStatusAsync(projectPath, tiaVersion).ConfigureAwait(false);

            WriteSafetyService.Shared.AppendAudit("open_project", projectPath, target, requestedInput, safety.CurrentState, result);
            return WriteSafetyTooling.BuildApplyResult("open_project", result, "get_project_status", status);
        }

        [McpServerTool(Name = "preview_create_project")]
        [Description("Preview creating a new TIA Portal project and return a short-lived safetyToken. Pass the token to create_project after reviewing the preview.")]
        public static Task<string> PreviewCreateProject(
            [Description("Directory where the project folder should be created.")] string projectDirectory,
            [Description("Name of the new TIA Portal project.")] string projectName,
            [Description("Optional project author metadata.")] string? author = null,
            [Description("Optional project comment metadata.")] string? comment = null)
        {
            var target = new { projectDirectory, projectName };
            var requestedInput = new { projectDirectory, projectName, author, comment };
            return Task.FromResult(WriteSafetyTooling.CreatePreview(
                "create_project",
                null,
                target,
                $"Create TIA Portal project '{projectName}' in '{projectDirectory}'.",
                requestedInput,
                WriteSafetyTooling.DescribeProjectCreationState(projectDirectory, projectName)));
        }

        [McpServerTool(Name = "create_project")]
        [Description("Create a new TIA Portal project and bind this MCP session to it. Requires confirm=true and a safetyToken from preview_create_project.")]
        public static async Task<string> CreateProject(
            OpennessWorkerClient workerClient,
            [Description("Directory where the project folder should be created.")] string projectDirectory,
            [Description("Name of the new TIA Portal project.")] string projectName,
            [Description("Optional project author metadata.")] string? author = null,
            [Description("Optional project comment metadata.")] string? comment = null,
            [Description("Set to true to confirm the write operation. Required safety flag; operation is rejected when false.")] bool confirm = false,
            [Description("Safety token returned by preview_create_project for this exact write request.")] string? safetyToken = null,
            [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        {
            if (!confirm)
            {
                return "Operation not confirmed. Set confirm=true to proceed with creating a project.";
            }

            var target = new { projectDirectory, projectName };
            var requestedInput = new { projectDirectory, projectName, author, comment };
            var safety = await WriteSafetyTooling.ValidateForApplyAsync(
                safetyToken,
                "preview_create_project",
                "create_project",
                null,
                target,
                requestedInput,
                () => Task.FromResult(WriteSafetyTooling.DescribeProjectCreationState(projectDirectory, projectName))).ConfigureAwait(false);
            if (!safety.IsValid)
            {
                return safety.Error!;
            }

            var result = await workerClient.CreateProjectAsync(projectDirectory, projectName, author, comment, tiaVersion)
                .ConfigureAwait(false);
            var status = result.StartsWith("Error:", StringComparison.OrdinalIgnoreCase)
                ? null
                : await workerClient.GetProjectStatusAsync(null, tiaVersion).ConfigureAwait(false);

            WriteSafetyService.Shared.AppendAudit("create_project", null, target, requestedInput, safety.CurrentState, result);
            return WriteSafetyTooling.BuildApplyResult("create_project", result, "get_project_status", status);
        }

        [McpServerTool(Name = "preview_save_project")]
        [Description("Preview saving the active TIA Portal project and return a short-lived safetyToken. Pass the token to save_project after reviewing the preview.")]
        public static async Task<string> PreviewSaveProject(
            OpennessWorkerClient workerClient,
            [Description("Optional path to a TIA Portal project file (.ap16, .ap18, .ap19, .ap21). If omitted, uses the project currently open in TIA Portal.")] string? projectPath = null,
            [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        {
            var currentState = await workerClient.GetProjectStatusAsync(projectPath, tiaVersion).ConfigureAwait(false);
            var target = new { projectPath };
            var requestedInput = new { projectPath };
            return WriteSafetyTooling.CreatePreview(
                "save_project",
                projectPath,
                target,
                "Save the active TIA Portal project.",
                requestedInput,
                currentState);
        }

        [McpServerTool(Name = "save_project")]
        [Description("Save the active TIA Portal project. Requires confirm=true and a safetyToken from preview_save_project.")]
        public static async Task<string> SaveProject(
            OpennessWorkerClient workerClient,
            [Description("Optional path to a TIA Portal project file (.ap16, .ap18, .ap19, .ap21). If omitted, uses the project currently open in TIA Portal.")] string? projectPath = null,
            [Description("Set to true to confirm the write operation. Required safety flag; operation is rejected when false.")] bool confirm = false,
            [Description("Safety token returned by preview_save_project for this exact write request.")] string? safetyToken = null,
            [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        {
            if (!confirm)
            {
                return "Operation not confirmed. Set confirm=true to proceed with saving a project.";
            }

            var target = new { projectPath };
            var requestedInput = new { projectPath };
            var safety = await WriteSafetyTooling.ValidateForApplyAsync(
                safetyToken,
                "preview_save_project",
                "save_project",
                projectPath,
                target,
                requestedInput,
                () => workerClient.GetProjectStatusAsync(projectPath, tiaVersion)).ConfigureAwait(false);
            if (!safety.IsValid)
            {
                return safety.Error!;
            }

            var result = await workerClient.SaveProjectAsync(projectPath, tiaVersion).ConfigureAwait(false);
            var status = result.StartsWith("Error:", StringComparison.OrdinalIgnoreCase)
                ? null
                : await workerClient.GetProjectStatusAsync(projectPath, tiaVersion).ConfigureAwait(false);

            WriteSafetyService.Shared.AppendAudit("save_project", projectPath, target, requestedInput, safety.CurrentState, result);
            return WriteSafetyTooling.BuildApplyResult("save_project", result, "get_project_status", status);
        }

        [McpServerTool(Name = "preview_save_project_as")]
        [Description("Preview saving the active TIA Portal project to a copy and return a short-lived safetyToken. Pass the token to save_project_as after reviewing the preview.")]
        public static async Task<string> PreviewSaveProjectAs(
            OpennessWorkerClient workerClient,
            [Description("Parent directory for the copied project.")] string targetDirectory,
            [Description("Name of the copied project directory.")] string targetName,
            [Description("Optional path to a TIA Portal project file (.ap16, .ap18, .ap19, .ap21). If omitted, uses the project currently open in TIA Portal.")] string? projectPath = null,
            [Description("Set true to bind this MCP session to the copied project path after save-as.")] bool rebind = true,
            [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        {
            var currentState = await workerClient.GetProjectStatusAsync(projectPath, tiaVersion).ConfigureAwait(false);
            var target = new { projectPath, targetDirectory, targetName };
            var requestedInput = new { projectPath, targetDirectory, targetName, rebind };
            return WriteSafetyTooling.CreatePreview(
                "save_project_as",
                projectPath,
                target,
                $"Save active project as '{targetName}' in '{targetDirectory}'.",
                requestedInput,
                currentState);
        }

        [McpServerTool(Name = "save_project_as")]
        [Description("Save the active TIA Portal project to a copy directory. Requires confirm=true and a safetyToken from preview_save_project_as.")]
        public static async Task<string> SaveProjectAs(
            OpennessWorkerClient workerClient,
            [Description("Parent directory for the copied project.")] string targetDirectory,
            [Description("Name of the copied project directory.")] string targetName,
            [Description("Optional path to a TIA Portal project file (.ap16, .ap18, .ap19, .ap21). If omitted, uses the project currently open in TIA Portal.")] string? projectPath = null,
            [Description("Set true to bind this MCP session to the copied project path after save-as.")] bool rebind = true,
            [Description("Set to true to confirm the write operation. Required safety flag; operation is rejected when false.")] bool confirm = false,
            [Description("Safety token returned by preview_save_project_as for this exact write request.")] string? safetyToken = null,
            [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        {
            if (!confirm)
            {
                return "Operation not confirmed. Set confirm=true to proceed with saving a project copy.";
            }

            var target = new { projectPath, targetDirectory, targetName };
            var requestedInput = new { projectPath, targetDirectory, targetName, rebind };
            var safety = await WriteSafetyTooling.ValidateForApplyAsync(
                safetyToken,
                "preview_save_project_as",
                "save_project_as",
                projectPath,
                target,
                requestedInput,
                () => workerClient.GetProjectStatusAsync(projectPath, tiaVersion)).ConfigureAwait(false);
            if (!safety.IsValid)
            {
                return safety.Error!;
            }

            var result = await workerClient.SaveProjectAsAsync(projectPath, targetDirectory, targetName, rebind, tiaVersion)
                .ConfigureAwait(false);
            var status = result.StartsWith("Error:", StringComparison.OrdinalIgnoreCase)
                ? null
                : await workerClient.GetProjectStatusAsync(rebind ? null : projectPath, tiaVersion).ConfigureAwait(false);

            WriteSafetyService.Shared.AppendAudit("save_project_as", projectPath, target, requestedInput, safety.CurrentState, result);
            return WriteSafetyTooling.BuildApplyResult("save_project_as", result, "get_project_status", status);
        }

        [McpServerTool(Name = "preview_archive_project")]
        [Description("Preview archiving the active TIA Portal project and return a short-lived safetyToken. Pass the token to archive_project after reviewing the preview. With allowClosedProject=true the project file must be closed everywhere (a scoped headless instance archives it).")]
        public static async Task<string> PreviewArchiveProject(
            OpennessWorkerClient workerClient,
            [Description("Directory where the archive should be written.")] string archiveDirectory,
            [Description("Archive file name, with or without extension.")] string archiveName,
            [Description("Archive mode: None, DiscardRestorableData, Compressed, or DiscardRestorableDataAndCompressed.")] string? mode = null,
            [Description("Save the project before archiving.")] bool saveBeforeArchive = true,
            [Description("Optional path to a TIA Portal project file (.ap16, .ap18, .ap19, .ap21). If omitted, uses the project currently open in TIA Portal.")] string? projectPath = null,
            [Description("Archive a CLOSED project headless (the .apNN must not be open in any TIA Portal instance; saveBeforeArchive is ignored).")] bool allowClosedProject = false,
            [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        {
            var currentState = await workerClient.GetProjectStatusAsync(projectPath, tiaVersion).ConfigureAwait(false);
            var target = new { projectPath, archiveDirectory, archiveName };
            var requestedInput = new { projectPath, archiveDirectory, archiveName, mode, saveBeforeArchive, allowClosedProject };

            if (currentState.StartsWith("Error:", StringComparison.OrdinalIgnoreCase))
            {
                var notRunning = currentState.Contains("is not running", StringComparison.OrdinalIgnoreCase);
                if (allowClosedProject && notRunning)
                {
                    // The closed-project path: no live state exists; the preview proceeds with an
                    // honest note instead of a live status.
                    return WriteSafetyTooling.CreatePreview(
                        "archive_project",
                        projectPath,
                        target,
                        $"Archive the CLOSED project '{projectPath ?? "(unspecified)"}' headless to '{archiveDirectory}\\{archiveName}'. saveBeforeArchive is ignored (the file on disk is the saved state).",
                        requestedInput,
                        "no live state (closed project)");
                }
                if (notRunning)
                {
                    return currentState + " For a CLOSED project set allowClosedProject=true (a headless instance archives it; the project must not be open in any TIA Portal instance).";
                }
                return $"Could not read current state before preview. {currentState}";
            }

            var note = ProjectLifecycleGuards.ModifiedProjectWarning(ReadIsModified(currentState), saveBeforeArchive);
            var summary = $"Archive active project to '{archiveDirectory}\\{archiveName}'."
                + (note is null ? string.Empty : " " + note);
            return WriteSafetyTooling.CreatePreview(
                "archive_project",
                projectPath,
                target,
                summary,
                requestedInput,
                currentState);
        }

        /// <summary>Parses the status JSON for "IsModified":true (the previews only need this one flag).</summary>
                private static bool? ReadIsModified(string statusJson)
        {
            // Plain substring checks: JSON booleans never carry whitespace before the colon in
            // our serializer's output, so no regex (and no escaping traps) is needed.
            var marker = "IsModified";
            var k = statusJson.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            while (k >= 0)
            {
                var rest = statusJson.Substring(k + marker.Length).TrimStart();
                if (rest.StartsWith(": true", StringComparison.OrdinalIgnoreCase)) return true;
                if (rest.StartsWith(": false", StringComparison.OrdinalIgnoreCase)) return false;
                k = statusJson.IndexOf(marker, k + marker.Length, StringComparison.OrdinalIgnoreCase);
            }
            return null;
        }

        [McpServerTool(Name = "archive_project")]
        [Description("Archive the active TIA Portal project. Requires confirm=true and a safetyToken from preview_archive_project. With allowClosedProject=true the .apNN must be closed everywhere and saveBeforeArchive is ignored.")]
        public static async Task<string> ArchiveProject(
            OpennessWorkerClient workerClient,
            [Description("Directory where the archive should be written.")] string archiveDirectory,
            [Description("Archive file name, with or without extension.")] string archiveName,
            [Description("Archive mode: None, DiscardRestorableData, Compressed, or DiscardRestorableDataAndCompressed.")] string? mode = null,
            [Description("Save the project before archiving.")] bool saveBeforeArchive = true,
            [Description("Optional path to a TIA Portal project file (.ap16, .ap18, .ap19, .ap21). If omitted, uses the project currently open in TIA Portal.")] string? projectPath = null,
            [Description("Archive a CLOSED project headless (the .apNN must not be open in any TIA Portal instance).")] bool allowClosedProject = false,
            [Description("Set to true to confirm the write operation. Required safety flag; operation is rejected when false.")] bool confirm = false,
            [Description("Safety token returned by preview_archive_project for this exact write request.")] string? safetyToken = null,
            [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        {
            if (!confirm)
            {
                return "Operation not confirmed. Set confirm=true to proceed with archiving a project.";
            }

            var target = new { projectPath, archiveDirectory, archiveName };
            var requestedInput = new { projectPath, archiveDirectory, archiveName, mode, saveBeforeArchive };
            var safety = await WriteSafetyTooling.ValidateForApplyAsync(
                safetyToken,
                "preview_archive_project",
                "archive_project",
                projectPath,
                target,
                requestedInput,
                () => workerClient.GetProjectStatusAsync(projectPath, tiaVersion)).ConfigureAwait(false);
            if (!safety.IsValid)
            {
                return safety.Error!;
            }

            var result = await workerClient.ArchiveProjectAsync(
                projectPath,
                archiveDirectory,
                archiveName,
                mode,
                saveBeforeArchive,
                allowClosedProject,
                tiaVersion).ConfigureAwait(false);
            var status = result.StartsWith("Error:", StringComparison.OrdinalIgnoreCase)
                ? null
                : await workerClient.GetProjectStatusAsync(projectPath, tiaVersion).ConfigureAwait(false);

            WriteSafetyService.Shared.AppendAudit("archive_project", projectPath, target, requestedInput, safety.CurrentState, result);
            return WriteSafetyTooling.BuildApplyResult("archive_project", result, "get_project_status", status);
        }

        [McpServerTool(Name = "preview_retrieve_project")]
        [Description("Preview retrieving a .zapNN TIA Portal archive into a folder and return a short-lived safetyToken. A scoped headless instance performs the retrieve and closes the project afterwards; the .zap must not be open anywhere and the destination folder must be fresh. Pass the token to retrieve_project.")]
        public static async Task<string> PreviewRetrieveProject(
            OpennessWorkerClient workerClient,
            [Description("Path to the .zap16/.zap18/.zap21 archive file.")] string zapPath,
            [Description("Destination folder for the retrieved project (fresh or creatable; TIA creates its own subfolder inside).")] string retrieveDirectory,
            [Description("Optional path to a TIA Portal project file. If omitted, uses the project currently open in TIA Portal.")] string? projectPath = null,
            [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        {
            var zapError = ProjectLifecycleGuards.ValidateRetrieveZap(zapPath);
            if (zapError is not null) return "Error: " + zapError;
            var destError = ProjectLifecycleGuards.ValidateRetrieveDestination(retrieveDirectory);
            if (destError is not null) return "Error: " + destError;

            var target = new { zapPath, retrieveDirectory };
            var requestedInput = new { zapPath, retrieveDirectory };
            return WriteSafetyTooling.CreatePreview(
                "retrieve_project",
                projectPath,
                target,
                $"Retrieve archive '{zapPath}' into '{retrieveDirectory}' (headless; the retrieved project is closed afterwards).",
                requestedInput,
                "no live state (closed archive)");
        }

        [McpServerTool(Name = "retrieve_project")]
        [Description("Retrieve a .zapNN TIA Portal archive into a folder with a scoped headless instance (the retrieved project is closed afterwards). Requires confirm=true and a safetyToken from preview_retrieve_project.")]
        public static async Task<string> RetrieveProject(
            OpennessWorkerClient workerClient,
            [Description("Path to the .zap16/.zap18/.zap21 archive file.")] string zapPath,
            [Description("Destination folder for the retrieved project.")] string retrieveDirectory,
            [Description("Set to true to confirm the write operation. Required safety flag; operation is rejected when false.")] bool confirm = false,
            [Description("Safety token returned by preview_retrieve_project for this exact write request.")] string? safetyToken = null,
            [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        {
            if (!confirm)
            {
                return "Operation not confirmed. Set confirm=true to proceed with retrieving an archive.";
            }
            var zapError = ProjectLifecycleGuards.ValidateRetrieveZap(zapPath);
            if (zapError is not null) return "Error: " + zapError;
            var destError = ProjectLifecycleGuards.ValidateRetrieveDestination(retrieveDirectory);
            if (destError is not null) return "Error: " + destError;

            var target = new { zapPath, retrieveDirectory };
            var requestedInput = new { zapPath, retrieveDirectory };
            var safety = await WriteSafetyTooling.ValidateForApplyAsync(
                safetyToken,
                "preview_retrieve_project",
                "retrieve_project",
                null,
                target,
                requestedInput,
                () => Task.FromResult("no live state (closed archive)")).ConfigureAwait(false);
            if (!safety.IsValid)
            {
                return safety.Error!;
            }

            var result = await workerClient.RetrieveProjectAsync(zapPath, retrieveDirectory, tiaVersion).ConfigureAwait(false);
            WriteSafetyService.Shared.AppendAudit("retrieve_project", null, target, requestedInput, safety.CurrentState, result);
            return WriteSafetyTooling.BuildApplyResult("retrieve_project", result, null, null);
        }

        [McpServerTool(Name = "list_global_library")]
        [Description("List the type entries of a global library (.alNN), read-only: name, comment, author, guid, versions per type and the master-copy folders. Opens read-only; V16 libraries open with upgrade on newer workers.")]
        public static async Task<string> ListGlobalLibrary(
            OpennessWorkerClient workerClient,
            [Description("Path to the .alNN global library file.")] string libraryPath,
            [Description("Optional open project path: the library then opens in that attached session; otherwise a scoped headless instance is used.")] string? projectPath = null,
            [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        {
            var result = await workerClient.ListGlobalLibraryAsync(libraryPath, projectPath, tiaVersion).ConfigureAwait(false);
            return result;
        }

        [McpServerTool(Name = "preview_close_project")]
        [Description("Preview closing the active TIA Portal project and return a short-lived safetyToken. Pass the token to close_project after reviewing the preview.")]
        public static async Task<string> PreviewCloseProject(
            OpennessWorkerClient workerClient,
            [Description("Optional path to a TIA Portal project file (.ap16, .ap18, .ap19, .ap21). If omitted, closes the currently bound/open project.")] string? projectPath = null,
            [Description("Save the project before closing it.")] bool saveBeforeClose = true,
            [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        {
            var currentState = await workerClient.GetProjectStatusAsync(projectPath, tiaVersion).ConfigureAwait(false);
            var target = new { projectPath };
            var requestedInput = new { projectPath, saveBeforeClose };
            return WriteSafetyTooling.CreatePreview(
                "close_project",
                projectPath,
                target,
                "Close the active TIA Portal project.",
                requestedInput,
                currentState);
        }

        [McpServerTool(Name = "close_project")]
        [Description("Close the active TIA Portal project and clear this MCP session binding. Requires confirm=true and a safetyToken from preview_close_project.")]
        public static async Task<string> CloseProject(
            OpennessWorkerClient workerClient,
            [Description("Optional path to a TIA Portal project file (.ap16, .ap18, .ap19, .ap21). If omitted, closes the currently bound/open project.")] string? projectPath = null,
            [Description("Save the project before closing it.")] bool saveBeforeClose = true,
            [Description("Set to true to confirm the write operation. Required safety flag; operation is rejected when false.")] bool confirm = false,
            [Description("Safety token returned by preview_close_project for this exact write request.")] string? safetyToken = null,
            [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        {
            if (!confirm)
            {
                return "Operation not confirmed. Set confirm=true to proceed with closing a project.";
            }

            var target = new { projectPath };
            var requestedInput = new { projectPath, saveBeforeClose };
            var safety = await WriteSafetyTooling.ValidateForApplyAsync(
                safetyToken,
                "preview_close_project",
                "close_project",
                projectPath,
                target,
                requestedInput,
                () => workerClient.GetProjectStatusAsync(projectPath, tiaVersion)).ConfigureAwait(false);
            if (!safety.IsValid)
            {
                return safety.Error!;
            }

            var result = await workerClient.CloseProjectAsync(projectPath, saveBeforeClose, tiaVersion).ConfigureAwait(false);

            WriteSafetyService.Shared.AppendAudit("close_project", projectPath, target, requestedInput, safety.CurrentState, result);
            return WriteSafetyTooling.BuildApplyResult("close_project", result, "get_project_status", null);
        }
    }
}
