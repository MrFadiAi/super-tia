using System.Diagnostics;
using System.Text;
using System.Text.Json;
using SuperTia.Contracts;
using SuperTia.McpServer.Tools;
using SuperTia.McpServer.Trust;

namespace SuperTia.McpServer.Worker;

public partial class OpennessWorkerClient
{
    /// <summary>
    /// True while one of the worker's own commands runs on the command line (`supertia merge`): there the
    /// diagnostics of the worker are not shown, only what the command prints. The MCP server keeps them for its log.
    /// </summary>
    public static bool Quiet { get; set; }

    /// <summary>A line for the server's log (the error output of the host).</summary>
    private static void Diag(string line)
    {
        if (!Quiet) Console.Error.WriteLine(line);
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private static readonly TimeSpan WorkerTimeout = TimeSpan.FromMinutes(5);

    private readonly ProjectSessionBinding _projectSessionBinding;

    public OpennessWorkerClient(ProjectSessionBinding projectSessionBinding)
    {
        _projectSessionBinding = projectSessionBinding;
    }

    /// <summary>The session binding's live bound project path, or null when unbound. Read-side
    /// provenance stamping uses it to name the source project of cached extractions.</summary>
    public string? BoundProjectPath => _projectSessionBinding.BoundProjectPath;

    /// <summary>Extractions of the previously bound project (and every unstamped/placeholder
    /// entry) no longer belong once the binding moves; drop them from the shared cache. Never
    /// fails a bind: the cache is an optimization, not a source of truth.</summary>
    private static void EvictStaleExtractions(string? previousBoundPath)
    {
        try
        {
            SuperTia.McpServer.Analysis.ExtractionCache.EvictForProjects(new[] { previousBoundPath });
        }
        catch
        {
            // The cache must never fail a bind.
        }
    }

    public async Task<string> ReadBlockInterfaceAsync(string blockPath, string? plcName, string? projectPath, int? tiaVersion = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "read_block_interface",
                    BlockPath = blockPath,
                    PlcName = plcName,
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "{}"
                : $"Error: {response.Error ?? "Failed to read block interface."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> ExportPlcTypeAsync(string typeName, string? plcName, string? folderPath, string? projectPath, int? tiaVersion = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "export_plc_type",
                    TypeName = typeName,
                    PlcName = plcName,
                    FolderPath = folderPath,
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? string.Empty
                : $"Error: {response.Error ?? "Failed to export PLC type."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> ExportTagTableXmlAsync(string? tableName, string? plcName, string? folderPath, string? projectPath, int? tiaVersion = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "export_tag_table_xml",
                    TableName = tableName,
                    PlcName = plcName,
                    FolderPath = folderPath,
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? string.Empty
                : $"Error: {response.Error ?? "Failed to export tag table XML."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> ExportTagTableJsonAsync(string? tableName, string? plcName, string? folderPath, string? projectPath, int? tiaVersion = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "export_tag_table_json",
                    TableName = tableName,
                    PlcName = plcName,
                    FolderPath = folderPath,
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? string.Empty
                : $"Error: {response.Error ?? "Failed to export tag table JSON."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> ListConnectionsAsync(string? projectPath, int? tiaVersion = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "list_connections",
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "{}"
                : $"Error: {response.Error ?? "Failed to list connections."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> BrowseHmiScreensAsync(string? deviceName, string? projectPath, string? mode = null, string? screenName = null, int? tiaVersion = null, Action<WorkerProgress>? onProgress = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "browse_hmi_screens",
                    DeviceName = deviceName,
                    ProjectPath = effectiveProjectPath,
                    Mode = mode,
                    ScreenName = screenName,
                    TiaVersion = tiaVersion
                }, TimeSpan.FromMinutes(10)).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "[]"
                : $"Error: {response.Error ?? "Failed to browse HMI screens."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> ExportHmiScreenAsync(string deviceName, string screenName, string? projectPath, int? tiaVersion = null, Action<WorkerProgress>? onProgress = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "export_hmi_screen",
                    DeviceName = deviceName,
                    ScreenName = screenName,
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion,
                    Progress = onProgress is not null,
                }, TimeSpan.FromMinutes(10), onProgress).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? ""
                : $"Error: {response.Error ?? "Failed to export HMI screen."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> ImportHmiScreenAsync(string deviceName, string screenName, string? folderPath, string xmlContent, bool allowReplace, string? projectPath, int? tiaVersion = null, Action<WorkerProgress>? onProgress = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "import_hmi_screen",
                    DeviceName = deviceName,
                    ScreenName = screenName,
                    FolderPath = folderPath,
                    YamlContent = xmlContent,
                    AllowReplace = allowReplace,
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion,
                    Progress = onProgress is not null,
                }, TimeSpan.FromMinutes(10), onProgress).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "Import succeeded"
                : $"Error: {response.Error ?? "Failed to import HMI screen."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    /// <summary>Creates an EMPTY screen on a WinCC Unified panel (HmiScreenComposition.Create). Item population is a separate, not-yet-available capability.</summary>
    public async Task<string> CreateHmiScreenAsync(string deviceName, string screenName, string? folderPath, string? projectPath, int? tiaVersion = null, Action<WorkerProgress>? onProgress = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "create_hmi_screen",
                    DeviceName = deviceName,
                    ScreenName = screenName,
                    FolderPath = folderPath,
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion,
                    Progress = onProgress is not null,
                }, TimeSpan.FromMinutes(10), onProgress).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "Screen created"
                : $"Error: {response.Error ?? "Failed to create the HMI screen."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> ListHmiClassicTagsAsync(string? deviceName, string? projectPath, int? tiaVersion = null, Action<WorkerProgress>? onProgress = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "list_hmi_classic_tags",
                    DeviceName = deviceName,
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion,
                    Progress = onProgress is not null,
                }, TimeSpan.FromMinutes(10), onProgress).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "{}"
                : $"Error: {response.Error ?? "Failed to read the classic HMI tag tables."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public Task<string> ListHmiTagsAsync(string deviceName, string? tableName, string? name, int? maxTags, string? projectPath, int? tiaVersion = null) =>
        HmiTagRequestAsync(new WorkerRequest
        {
            Method = "list_hmi_tags",
            DeviceName = deviceName,
            TagTableName = tableName,
            Name = name,
            MaxTags = maxTags,
            ProjectPath = projectPath,
            TiaVersion = tiaVersion,
        }, "Failed to list the HMI tags.");

    public Task<string> CreateHmiTagAsync(string deviceName, string name, string? tagTableName, string? connection, string? plcTag, string? dataType,
        string? accessMode, string? scope, string? acquisitionMode, string? acquisitionCycle, string? comment, string? projectPath, int? tiaVersion = null) =>
        HmiTagRequestAsync(new WorkerRequest
        {
            Method = "create_hmi_tag",
            Confirm = true,
            DeviceName = deviceName,
            Name = name,
            TagTableName = tagTableName,
            Connection = connection,
            PlcTag = plcTag,
            DataType = dataType,
            AccessMode = accessMode,
            Scope = scope,
            AcquisitionMode = acquisitionMode,
            AcquisitionCycle = acquisitionCycle,
            Comment = comment,
            ProjectPath = projectPath,
            TiaVersion = tiaVersion,
        }, "Failed to create the HMI tag.");

    public Task<string> UpdateHmiTagAsync(string deviceName, string name, string? tagTableName, string? connection, string? plcTag, string? dataType,
        string? accessMode, string? scope, string? acquisitionMode, string? acquisitionCycle, string? comment, string? projectPath, int? tiaVersion = null) =>
        HmiTagRequestAsync(new WorkerRequest
        {
            Method = "update_hmi_tag",
            Confirm = true,
            DeviceName = deviceName,
            Name = name,
            TagTableName = tagTableName,
            Connection = connection,
            PlcTag = plcTag,
            DataType = dataType,
            AccessMode = accessMode,
            Scope = scope,
            AcquisitionMode = acquisitionMode,
            AcquisitionCycle = acquisitionCycle,
            Comment = comment,
            ProjectPath = projectPath,
            TiaVersion = tiaVersion,
        }, "Failed to update the HMI tag.");

    public Task<string> DeleteHmiTagAsync(string deviceName, string name, string? projectPath, int? tiaVersion = null) =>
        HmiTagRequestAsync(new WorkerRequest
        {
            Method = "delete_hmi_tag",
            Confirm = true,
            DeviceName = deviceName,
            Name = name,
            ProjectPath = projectPath,
            TiaVersion = tiaVersion,
        }, "Failed to delete the HMI tag.");

    public Task<string> DeleteHmiScreenAsync(string deviceName, string screenName, string? projectPath, int? tiaVersion = null) =>
        HmiTagRequestAsync(new WorkerRequest
        {
            Method = "delete_hmi_screen",
            Confirm = true,
            DeviceName = deviceName,
            ScreenName = screenName,
            ProjectPath = projectPath,
            TiaVersion = tiaVersion,
        }, "Failed to delete the HMI screen.");

    /// <summary>The shared shape of the HMI tag/screen client calls: binding resolve, 10-minute budget, honest error.</summary>
    private async Task<string> HmiTagRequestAsync(WorkerRequest request, string failurePrefix)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(request.ProjectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }
            request.ProjectPath = effectiveProjectPath;
            var response = await SendAsync(request, TimeSpan.FromMinutes(10)).ConfigureAwait(false);
            return response.Success
                ? response.Payload ?? "{}"
                : $"Error: {response.Error ?? failurePrefix}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    /// <summary>list_system_constants: the PLC's system-constants tables (names for hard-coded
    /// hardware identifiers like HW_LADDR values). Read-only.</summary>
    public Task<string> ProtectionReportAsync(string? cpu, string? cpuIp, int? rack, int? slot, string? password, string? projectPath, int? tiaVersion = null)
    {
        if (tiaVersion is < 16 or > 99)
        {
            return Task.FromResult($"Error: Super Tia has no worker build for TIA Portal V{tiaVersion}. Supported versions are 16, 18 and 21.");
        }

        return SendBoundProjectRequestAsync(
            "protection_report",
            projectPath,
            request =>
            {
                request.Cpu = cpu;
                request.CpuIp = cpuIp;
                request.Rack = rack;
                request.Slot = slot;
                request.Password = password;
            },
            "{}",
            tiaVersion);
    }

    public Task<string> HmiUsersReadAsync(string? deviceName, string? projectPath, int? tiaVersion = null)
    {
        if (tiaVersion is < 16 or > 99)
        {
            return Task.FromResult($"Error: Super Tia has no worker build for TIA Portal V{tiaVersion}. Supported versions are 16, 18 and 21.");
        }

        return SendBoundProjectRequestAsync(
            "hmi_users_read",
            projectPath,
            request => request.DeviceName = deviceName,
            "{}",
            tiaVersion);
    }

    public Task<string> ProjectUsersReadAsync(string? projectPath, int? tiaVersion = null)
    {
        if (tiaVersion is < 16 or > 99)
        {
            return Task.FromResult($"Error: Super Tia has no worker build for TIA Portal V{tiaVersion}. Supported versions are 16, 18 and 21.");
        }

        return SendBoundProjectRequestAsync(
            "project_users_read",
            projectPath,
            _ => { },
            "{}",
            tiaVersion);
    }

    public Task<string> ListSystemConstantsAsync(string? plcName, string? filter, int? top, string? projectPath, int? tiaVersion = null)
    {
        if (tiaVersion is < 16 or > 99)
        {
            return Task.FromResult($"Error: Super Tia has no worker build for TIA Portal V{tiaVersion}. Supported versions are 16, 18 and 21.");
        }

        return SendBoundProjectRequestAsync(
            "list_system_constants",
            projectPath,
            request =>
            {
                request.PlcName = plcName;
                request.Filter = filter;
                request.Top = top;
            },
            "{}",
            tiaVersion);
    }

    public async Task<string> GetTiaVersionAsync(int? tiaVersion = null)
    {
        try
        {
            var response = await SendAsync(
                new WorkerRequest { Method = "get_tia_version", TiaVersion = tiaVersion }).ConfigureAwait(false);
            return response.Success
                ? response.Payload ?? "{}"
                : $"Error: {response.Error ?? "Failed to detect TIA Portal version."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    /// <summary>Lightweight project scan (names + pairing + counts; no per-block attribute
    /// reads — see ProjectScanReader). Worker payload is a ScannedProject-shaped JSON
    /// without Version/DisplayName (the tool adds those).</summary>
    /// <param name="askTrust">Connect although the TIA Portal of the version does not trust the worker, so that it
    /// asks the person at the screen; without it, such a version answers at once (see TrustQuestion).</param>
    public async Task<string> ScanProjectAsync(int? tiaVersion = null, TimeSpan? timeout = null, bool askTrust = false)
    {
        try
        {
            var response = await SendAsync(
                new WorkerRequest { Method = "scan_project", TiaVersion = tiaVersion, AskTrust = askTrust }, timeout).ConfigureAwait(false);
            return response.Success
                ? response.Payload ?? "{}"
                : $"Error: {response.Error ?? "Failed to scan the project."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> BrowseProjectTreeAsync(
        string? projectPath,
        string? plcName = null,
        int? tiaVersion = null,
        int? maxNodes = null,
        int? skip = null,
        int? depth = null,
        string? startPath = null,
        string? cursor = null,
        TimeSpan? timeout = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "browse_project_tree",
                    ProjectPath = effectiveProjectPath,
                    PlcName = plcName,
                    TiaVersion = tiaVersion,
                    MaxNodes = maxNodes,
                    Skip = skip,
                    Depth = depth,
                    StartPath = startPath,
                    Cursor = cursor
                }, timeout).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "[]"
                : $"Error: {response.Error ?? "The TIA Openness worker failed without an error message."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> ListPlcsAsync(string? projectPath, int? tiaVersion = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "list_plcs",
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "[]"
                : $"Error: {response.Error ?? "The TIA Openness worker failed without an error message."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> ListBlocksAsync(string? plcName, string? projectPath, int? tiaVersion = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "list_blocks",
                    PlcName = plcName,
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "[]"
                : $"Error: {response.Error ?? "The TIA Openness worker failed without an error message."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> ExtractPlcBlocksAsync(string? plcName, string? projectPath, int? tiaVersion = null, Action<WorkerProgress>? onProgress = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            // Bulk extraction may pre-compile the PLC software when many blocks are stale
            // (uncompiled GUI edits) — that single compile can outlast the default 5 min.
            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "extract_plc_blocks",
                    PlcName = plcName,
                    Progress = onProgress is not null,
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion,
                }, TimeSpan.FromMinutes(10), onProgress).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "[]"
                : $"Error: {response.Error ?? "Failed to extract PLC blocks."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    // ------------------------------------------------------------------ read_batch

    /// <summary>
    /// Run up to <see cref="ReadBatchCatalog.MaxBatchSize"/> whitelisted READ operations in one
    /// call. Each item is routed through the EXISTING per-op client method, so version routing,
    /// the persistent worker, the export fallback chain and source reconstruction all apply.
    /// Validation runs first (an invalid batch makes no worker calls); operations run
    /// sequentially with per-item isolation (one failure never aborts the rest); results are
    /// capped by <see cref="ReadBatchBudget"/> (20k chars per item, then a 150k batch-level
    /// failure-preserving ladder: success payloads are dropped before any failure detail).
    /// </summary>
    /// <summary>Client-ready refusal when a batch names no tiaVersion anywhere and the session
    /// binds no project: auto-detect would attach the newest running TIA Portal and answer
    /// against the wrong project. Null when a bound path or an explicit version exists.</summary>
    public string? BatchBindingRefusal(string toolName)
    {
        _projectSessionBinding.TryResolve(null, out var boundPath, out _);
        return BatchRefusalText(toolName, boundPath);
    }

    /// <summary>Pure core of <see cref="BatchBindingRefusal"/> for tests: the refusal text when
    /// the batch names no version and no path is bound, null otherwise.</summary>
    internal static string? BatchRefusalText(string toolName, string? boundPath)
    {
        if (!string.IsNullOrWhiteSpace(boundPath))
        {
            return null;
        }

        return "Error: " + toolName + " has no tiaVersion and no session binding - pass tiaVersion (scan_open_projects returns it) on the call or on every item, or bind the session with tia_bind.";
    }

    public async Task<string> ReadBatchAsync(List<ReadBatchOperation> operations, string? projectPath = null, int? tiaVersion = null)
    {
        var foldError = ReadBatchCatalog.WithBatchDefaults(operations, tiaVersion, projectPath, out var folded);
        if (foldError is not null)
        {
            return JsonSerializer.Serialize(new
            {
                tool = "read_batch",
                error = foldError,
            }, JsonOptions);
        }
        operations = folded;

        var validation = ReadBatchCatalog.Validate(operations);
        if (!validation.IsValid)
        {
            return JsonSerializer.Serialize(new
            {
                tool = "read_batch",
                error = "batch validation failed — no operations were executed",
                errors = validation.Errors,
            }, JsonOptions);
        }

        // Fail instead of attaching the auto worker ("Vauto"): without any version and without a
        // session binding, auto-detect would attach the newest running TIA Portal and answer
        // against the wrong project.
        if (operations.All(op => op.TiaVersion is null))
        {
            _projectSessionBinding.TryResolve(null, out var boundPath, out _);
            if (string.IsNullOrWhiteSpace(boundPath))
            {
                return "Error: read_batch has no tiaVersion and no session binding - pass tiaVersion (scan_open_projects returns it) on the call or on every item, or bind the session with tia_bind.";
            }
        }

        var results = new List<ReadBatchOperationResult>(operations.Count);
        foreach (var op in operations)
        {
            var stopwatch = Stopwatch.StartNew();
            string raw;
            try
            {
                raw = await RunReadOperation(op).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Per-item isolation: any unexpected failure becomes that item's error text.
                results.Add(new ReadBatchOperationResult
                {
                    OperationId = op.OperationId,
                    Operation = op.Operation,
                    Status = "failed",
                    Result = ex.Message,
                });
                continue;
            }

            stopwatch.Stop();
            var failed = raw.StartsWith("Error:", StringComparison.Ordinal);
            results.Add(new ReadBatchOperationResult
            {
                OperationId = op.OperationId,
                Operation = op.Operation,
                Status = failed ? "failed" : "succeeded",
                Ms = stopwatch.ElapsedMilliseconds,
                Result = failed ? raw : ReadBatchBudget.ApplyItemCap(raw),
            });
        }

        ReadBatchBudget.ApplyBatchLadder(results);

        return JsonSerializer.Serialize(ReadBatchResponse.For(results), JsonOptions);
    }

    /// <summary>Dispatch one whitelisted operation to its existing client method. The catalog
    /// has already verified the required fields are present, so the null-forgiving args are
    /// safe; the default arm is unreachable but keeps the method total.</summary>
    private async Task<string> RunReadOperation(ReadBatchOperation op)
        => (op.Operation ?? "").ToLowerInvariant() switch
        {
            "get_block_content" => await GetBlockContentAsync(op.BlockPath!, op.ProjectPath, op.TiaVersion).ConfigureAwait(false),
            "read_block_interface" => await ReadBlockInterfaceAsync(op.BlockPath!, op.PlcName, op.ProjectPath, op.TiaVersion).ConfigureAwait(false),
            "list_blocks" => await ListBlocksAsync(op.PlcName, op.ProjectPath, op.TiaVersion).ConfigureAwait(false),
            "list_tag_tables" => await ListTagTablesAsync(op.PlcName, op.ProjectPath, op.TiaVersion).ConfigureAwait(false),
            "find_tags" => await FindTagsAsync(op.Query!, op.PlcName, op.ProjectPath, op.TiaVersion).ConfigureAwait(false),
            "search_code" => await SearchCodeAsync(op.Query!, ignoreCase: true, op.ContextLines ?? 2, op.PlcName, op.ProjectPath, op.TiaVersion).ConfigureAwait(false),
            "tag_usage" => await TagUsageAsync(op.Tag!, op.PlcName, op.ProjectPath, op.TiaVersion).ConfigureAwait(false),
            _ => "Error: unknown operation '" + op.Operation + "'",
        };

    public async Task<string> ListPlcTypesAsync(string? plcName, string? projectPath, int? tiaVersion = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "list_plc_types",
                    PlcName = plcName,
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "[]"
                : $"Error: {response.Error ?? "The TIA Openness worker failed without an error message."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> FindTagsAsync(string query, string? plcName, string? projectPath, int? tiaVersion = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "find_tags",
                    Query = query,
                    PlcName = plcName,
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "[]"
                : $"Error: {response.Error ?? "The TIA Openness worker failed without an error message."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public Task<string> DeleteBlockAsync(
        string blockPath,
        string? projectPath,
        int? tiaVersion = null)
    {
        return SendBoundProjectRequestAsync(
            "delete_block",
            projectPath,
            request =>
            {
                request.BlockPath = blockPath;
                request.Confirm = true;
                request.AllowTiaConfirmations = true;
            },
            "{}",
            tiaVersion);
    }

    public async Task<string> SearchCodeAsync(
        string query, bool ignoreCase, int contextLines, string? plcName, string? projectPath, int? tiaVersion = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "search_code",
                    Query = query,
                    PlcName = plcName,
                    IgnoreCase = ignoreCase,
                    ContextLines = contextLines,
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "{}"
                : $"Error: {response.Error ?? "The TIA Openness worker failed without an error message."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> TagUsageAsync(string tag, string? plcName, string? projectPath, int? tiaVersion = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "tag_usage",
                    Query = tag,
                    PlcName = plcName,
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "{}"
                : $"Error: {response.Error ?? "The TIA Openness worker failed without an error message."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> TagXrefAsync(string tag, string? plcName, string? projectPath, int? tiaVersion = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "tag_xref",
                    Query = tag,
                    PlcName = plcName,
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "{}"
                : $"Error: {response.Error ?? "The TIA Openness worker failed without an error message."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> CallGraphAsync(string block, string? plcName, string? projectPath, int? tiaVersion = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "call_graph",
                    Query = block,
                    PlcName = plcName,
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "{}"
                : $"Error: {response.Error ?? "The TIA Openness worker failed without an error message."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> HmiTagTraceAsync(
        string? deviceName, string? screenName, string? plcName, string? projectPath, int? tiaVersion = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "hmi_tag_trace",
                    DeviceName = deviceName,
                    ScreenName = screenName,
                    PlcName = plcName,
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "{}"
                : $"Error: {response.Error ?? "The TIA Openness worker failed without an error message."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> KnowHowUnlockAsync(string? plcName, string? password, string? projectPath, int? tiaVersion = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "knowhow_unlock",
                    PlcName = plcName,
                    Password = password,
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "{}"
                : $"Error: {response.Error ?? "The TIA Openness worker failed without an error message."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> ReadHardwareConfigAsync(
        string? projectPath,
        int? tiaVersion = null,
        bool includeIoDetails = false,
        bool includeTagMatches = false,
        string? plcName = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "read_hardware_config",
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion,
                    IncludeIoDetails = includeIoDetails,
                    IncludeTagMatches = includeTagMatches,
                    PlcName = plcName
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "{}"
                : $"Error: {response.Error ?? "The TIA Openness worker failed without an error message."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    /// <summary>
    /// Control the PLC run state (start_plc / stop_plc). <paramref name="confirm"/> false =
    /// dry run: the worker reads the current operating state and reports what would happen;
    /// true = the transition is executed. The confirm flag is forwarded (unlike the tag
    /// mutations, which are always confirmed by the time they reach the worker).
    /// </summary>
    public Task<string> StartPlcAsync(string? plcName, bool confirm, string? projectPath, int? tiaVersion = null)
        => PlcRunStateRequestAsync("start_plc", plcName, confirm, projectPath, tiaVersion);

    public Task<string> StopPlcAsync(string? plcName, bool confirm, string? projectPath, int? tiaVersion = null)
        => PlcRunStateRequestAsync("stop_plc", plcName, confirm, projectPath, tiaVersion);

    private Task<string> PlcRunStateRequestAsync(
        string method, string? plcName, bool confirm, string? projectPath, int? tiaVersion)
    {
        return SendBoundProjectRequestAsync(
            method,
            projectPath,
            request =>
            {
                request.PlcName = plcName;
                request.Confirm = confirm;
                if (confirm)
                {
                    request.AllowTiaConfirmations = true;
                }
            },
            "{}",
            tiaVersion);
    }

    /// <summary>One PLC download (or readiness preview when confirm=false) via the worker's
    /// download_plc. A download stops/starts the CPU and transfers software — sized for the
    /// worker's 5-minute default timeout per PLC.</summary>
    public Task<string> DownloadPlcAsync(
        string? plcName,
        bool confirm,
        string? projectPath,
        int? tiaVersion = null,
        bool? keepActualValues = null,
        bool? startAfterDownload = null,
        bool? stopBeforeDownload = null,
        bool? consistentBlocksOnly = null,
        bool? abortActiveTests = null,
        string? password = null,
        string? pgPcInterface = null,
        bool? autoCompile = null,
        string? downloadScope = null,
        bool? valueProtect = null)
    {
        return SendBoundProjectRequestAsync(
            "download_plc",
            projectPath,
            request =>
            {
                request.PlcName = plcName;
                request.Confirm = confirm;
                request.KeepActualValues = keepActualValues;
                request.StartAfterDownload = startAfterDownload;
                request.StopBeforeDownload = stopBeforeDownload;
                request.ConsistentBlocksOnly = consistentBlocksOnly;
                request.AbortActiveTests = abortActiveTests;
                request.Password = password;
                request.PgPcInterface = pgPcInterface;
                request.AutoCompile = autoCompile;
                request.DownloadScope = downloadScope;
                request.ValueProtect = valueProtect;
            },
            "{}",
            tiaVersion);
    }

    /// <summary>
    /// Block-folder lifecycle. <paramref name="confirm"/> false = preview (existence check /
    /// delete blast-radius counts); true = execute. Confirm is forwarded to the worker.
    /// </summary>
    public Task<string> CreateBlockGroupAsync(string groupPath, bool confirm, string? projectPath, int? tiaVersion = null)
        => SendBoundProjectRequestAsync(
            "create_block_group",
            projectPath,
            request =>
            {
                request.BlockPath = groupPath;
                request.Confirm = confirm;
                request.AllowTiaConfirmations = true;
            },
            "{}",
            tiaVersion);

    public Task<string> DeleteBlockGroupAsync(string groupPath, bool confirm, string? projectPath, int? tiaVersion = null)
        => SendBoundProjectRequestAsync(
            "delete_block_group",
            projectPath,
            request =>
            {
                request.BlockPath = groupPath;
                request.Confirm = confirm;
                request.AllowTiaConfirmations = true;
            },
            "{}",
            tiaVersion);

    /// <summary>Read a PLC type (UDT) rendered as a readable interface listing (reconstructed
    /// from the export XML; falls back to the raw XML with a note).</summary>
    public Task<string> GetTypeContentAsync(
        string typeName, string? plcName, string? folderPath, string? projectPath, int? tiaVersion = null)
        => SendBoundProjectRequestAsync(
            "get_type_content",
            projectPath,
            request =>
            {
                request.TypeName = typeName;
                request.PlcName = plcName;
                request.FolderPath = folderPath;
            },
            "",
            tiaVersion);

    /// <summary>Update an existing PLC type from TIA export XML (update-only: the declared
    /// &lt;Name&gt; must match and the type must exist — the worker refuses otherwise).</summary>
    public Task<string> UpdateTypeContentAsync(
        string typeName, string? plcName, string? folderPath, string xmlContent, string? projectPath, int? tiaVersion = null)
        => SendBoundProjectRequestAsync(
            "update_type_content",
            projectPath,
            request =>
            {
                request.TypeName = typeName;
                request.PlcName = plcName;
                request.FolderPath = folderPath;
                request.YamlContent = xmlContent;
                request.Confirm = true;
                request.AllowTiaConfirmations = true;
            },
            "{}",
            tiaVersion);

    /// <summary>
    /// Subnet lifecycle. <paramref name="confirm"/> false = read-only preview (create: duplicate
    /// check; update: located subnet + pending changes; delete: connected nodes). Confirm is
    /// forwarded to the worker. <paramref name="force"/> (delete only) allows deleting a subnet
    /// that still has connected nodes.
    /// </summary>
    public Task<string> CreateSubnetAsync(
        string name, string networkType, int? highestAddress, string? transmissionSpeed,
        bool confirm, string? projectPath, int? tiaVersion = null)
        => SendBoundProjectRequestAsync(
            "create_subnet",
            projectPath,
            request =>
            {
                request.SubnetName = name;
                request.SubnetNetworkType = networkType;
                request.SubnetHighestAddress = highestAddress;
                request.SubnetTransmissionSpeed = transmissionSpeed;
                request.Confirm = confirm;
                if (confirm)
                {
                    request.AllowTiaConfirmations = true;
                }
            },
            "{}",
            tiaVersion);

    public Task<string> UpdateSubnetAsync(
        string name, string? newName, int? highestAddress, string? transmissionSpeed,
        bool confirm, string? projectPath, int? tiaVersion = null)
        => SendBoundProjectRequestAsync(
            "update_subnet",
            projectPath,
            request =>
            {
                request.SubnetName = name;
                request.NewName = newName;
                request.SubnetHighestAddress = highestAddress;
                request.SubnetTransmissionSpeed = transmissionSpeed;
                request.Confirm = confirm;
                if (confirm)
                {
                    request.AllowTiaConfirmations = true;
                }
            },
            "{}",
            tiaVersion);

    public Task<string> DeleteSubnetAsync(
        string name, bool confirm, bool force, string? projectPath, int? tiaVersion = null)
        => SendBoundProjectRequestAsync(
            "delete_subnet",
            projectPath,
            request =>
            {
                request.SubnetName = name;
                request.Confirm = confirm;
                request.Force = force;
                if (confirm)
                {
                    request.AllowTiaConfirmations = true;
                }
            },
            "{}",
            tiaVersion);

    public async Task<string> SearchEquipmentCatalogAsync(string query, string? projectPath, int? tiaVersion = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "search_equipment_catalog",
                    Query = query,
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "[]"
                : $"Error: {response.Error ?? "The TIA Openness worker failed without an error message."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> AddNetworkDeviceAsync(
        string typeIdentifier,
        string deviceName,
        string deviceItemName,
        string? projectPath,
        int? tiaVersion = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "add_network_device",
                    TypeIdentifier = typeIdentifier,
                    DeviceName = deviceName,
                    DeviceItemName = deviceItemName,
                    ProjectPath = effectiveProjectPath,
                    Confirm = true,
                    AllowTiaConfirmations = true,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "{}"
                : $"Error: {response.Error ?? "The TIA Openness worker failed without an error message."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> ConfigureNetworkDeviceAsync(
        string deviceName,
        string? ipAddress,
        string? subnetMask,
        string? pnDeviceName,
        string? subnetName,
        string? ioSystemName,
        string? projectPath,
        int? tiaVersion = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "configure_network_device",
                    DeviceName = deviceName,
                    IpAddress = ipAddress,
                    SubnetMask = subnetMask,
                    PnDeviceName = pnDeviceName,
                    SubnetName = subnetName,
                    IoSystemName = ioSystemName,
                    ProjectPath = effectiveProjectPath,
                    Confirm = true,
                    AllowTiaConfirmations = true,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "{}"
                : $"Error: {response.Error ?? "The TIA Openness worker failed without an error message."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> ReadCrossReferencesAsync(string? projectPath, string? plcName, string? filter, int? tiaVersion = null, int? maxSources = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            if (!CrossReferenceFilterNames.TryNormalize(filter, out var normalizedFilter, out var filterError))
            {
                return $"Error: {filterError}";
            }

            if (!CrossReferenceArgs.TryValidateMaxSources(maxSources, out var maxSourcesError))
            {
                return $"Error: {maxSourcesError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "read_cross_references",
                    ProjectPath = effectiveProjectPath,
                    PlcName = plcName,
                    CrossReferenceFilter = normalizedFilter,
                    TiaVersion = tiaVersion,
                    MaxSources = maxSources ?? 30
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "{}"
                : $"Error: {response.Error ?? "The TIA Openness worker failed without an error message."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> GetBlockContentAsync(string blockPath, string? projectPath, int? tiaVersion = null, bool forceRefresh = false, bool raw = false, bool source = false)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "get_block_content",
                    BlockPath = blockPath,
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion,
                    ForceRefresh = forceRefresh,
                    Raw = raw,
                    Source = source
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? string.Empty
                : $"Error: {response.Error ?? "The TIA Openness worker failed without an error message."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> UpdateBlockLogicAsync(string blockPath, string yamlContent, string? projectPath, int? tiaVersion = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "update_block_logic",
                    BlockPath = blockPath,
                    YamlContent = yamlContent,
                    ProjectPath = effectiveProjectPath,
                    AllowTiaConfirmations = true,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? string.Empty
                : $"Error: {response.Error ?? "The TIA Openness worker failed without an error message."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    /// <summary>Duplicate a block the way TIA Portal copies (CreateFrom + rename): the target
    /// name must not exist yet; an optional requested number is disclosed, never claimed.</summary>
    public async Task<string> DuplicateBlockAsync(
        string blockPath, string newName, int? newNumber, string? targetBlockPath, string? projectPath, int? tiaVersion = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "duplicate_block",
                    BlockPath = blockPath,
                    NewName = newName,
                    NewNumber = newNumber,
                    TargetBlockPath = targetBlockPath,
                    ProjectPath = effectiveProjectPath,
                    AllowTiaConfirmations = true,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? string.Empty
                : $"Error: {response.Error ?? "The TIA Openness worker failed without an error message."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> ListTagTablesAsync(string? plcName, string? projectPath, int? tiaVersion = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "list_tag_tables",
                    PlcName = plcName,
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "[]"
                : $"Error: {response.Error ?? "The TIA Openness worker failed without an error message."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> CompileCheckAsync(string? blockPath, string? plcName, string? projectPath, int? tiaVersion = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "compile_check",
                    BlockPath = blockPath,
                    PlcName = plcName,
                    ProjectPath = effectiveProjectPath,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? "{}"
                : $"Error: {response.Error ?? "The TIA Openness worker failed without an error message."}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public Task<string> CreateTagTableAsync(
        string? plcName,
        string tableName,
        string? folderPath,
        string? projectPath,
        int? tiaVersion = null)
    {
        return SendBoundProjectRequestAsync(
            "create_tag_table",
            projectPath,
            request =>
            {
                request.PlcName = plcName;
                request.TableName = tableName;
                request.FolderPath = folderPath;
                request.Confirm = true;
                request.AllowTiaConfirmations = true;
            },
            "{}",
            tiaVersion);
    }

    public Task<string> DeleteTagTableAsync(
        string? plcName,
        string tableName,
        string? folderPath,
        string? projectPath,
        int? tiaVersion = null)
    {
        return SendBoundProjectRequestAsync(
            "delete_tag_table",
            projectPath,
            request =>
            {
                request.PlcName = plcName;
                request.TableName = tableName;
                request.FolderPath = folderPath;
                request.Confirm = true;
                request.AllowTiaConfirmations = true;
            },
            "{}",
            tiaVersion);
    }

    public Task<string> CreateTagAsync(
        string? plcName,
        string tableName,
        string? folderPath,
        string name,
        string dataType,
        string? logicalAddress,
        string? projectPath,
        int? tiaVersion = null)
    {
        return SendBoundProjectRequestAsync(
            "create_tag",
            projectPath,
            request =>
            {
                request.PlcName = plcName;
                request.TableName = tableName;
                request.FolderPath = folderPath;
                request.Name = name;
                request.DataType = dataType;
                request.LogicalAddress = logicalAddress;
                request.Confirm = true;
                request.AllowTiaConfirmations = true;
            },
            "{}",
            tiaVersion);
    }

    public Task<string> UpdateTagAsync(
        string? plcName,
        string tableName,
        string? folderPath,
        string name,
        string? newName,
        string? dataType,
        string? logicalAddress,
        bool? externalAccessible,
        bool? externalVisible,
        bool? externalWritable,
        bool? isSafety,
        string? projectPath,
        int? tiaVersion = null)
    {
        return SendBoundProjectRequestAsync(
            "update_tag",
            projectPath,
            request =>
            {
                request.PlcName = plcName;
                request.TableName = tableName;
                request.FolderPath = folderPath;
                request.Name = name;
                request.NewName = newName;
                request.DataType = dataType;
                request.LogicalAddress = logicalAddress;
                request.ExternalAccessible = externalAccessible;
                request.ExternalVisible = externalVisible;
                request.ExternalWritable = externalWritable;
                request.IsSafety = isSafety;
                request.Confirm = true;
                request.AllowTiaConfirmations = true;
            },
            "{}",
            tiaVersion);
    }

    public Task<string> DeleteTagAsync(
        string? plcName,
        string tableName,
        string? folderPath,
        string name,
        string? projectPath,
        int? tiaVersion = null)
    {
        return SendBoundProjectRequestAsync(
            "delete_tag",
            projectPath,
            request =>
            {
                request.PlcName = plcName;
                request.TableName = tableName;
                request.FolderPath = folderPath;
                request.Name = name;
                request.Confirm = true;
                request.AllowTiaConfirmations = true;
            },
            "{}",
            tiaVersion);
    }

    public Task<string> CreateUserConstantAsync(
        string? plcName,
        string tableName,
        string? folderPath,
        string name,
        string dataType,
        string value,
        string? projectPath,
        int? tiaVersion = null)
    {
        return SendBoundProjectRequestAsync(
            "create_user_constant",
            projectPath,
            request =>
            {
                request.PlcName = plcName;
                request.TableName = tableName;
                request.FolderPath = folderPath;
                request.Name = name;
                request.DataType = dataType;
                request.Value = value;
                request.Confirm = true;
                request.AllowTiaConfirmations = true;
            },
            "{}",
            tiaVersion);
    }

    public Task<string> UpdateUserConstantAsync(
        string? plcName,
        string tableName,
        string? folderPath,
        string name,
        string? dataType,
        string? value,
        string? projectPath,
        int? tiaVersion = null)
    {
        return SendBoundProjectRequestAsync(
            "update_user_constant",
            projectPath,
            request =>
            {
                request.PlcName = plcName;
                request.TableName = tableName;
                request.FolderPath = folderPath;
                request.Name = name;
                request.DataType = dataType;
                request.Value = value;
                request.Confirm = true;
                request.AllowTiaConfirmations = true;
            },
            "{}",
            tiaVersion);
    }

    public Task<string> DeleteUserConstantAsync(
        string? plcName,
        string tableName,
        string? folderPath,
        string name,
        string? projectPath,
        int? tiaVersion = null)
    {
        return SendBoundProjectRequestAsync(
            "delete_user_constant",
            projectPath,
            request =>
            {
                request.PlcName = plcName;
                request.TableName = tableName;
                request.FolderPath = folderPath;
                request.Name = name;
                request.Confirm = true;
                request.AllowTiaConfirmations = true;
            },
            "{}",
            tiaVersion);
    }

    public Task<string> GetProjectStatusAsync(string? projectPath, int? tiaVersion = null)
    {
        // A version Super Tia has no worker build for must not ride a newer build and come back stamped
        // with the requested version (a V21 project once came back as "version": 15).
        if (tiaVersion is < 16)
        {
            return Task.FromResult("Error: Super Tia has no worker build for TIA Portal V" + tiaVersion
                + " (builds exist for V16, V17-V20 and V21+). Its projects cannot be read.");
        }

        return SendBoundProjectRequestAsync(
            "get_project_status",
            projectPath,
            _ => { },
            "{}",
            tiaVersion);
    }

    public async Task<string> OpenProjectAsync(string projectPath, bool forceRebind, int? tiaVersion = null)
    {
        if (!CanBind(projectPath, forceRebind, out var bindingError))
        {
            return $"Error: {bindingError}";
        }

        try
        {
            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "open_project",
                    ProjectPath = projectPath,
                    Confirm = true,
                    ForceRebind = forceRebind,
                    AllowTiaConfirmations = true,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            if (!response.Success)
            {
                return FormatWorkerError(response);
            }

            var previousBound = _projectSessionBinding.BoundProjectPath;
            if (!_projectSessionBinding.Bind(projectPath, forceRebind, out var bindError))
            {
                return $"Error: {bindError}";
            }

            if (!string.Equals(previousBound, _projectSessionBinding.BoundProjectPath, StringComparison.OrdinalIgnoreCase))
            {
                EvictStaleExtractions(previousBound);
            }

            return response.Payload ?? "{}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public async Task<string> CreateProjectAsync(
        string projectDirectory,
        string projectName,
        string? author,
        string? comment,
        int? tiaVersion = null)
    {
        try
        {
            var response = await SendAsync(
                new WorkerRequest
                {
                    Method = "create_project",
                    ProjectDirectory = projectDirectory,
                    ProjectName = projectName,
                    Author = author,
                    Comment = comment,
                    Confirm = true,
                    AllowTiaConfirmations = true,
                    TiaVersion = tiaVersion
                }).ConfigureAwait(false);

            if (!response.Success)
            {
                return FormatWorkerError(response);
            }

            var projectPath = TryReadProjectPath(response.Payload);
            if (!string.IsNullOrWhiteSpace(projectPath))
            {
                var previousBound1 = _projectSessionBinding.BoundProjectPath;
        _projectSessionBinding.Bind(projectPath!, forceRebind: true, out _);
        EvictStaleExtractions(previousBound1);
            }

            return response.Payload ?? "{}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    public Task<string> SaveProjectAsync(string? projectPath, int? tiaVersion = null)
    {
        return SendBoundProjectRequestAsync(
            "save_project",
            projectPath,
            request =>
            {
                request.Confirm = true;
                request.AllowTiaConfirmations = true;
            },
            "{}",
            tiaVersion);
    }

    public async Task<string> SaveProjectAsAsync(
        string? projectPath,
        string targetDirectory,
        string targetName,
        bool rebind,
        int? tiaVersion = null)
    {
        var result = await SendBoundProjectRequestAsync(
            "save_project_as",
            projectPath,
            request =>
            {
                request.TargetDirectory = targetDirectory;
                request.TargetName = targetName;
                request.Rebind = rebind;
                request.Confirm = true;
                request.AllowTiaConfirmations = true;
            },
            "{}",
            tiaVersion).ConfigureAwait(false);

        if (rebind && !result.StartsWith("Error:", StringComparison.OrdinalIgnoreCase))
        {
            var copiedProjectPath = TryReadProjectPath(result);
            if (!string.IsNullOrWhiteSpace(copiedProjectPath))
            {
                var previousBound2 = _projectSessionBinding.BoundProjectPath;
        _projectSessionBinding.Bind(copiedProjectPath!, forceRebind: true, out _);
        EvictStaleExtractions(previousBound2);
            }
        }

        return result;
    }

    public async Task<string> RetrieveProjectAsync(string zapPath, string retrieveDirectory, int? tiaVersion = null)
    {
        var response = await SendAsync(new WorkerRequest
        {
            Method = "retrieve_project",
            Confirm = true,
            RetrieveZapPath = zapPath,
            RetrieveDirectory = retrieveDirectory,
            TiaVersion = tiaVersion
        }, TimeSpan.FromMinutes(10)).ConfigureAwait(false);
        return response.Success
            ? response.Payload ?? "{}"
            : $"Error: {response.Error ?? "Failed to retrieve the archive."}";
    }

    public Task<string> ListGlobalLibraryAsync(string libraryPath, string? projectPath, int? tiaVersion = null) =>
        SendBoundProjectRequestAsync(
            "list_global_library",
            projectPath,
            request =>
            {
                request.LibraryPath = libraryPath;
            },
            "{}",
            tiaVersion);

    public Task<string> ArchiveProjectAsync(
        string? projectPath,
        string archiveDirectory,
        string archiveName,
        string? mode,
        bool saveBeforeArchive,
        bool allowClosedProject = false,
        int? tiaVersion = null)
    {
        if (!ArchiveModeNames.TryNormalize(mode, out var normalizedMode, out var modeError))
        {
            return Task.FromResult($"Error: {modeError}");
        }

        return SendBoundProjectRequestAsync(
            "archive_project",
            projectPath,
            request =>
            {
                request.AllowClosedProject = allowClosedProject;
                request.ArchiveDirectory = archiveDirectory;
                request.ArchiveName = archiveName;
                request.ArchiveMode = normalizedMode;
                request.SaveBeforeArchive = saveBeforeArchive;
                request.Confirm = true;
                request.AllowTiaConfirmations = true;
            },
            "{}",
            tiaVersion);
    }

    public async Task<string> CloseProjectAsync(string? projectPath, bool saveBeforeClose, int? tiaVersion = null)
    {
        var result = await SendBoundProjectRequestAsync(
            "close_project",
            projectPath,
            request =>
            {
                request.SaveBeforeClose = saveBeforeClose;
                request.Confirm = true;
                request.AllowTiaConfirmations = true;
            },
            "{}",
            tiaVersion).ConfigureAwait(false);

        if (!result.StartsWith("Error:", StringComparison.OrdinalIgnoreCase))
        {
            var cleared = _projectSessionBinding.Clear(projectPath, out _);
            if (cleared is false)
            {
                _projectSessionBinding.Clear(null, out _);
            }

            EvictStaleExtractions(projectPath);
        }

        return result;
    }

    /// <summary>read_plc_values: live absolute-address reads over S7comm (read-only, explicit CPU).</summary>
    public Task<string> ReadPlcValuesAsync(string? cpu, string? ip, int? rack, int? slot, string? password,
        System.Collections.Generic.List<SuperTia.Contracts.PlcValueItemInfo> items, string? projectPath, int? tiaVersion = null)
    {
        if (tiaVersion is < 16 or > 99)
        {
            return Task.FromResult($"Error: Super Tia has no worker build for TIA Portal V{tiaVersion}. Supported versions are 16, 18 and 21.");
        }

        return SendBoundProjectRequestAsync(
            "read_plc_values",
            projectPath,
            request =>
            {
                request.Cpu = cpu;
                request.CpuIp = ip;
                request.Rack = rack;
                request.Slot = slot;
                request.Password = password;
                request.Items = items;
            },
            "{}",
            tiaVersion);
    }

    /// <summary>test_plc_connection: reachability, CPU status, order code and protection level.</summary>
    public Task<string> TestPlcConnectionAsync(string? cpu, string? ip, int? rack, int? slot, string? password,
        string? projectPath, int? tiaVersion = null)
    {
        if (tiaVersion is < 16 or > 99)
        {
            return Task.FromResult($"Error: Super Tia has no worker build for TIA Portal V{tiaVersion}. Supported versions are 16, 18 and 21.");
        }

        return SendBoundProjectRequestAsync(
            "test_plc_connection",
            projectPath,
            request =>
            {
                request.Cpu = cpu;
                request.CpuIp = ip;
                request.Rack = rack;
                request.Slot = slot;
                request.Password = password;
            },
            "{}",
            tiaVersion);
    }

    private async Task<string> SendBoundProjectRequestAsync(
        string method,
        string? projectPath,
        Action<WorkerRequest> configure,
        string emptyPayload,
        int? tiaVersion = null)
    {
        try
        {
            if (!_projectSessionBinding.TryResolve(projectPath, out var effectiveProjectPath, out var bindingError))
            {
                return $"Error: {bindingError}";
            }

            var request = new WorkerRequest
            {
                Method = method,
                ProjectPath = effectiveProjectPath,
                TiaVersion = tiaVersion
            };
            configure(request);

            var response = await SendAsync(request).ConfigureAwait(false);

            return response.Success
                ? response.Payload ?? emptyPayload
                : FormatWorkerError(response);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    private bool CanBind(string projectPath, bool forceRebind, out string? error)
    {
        error = null;

        if (string.IsNullOrWhiteSpace(projectPath))
        {
            error = "Project path is required.";
            return false;
        }

        var boundProjectPath = _projectSessionBinding.BoundProjectPath;
        if (boundProjectPath is null ||
            forceRebind ||
            string.Equals(boundProjectPath, projectPath.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        error = $"This MCP session is already bound to project '{boundProjectPath}' and cannot use '{projectPath}'. Start a new MCP session for a different TIA project or set forceRebind=true.";
        return false;
    }

    private static string FormatWorkerError(WorkerResponse response)
    {
        return $"Error: {response.Error ?? "The TIA Openness worker failed without an error message."}";
    }

    private static string? TryReadProjectPath(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return null;
        }

        using var document = JsonDocument.Parse(payload);
        if (document.RootElement.TryGetProperty("projectPath", out var projectPath) &&
            projectPath.ValueKind == JsonValueKind.String)
        {
            return projectPath.GetString();
        }

        if (document.RootElement.TryGetProperty("project", out var project) &&
            project.ValueKind == JsonValueKind.Object &&
            project.TryGetProperty("path", out var statusPath) &&
            statusPath.ValueKind == JsonValueKind.String)
        {
            return statusPath.GetString();
        }

        return null;
    }

    // --- Persistent worker processes -------------------------------------------------------
    // The worker's Main() loops on stdin (one request line -> one response line), so a single
    // process can serve many requests. Keeping it alive lets the worker's STATIC caches
    // (CodeIndexCache, WorkerCache) persist across calls, so tag_usage/search_code/hmi_tag_trace
    // don't re-export every block on every call. OpennessWorkerClient is a singleton.
    // One worker per TIA Portal version: each worker process attaches to its own TIA Portal, and
    // versions never share a handle — the single shared handle of earlier builds was why a parallel
    // scan hung (starting one version's worker disposed another's mid-call). Calls to the SAME
    // version serialize on that version's lock; different versions run in parallel.
    private readonly object _workersGate = new();
    private readonly Dictionary<int, WorkerHandle> _workers = new();
    private readonly Dictionary<int, VersionGate> _gates = new();

    /// <summary>The serialization gate of one TIA version: the lock plus what the busy error and
    /// worker_status say about it — who is in flight, how many calls wait, since when.</summary>
    private sealed class VersionGate
    {
        public readonly SemaphoreSlim Lock = new(1, 1);
        public readonly int TiaVersion;
        private int _waiting;
        private volatile string? _inFlight;
        private long _started;

        public VersionGate(int tiaVersion) => TiaVersion = tiaVersion;

        public void AdjustWaiting(int delta) => Interlocked.Add(ref _waiting, delta);

        public void Enter(string method)
        {
            _inFlight = method;
            _started = Stopwatch.GetTimestamp();
        }

        public void Exit() => _inFlight = null;

        /// <summary>(method, waiting count, in-flight seconds) right now. Waiting excludes the
        /// caller that already left the queue.</summary>
        public (string? Method, int Waiting, double Seconds) Snapshot()
        {
            var seconds = _inFlight is null
                ? 0
                : (Stopwatch.GetTimestamp() - _started) / (double)Stopwatch.Frequency;
            return (_inFlight, Math.Max(0, Interlocked.CompareExchange(ref _waiting, 0, 0)), seconds);
        }

        public VersionBusy SnapshotRecord() =>
            new(TiaVersion, _inFlight is not null, _inFlight,
                Math.Max(0, Interlocked.CompareExchange(ref _waiting, 0, 0)),
                (int)Snapshot().Seconds, null, null);
    }

    private VersionGate GateOf(int tiaVersion)
    {
        lock (_workersGate)
        {
            if (_gates.TryGetValue(tiaVersion, out var existing)) return existing;
            var created = new VersionGate(tiaVersion);
            _gates[tiaVersion] = created;
            return created;
        }
    }

    private sealed class WorkerHandle : IDisposable
    {
        public WorkerHandle(Process process, int tiaVersion)
        {
            Process = process;
            TiaVersion = tiaVersion;
        }

        public Process Process { get; }

        /// <summary>TIA version this worker was spawned for (0 = auto-detect).</summary>
        public int TiaVersion { get; }

        public bool Dead { get; set; }

        public void Dispose()
        {
            TryKill(Process);
            Process.Dispose();
        }
    }

    /// <summary>Snapshot of the persistent worker process status (for diagnostics and the
    /// <c>worker_status</c> MCP tool). No TIA Portal interaction is needed to produce it. The
    /// busy list is additive (null when empty): per version, what is in flight, how many calls
    /// wait, and what the TIA Portal window looks like right now.</summary>
    public sealed record WorkerStatus(bool IsAlive, int TiaVersion, bool EverStarted, IReadOnlyList<VersionBusy>? BusyVersions = null);

    /// <summary>The busy/window state of one TIA version (for worker_status and the doctor).</summary>
    public sealed record VersionBusy(int TiaVersion, bool IsBusy, string? InFlightMethod, int Waiting, int SecondsInFlight, string? WindowState, string? WindowDetail);

    /// <summary>Pure status evaluation (unit-tested). A worker counts as alive only when one
    /// exists, is not flagged dead, and has not exited. The version is reported only when exactly
    /// one version is alive (a dead worker's version is meaningless and could mislead callers);
    /// several alive versions are shown as 0, "for more versions than one".</summary>
    internal static WorkerStatus EvaluateStatus(IReadOnlyList<(bool HasWorker, bool IsDead, bool HasExited, int TiaVersion)> workers)
    {
        var alive = workers.Where(w => w.HasWorker && !w.IsDead && !w.HasExited).ToList();
        return new WorkerStatus(alive.Count > 0, alive.Count == 1 ? alive[0].TiaVersion : 0, workers.Count > 0);
    }

    /// <summary>Current persistent-worker status over the workers of every version, plus the
    /// busy/window state per version. The Win32 window probe is a read-only query of the TIA
    /// processes — it is NOT an Openness attach, so the "does not touch TIA Portal" promise of
    /// worker_status holds (nothing is sent, nothing waits).</summary>
    public WorkerStatus GetStatus()
    {
        WorkerStatus status;
        List<VersionBusy> rows;
        lock (_workersGate)
        {
            status = EvaluateStatus(_workers
                .Select(pair => (true, pair.Value.Dead, SafelyHasExited(pair.Value.Process), pair.Value.TiaVersion))
                .ToList());
            rows = _gates.Values.Select(gate => gate.SnapshotRecord()).ToList();
        }

        var windows = PortalWindowProbe.ProbeRunningPortals()
            .GroupBy(reading => reading.Facts.MajorVersion)
            .ToDictionary(group => group.Key, group => group.First().Verdict);
        foreach (var (version, verdict) in windows)
        {
            var row = rows.FirstOrDefault(row => row.TiaVersion == version);
            if (row is not null)
            {
                rows.Remove(row);
                rows.Add(row with { WindowState = verdict.State, WindowDetail = verdict.Detail });
            }
            else
            {
                rows.Add(new VersionBusy(version, IsBusy: false, null, 0, 0, verdict.State, verdict.Detail));
            }
        }

        return status with { BusyVersions = rows.Count > 0 ? rows : null };
    }

    internal static int ResolveTiaVersion(int? requested)
    {
        if (requested.HasValue)
        {
            Diag($"[TIA-VERSION] tiaVersion={requested.Value} from tool call argument");
            return requested.Value;
        }

        var versionFile = Environment.GetEnvironmentVariable("TIA_VERSION_FILE");
        Diag($"[TIA-VERSION] tiaVersion not set in tool call. TIA_VERSION_FILE env={versionFile ?? "(null)"}");
        if (!string.IsNullOrEmpty(versionFile) && File.Exists(versionFile))
        {
            var content = File.ReadAllText(versionFile).Trim();
            Diag($"[TIA-VERSION] Read version file content: '{content}'");
            if (int.TryParse(content, out var defaultVersion))
            {
                Diag($"[TIA-VERSION] Set tiaVersion={defaultVersion} from file");
                return defaultVersion;
            }
        }
        else if (string.IsNullOrEmpty(versionFile))
        {
            Diag("[TIA-VERSION] TIA_VERSION_FILE env var not set - falling back to auto-detect");
        }
        else
        {
            Diag($"[TIA-VERSION] Version file not found at: {versionFile} - falling back to auto-detect");
        }

        return 0; // 0 = auto-detect
    }

    private WorkerHandle GetOrStartWorker(int tiaVersion)
    {
        lock (_workersGate)
        {
            if (_workers.TryGetValue(tiaVersion, out var live)
                && !live.Dead
                && !SafelyHasExited(live.Process))
            {
                return live;
            }

            // (Re)start: dispose the dead worker of this version, then spawn a fresh one.
            if (_workers.TryGetValue(tiaVersion, out var old))
            {
                _workers.Remove(tiaVersion);
                try { old.Dispose(); } catch { /* ignore */ }
            }

            var started = StartWorker(tiaVersion);
            _workers[tiaVersion] = started;
            return started;
        }
    }

    private WorkerHandle StartWorker(int tiaVersion)
    {
        var workerPath = LocateWorkerExecutable(tiaVersion == 0 ? null : tiaVersion);
        Diag($"[TIA-VERSION] Worker path: {workerPath}");
        var startInfo = new ProcessStartInfo
        {
            FileName = workerPath,
            WorkingDirectory = Path.GetDirectoryName(workerPath) ?? AppContext.BaseDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        if (tiaVersion != 0)
        {
            startInfo.Environment["TIA_PREFERRED_VERSION"] = tiaVersion.ToString();
        }

        // The version assemblies lie beside this host: tell the starter where, when it does not lie beside them too.
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, WorkerExeName)))
        {
            startInfo.Environment[WorkerLayout.HomeVariable] = AppContext.BaseDirectory;
        }

        var process = Process.Start(startInfo) ??
            throw new InvalidOperationException("Failed to start the TIA Openness worker process.");

        // Drain stderr continuously so the pipe buffer never deadlocks the worker.
        _ = Task.Run(async () =>
        {
            try
            {
                string? line;
                while ((line = await process.StandardError.ReadLineAsync().ConfigureAwait(false)) is not null)
                {
                    Diag("[TIA worker] " + line);
                }
            }
            catch { /* worker exited */ }
        });

        return new WorkerHandle(process, tiaVersion);
    }

    /// <summary>
    /// What a call answers instead of waiting for TIA Portal's question, or null when it may connect: the TIA Portal of
    /// the version asks, the call does not say that the person is asked, and the method connects. <c>get_tia_version</c>
    /// reads the installation only. Unknown trust (the list could not be read) connects as before.
    /// </summary>
    internal static string? TrustRefusal(string method, bool askTrust, TrustState? trust, int majorVersion) =>
        trust == TrustState.Asks && !askTrust && method != "get_tia_version" ? TrustQuestion.Text(majorVersion) : null;

    /// <summary>
    /// Whether the TIA Portal of a major version connects to the worker starter without its question (see
    /// <see cref="Approval.TrustOf"/>); null when the starter or the list could not be read.
    /// </summary>
    public static TrustState? TrustOf(int majorVersion)
    {
        if (majorVersion <= 0) return null;
        try
        {
            var starter = LocateWorkerExecutable(majorVersion);
            if (!File.Exists(starter)) return null;
            var hash = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(starter)));
            return Approval.TrustOf(new WindowsAllowList(), starter, hash, File.GetLastWriteTimeUtc(starter), majorVersion);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    private static bool SafelyHasExited(Process process)
    {
        try { return process.HasExited; }
        catch { return true; }
    }

    private static async Task<string?> ReadLineWithTimeoutAsync(StreamReader reader, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        var readTask = reader.ReadLineAsync();
        var completed = await Task.WhenAny(readTask, Task.Delay(Timeout.InfiniteTimeSpan, cts.Token))
            .ConfigureAwait(false);
        if (completed != readTask)
        {
            return null; // timed out
        }

        return await readTask.ConfigureAwait(false);
    }

    /// <summary>
    /// The progress-enabled SendAsync: with <paramref name="onProgress"/>, interim
    /// {"type":"progress",...} stdout lines are dispatched to it and the loop keeps waiting for the
    /// one real response within the SAME overall deadline (each read is bounded by the remaining
    /// budget — progress lines can never extend the call). Without it, byte-identical behavior.
    /// </summary>
    private async Task<WorkerResponse> SendAsync(WorkerRequest request, TimeSpan? timeout = null, Action<WorkerProgress>? onProgress = null)
    {
        if (onProgress is null)
        {
            return await SendAsyncCore(request, timeout).ConfigureAwait(false);
        }
        return await SendAsyncCore(request, timeout, onProgress).ConfigureAwait(false);
    }

    private async Task<WorkerResponse> SendAsyncCore(WorkerRequest request, TimeSpan? timeout = null, Action<WorkerProgress>? onProgress = null)
    {
        var tiaVersion = ResolveTiaVersion(request.TiaVersion);
        request.TiaVersion = tiaVersion == 0 ? null : tiaVersion;
        // A TIA Portal that does not trust the worker asks before it connects: the call answers at once with what to
        // do, unless it says that the person is asked (see TrustQuestion).
        var refusal = TrustRefusal(request.Method, request.AskTrust, TrustOf(tiaVersion), tiaVersion);
        if (refusal != null)
        {
            Diag($"[TRUST] {refusal}");
            return new WorkerResponse { Error = refusal };
        }

        // Per-call timeout override (e.g. the fast scan timeout). Defaults to the
        // long worker timeout sized for heavy writes/compiles. The same budget bounds the
        // QUEUE wait: a caller that would wait longer than it would ever get to run gives up
        // with a good busy answer instead of silently stacking up behind an in-flight call.
        var effectiveTimeout = timeout ?? WorkerTimeout;

        var gate = GateOf(tiaVersion);
        gate.AdjustWaiting(+1);
        var acquired = await gate.Lock.WaitAsync(effectiveTimeout).ConfigureAwait(false);
        if (!acquired)
        {
            gate.AdjustWaiting(-1);
            var window = PortalWindowProbe.VerdictForVersion(tiaVersion);
            return new WorkerResponse { Error = BusyMessage(tiaVersion, gate.Snapshot(), window) };
        }

        try
        {
            gate.Enter(request.Method);
            var worker = GetOrStartWorker(tiaVersion);

            string? responseLine;
            try
            {
                await worker.Process.StandardInput.WriteLineAsync(
                    JsonSerializer.Serialize(request, JsonOptions)).ConfigureAwait(false);
                await worker.Process.StandardInput.FlushAsync().ConfigureAwait(false);
                if (onProgress is null)
                {
                    responseLine = await ReadLineWithTimeoutAsync(
                        worker.Process.StandardOutput, effectiveTimeout).ConfigureAwait(false);
                }
                else
                {
                    responseLine = null;
                    var deadline = DateTime.UtcNow + effectiveTimeout;
                    while (true)
                    {
                        var remaining = deadline - DateTime.UtcNow;
                        if (remaining <= TimeSpan.Zero)
                        {
                            break; // budget spent -> the null-response path reports the timeout
                        }
                        var candidate = await ReadLineWithTimeoutAsync(
                            worker.Process.StandardOutput, remaining).ConfigureAwait(false);
                        if (candidate is null)
                        {
                            responseLine = null;
                            break;
                        }
                        if (WorkerProgress.IsProgressLine(candidate))
                        {
                            var progress = JsonSerializer.Deserialize<WorkerProgress>(candidate, JsonOptions);
                            if (progress is not null)
                            {
                                onProgress(progress);
                            }
                            continue; // keep waiting for the real response within the same budget
                        }
                        responseLine = candidate;
                        break;
                    }
                }
            }
            catch (IOException)
            {
                responseLine = null; // pipe broke -> treat the worker as dead below
            }

            if (string.IsNullOrWhiteSpace(responseLine))
            {
                var exited = SafelyHasExited(worker.Process);
                worker.Dead = true;
                lock (_workersGate)
                {
                    var entry = _workers.First(pair => ReferenceEquals(pair.Value, worker));
                    _workers.Remove(entry.Key);
                }
                try { worker.Dispose(); } catch { /* ignore */ }

                throw exited
                    ? new InvalidOperationException("The connection to TIA Portal broke (TIA Portal may have been closed). Try again.")
                    : new InvalidOperationException($"TIA Portal did not answer within {(int)effectiveTimeout.TotalSeconds} s: it is busy, for example while it saves or compiles the project, or one of its windows waits for your answer. Look at the window of TIA Portal, then try again."
                        + TimeoutAppendix(tiaVersion, gate));
            }

            var response = JsonSerializer.Deserialize<WorkerResponse>(responseLine, JsonOptions);
            return response ?? throw new InvalidOperationException("The TIA Openness worker returned an empty response.");
        }
        finally
        {
            gate.Exit();
            gate.Lock.Release();
        }
    }

    /// <summary>Pure: what a caller that gave up waiting in the version's queue reads. Names the
    /// version, the in-flight method, the remaining queue and — when the Win32 probe sees one —
    /// the blocked window. The call was never sent, so nothing is killed and the worker keeps
    /// its caches and its attached TIA session.</summary>
    internal static string BusyMessage(int tiaVersion, (string? Method, int Waiting, double Seconds) snapshot, PortalWindowProbe.Verdict? window)
    {
        var method = snapshot.Method ?? "another call";
        var text = $"TIA Portal V{tiaVersion} is busy with {method} ({snapshot.Seconds:F0} s in flight, {snapshot.Waiting} call(s) still waiting). This call was not sent and nothing was killed; the worker keeps its caches and its attached TIA session.";
        if (window is not null &&
            window.State is PortalWindowProbe.Verdict.Modal or PortalWindowProbe.Verdict.NotPumping or PortalWindowProbe.Verdict.MemoryPressure)
        {
            text += $" The TIA Portal window shows: {window.Detail}.";
        }

        return text;
    }

    /// <summary>Additive context for the read-timeout message: the original sentence stays
    /// byte-identical (tests and trust-refusal matching rely on its shape); the appendix names
    /// the queue state and the TIA window verdict at the moment of the timeout.</summary>
    private static string TimeoutAppendix(int tiaVersion, VersionGate gate)
    {
        var snapshot = gate.Snapshot();
        var queue = snapshot.Method is null ? "no call is in flight" : $"{snapshot.Method} is still in flight ({snapshot.Seconds:F0} s)";
        var window = PortalWindowProbe.VerdictForVersion(tiaVersion);
        var windowText = window is null ? string.Empty : $" TIA window: {window.Detail}.";
        return $" Queue at the timeout: {queue}; {snapshot.Waiting} call(s) still waiting.{windowText}";
    }

    /// <summary>The ONE stable starter exe. TIA Portal approves one exact program file (path +
    /// modification date + SHA-256), so this exe never changes between Super Tia releases; it
    /// contains no TIA code and loads <c>v16\</c>, <c>v18\</c> or <c>v21\SuperTia.Openness.dll</c>
    /// from the folder it sits in.</summary>
    internal const string WorkerExeName = "SuperTia.Worker.exe";

    /// <summary>Map a TIA major version to the worker exe + the version folder the starter loads.
    /// Pure (no filesystem) so the version-routing is unit-testable. V16 -> V16 assembly (own
    /// Siemens DLLs); V17-V20 -> the V18 assembly (single Siemens.Engineering.dll; unverified on
    /// real TIA); V21+ and auto-detect (null) -> the V21 assembly (split Siemens DLLs). The host
    /// hands the version to the starter through TIA_PREFERRED_VERSION (see <see cref="StartWorker"/>);
    /// the routing itself lives in the starter.</summary>
    internal static (string WorkerName, string VersionFolder) WorkerIdentityForVersion(int? tiaVersion)
    {
        if (tiaVersion.HasValue && tiaVersion.Value == 16)
        {
            return (WorkerExeName, "v16");
        }

        if (tiaVersion.HasValue && tiaVersion.Value >= 17 && tiaVersion.Value < 21)
        {
            return (WorkerExeName, "v18");
        }

        return (WorkerExeName, "v21");
    }

    private static string LocateWorkerExecutable(int? tiaVersion = null)
    {
        var (workerName, versionFolder) = WorkerIdentityForVersion(tiaVersion);
        Diag($"[TIA-VERSION] Worker path resolving: {workerName} (version folder {versionFolder})");

        // The stable starter sits right beside the host: worker\bin\<Configuration>\ in a source
        // checkout, the install folder when deployed.
        var starterPath = Path.Combine(AppContext.BaseDirectory, workerName);
        if (File.Exists(starterPath))
        {
            return starterPath;
        }

        // Super Tia keeps the starter at a path that stays, two folders above the build this host runs from
        // (TIA Portal trusts the starter by its path).
        var kept = WorkerLayout.FindStarter(AppContext.BaseDirectory, File.Exists);
        if (kept is not null)
        {
            return kept;
        }

        // Development fallback: walk up from the host's folder (a differently placed build output)
        // to the solution root and probe the shared bin\<Configuration>\ layout folder.
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            foreach (var configuration in new[] { "Debug", "Release" })
            {
                var candidatePath = Path.Combine(directory.FullName, "bin", configuration, workerName);

                if (File.Exists(candidatePath))
                {
                    return candidatePath;
                }
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException(
            $"TIA Openness worker executable was not found ({workerName} for V{tiaVersion?.ToString() ?? "the detected version"}). Build the solution (dotnet build worker\\SuperTia.Worker.sln) and ensure {workerName} and the v16\\, v18\\, v21\\ folders are beside the MCP server executable.",
            starterPath);
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
        }
        catch (InvalidOperationException)
        {
        }
    }
}
