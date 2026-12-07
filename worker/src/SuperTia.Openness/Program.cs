using System.Text.Json;
using System.Text.Json.Serialization;
using Siemens.Engineering;
using Siemens.Engineering.SW;
using Sharp7;
using SuperTia.Contracts;
using SuperTia.Openness.Openness;
using WorkerTiaPortalSession = SuperTia.Openness.Openness.TiaPortalSession;

namespace SuperTia.Openness;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    static Program()
    {
        AssemblyResolver.Register();
    }

    /// <summary>Entry point of the version assembly. The stable starter (SuperTia.Worker.exe) loads
    /// this assembly with <see cref="System.Reflection.Assembly.LoadFrom(string)"/> and invokes this
    /// method; <paramref name="args"/> is reserved for the starter's own use and is ignored today.
    /// Returns the process exit code (0 = stdin closed normally).</summary>
    public static int Main(string[] args)
    {
        Console.InputEncoding = System.Text.Encoding.UTF8;
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        string? line;
        while ((line = Console.In.ReadLine()) is not null)
        {
            var response = HandleLine(line);
            Console.Out.WriteLine(JsonSerializer.Serialize(response, JsonOptions));
            Console.Out.Flush();
        }

        // The host's stdin ended: detach the cached session so TIA Portal sees a clean leave.
        WorkerSessionCache.DropForShutdown();
        return 0;
    }

    private static WorkerResponse HandleLine(string line)
    {
        WorkerSessionCache.BeginRequest();
        try
        {
            var request = JsonSerializer.Deserialize<WorkerRequest>(line, JsonOptions);
            if (request is null)
            {
                return Failure("Worker request was empty.");
            }

            // Mutations invalidate the structural-read cache AND the code index before running. A merge
            // action too: any of its steps may write blocks, types or tags through the engine, and "merge"
            // is not in the mutating set (only the dedicated write tools are).
            if (WorkerCache.IsMutating(request.Method) || request.Method == WriteGate.MergeMethod)
            {
                WorkerCache.Invalidate();
                CodeIndexCache.Clear();
            }

            // Cacheable structural reads: serve from cache before opening a TIA session.
            // Exception: a paginated browse_project_tree (maxNodes/skip, or the bounded
            // depth/startPath/cursor mode) bypasses the cache — BuildKey does not include paging
            // params, so a paged page would collide with the default whole-tree shape. Cache only
            // the default (un-paged) browse.
            bool pagedBrowse = request.Method == "browse_project_tree"
                && (request.MaxNodes.HasValue || request.Skip.HasValue
                    || request.Depth.HasValue
                    || !string.IsNullOrEmpty(request.StartPath)
                    || !string.IsNullOrEmpty(request.Cursor));
            string? cacheKey = null;
            if (WorkerCache.IsCacheable(request.Method) && !pagedBrowse)
            {
                cacheKey = WorkerCache.BuildKey(request.Method, request.ProjectPath, request.TiaVersion, request.PlcName);
                var cached = WorkerCache.TryGet(cacheKey);
                if (cached != null)
                {
                    return new WorkerResponse { Success = true, Payload = cached, Cached = true };
                }
            }

            return Guarded(request, () =>
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var response = Dispatch(request);
                // One self-healing retry for reads that failed fast on a reused cached session: the session
                // had gone stale (TIA Portal closed a project, or the user switched it) — drop it and run
                // again on a fresh attach. Never for writes (a write must never run twice), and never when
                // the first attempt was slow: the retry has to fit the caller's timeout, and a timed-out
                // call makes the MCP layer kill the whole worker host, which loses the cache.
                if (!response.Success && WorkerSessionCache.RetryFailed(request.Method, watch.ElapsedMilliseconds < 10_000))
                {
                    response = Dispatch(request);
                }

                if (response.Success && cacheKey != null)
                {
                    WorkerCache.Set(cacheKey, response.Payload ?? string.Empty);
                }

                return response;
            });
        }
        catch (JsonException ex)
        {
            return Failure($"Worker request was invalid JSON: {ex.Message}");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return Failure(ex.Message);
        }
    }

    /// <summary>
    /// One writer per machine (MachineWriteLock): a request that changes a project or a PLC waits for the Super Tia
    /// session that writes now; an action of the roll-out takes the same lock on the engine thread. And one user of
    /// TIA Portal per process: a reading request waits while a roll-out job of this process works in TIA Portal.
    /// </summary>
    private static WorkerResponse Guarded(WorkerRequest request, Func<WorkerResponse> run)
    {
        // The roll-out dispatcher answers its questions about jobs itself, at any time, and takes the machine's
        // write lock on the engine thread where its jobs run.
        if (request.Method == WriteGate.MergeMethod) return run();
        if (!WriteGate.Exclusive(request.Method))
        {
            var waited = DateTime.UtcNow;
            while (Merge.MergeService.JobRunning)
            {
                if (DateTime.UtcNow - waited > MachineWriteLock.DefaultWait)
                    return Failure("A roll-out job of this Super Tia session still works in TIA Portal. Wait until it is done, then read again.");
                Thread.Sleep(100);
            }

            return run();
        }

        using var gate = MachineWriteLock.Shared.Enter(request.Method, MachineWriteLock.DefaultWait, out var busy);
        if (gate == null) return Failure(busy!);
        return run();
    }

    private static WorkerResponse Dispatch(WorkerRequest request)
    {
        return request.Method switch
        {
                "browse_project_tree" => BrowseProjectTree(request),
                "list_plcs" => ListPlcs(request),
                "list_blocks" => ListBlocks(request),
                "list_plc_types" => ListPlcTypes(request),
                "find_tags" => FindTags(request),
                "search_code" => SearchCode(request),
                "tag_usage" => TagUsage(request),
                "knowhow_unlock" => KnowHowUnlock(request),
                "read_hardware_config" => ReadHardwareConfig(request),
#if !LEGACY_TIA_V16
                "search_equipment_catalog" => SearchEquipmentCatalog(request),
                "add_network_device" => AddNetworkDevice(request),
                "configure_network_device" => ConfigureNetworkDevice(request),
                "read_cross_references" => ReadCrossReferences(request),
                "tag_xref" => TagXref(request),
                "call_graph" => CallGraph(request),
#endif
#if LEGACY_TIA_V16
                // Not available on V16: its Openness API lacks the cross-reference service (the
                // reader file is excluded from this build). Point the agent at the alternatives.
                "read_cross_references" or "tag_xref" or "call_graph" => Failure(
                    $"Error: {request.Method} is not available for TIA Portal V16: its Openness API has no cross-reference service. " +
                    "Use search_code and tag_usage instead, or open the project in TIA Portal V18/V21 for the cross-reference tools."),
                "search_equipment_catalog" or "add_network_device" or "configure_network_device" => Failure(
                    $"Error: {request.Method} is not available for TIA Portal V16 (the V16 worker build does not include it). " +
                    "Open the project in TIA Portal V18/V21 instead."),
#endif

                "extract_plc_blocks"  => ExtractPlcBlocks(request),
                "merge"               => Merge.MergeDispatcher.Dispatch(request),
                "get_block_content"   => GetBlockContent(request),
                "update_block_logic"  => UpdateBlockLogic(request),
                "duplicate_block"     => DuplicateBlock(request),
                "delete_block"        => DeleteBlock(request),
                "list_tag_tables"     => ListTagTables(request),
                "test_plc_connection"  => TestPlcConnection(request),
                "read_plc_values"      => ReadPlcValues(request),
                "protection_report"    => ProtectionReport(request),
                "hmi_users_read"       => HmiUsersRead(request),
                "project_users_read"   => ProjectUsersRead(request),
                "compile_check"       => CompileCheck(request),
                "create_tag_table"    => CreateTagTable(request),
                "delete_tag_table"    => DeleteTagTable(request),
                "create_tag"          => CreateTag(request),
                "update_tag"          => UpdateTag(request),
                "delete_tag"          => DeleteTag(request),
                "create_user_constant" => CreateUserConstant(request),
                "update_user_constant" => UpdateUserConstant(request),
                "delete_user_constant" => DeleteUserConstant(request),
                "get_project_status"  => GetProjectStatus(request),
                "open_project"        => OpenProject(request),
                "create_project"      => CreateProject(request),
                "save_project"        => SaveProject(request),
                "save_project_as"     => SaveProjectAs(request),
                "archive_project"     => ArchiveProject(request),
                "retrieve_project"    => RetrieveProject(request),
                "list_global_library" => ListGlobalLibrary(request),
                "close_project"       => CloseProject(request),
                "read_block_interface" => ReadBlockInterface(request),
                "export_plc_type"     => ExportPlcType(request),
                "export_tag_table_xml" => ExportTagTableXml(request),
                "export_tag_table_json" => ExportTagTableJson(request),
                "list_connections"    => ListConnections(request),
                "browse_hmi_screens"  => BrowseHmiScreens(request),
                "hmi_tag_trace"       => HmiTagTrace(request),
                "export_hmi_screen"   => ExportHmiScreen(request),
                "import_hmi_screen"   => ImportHmiScreen(request),
                "create_hmi_screen"   => CreateHmiScreen(request),
                "list_hmi_tags"       => HmiTagOps.List(request),
                "list_hmi_classic_tags" => ListHmiClassicTags(request),
                "create_hmi_tag"      => HmiTagOps.Mutate(request),
                "update_hmi_tag"      => HmiTagOps.Mutate(request),
                "delete_hmi_tag"      => HmiTagOps.Mutate(request),
                "delete_hmi_screen"   => HmiTagOps.DeleteScreen(request),
                "start_plc"           => StartPlc(request),
                "stop_plc"            => StopPlc(request),
                "download_plc"        => DownloadPlc(request),
                "create_block_group"  => CreateBlockGroup(request),
                "delete_block_group"  => DeleteBlockGroup(request),
                "get_type_content"    => GetTypeContent(request),
                "update_type_content" => UpdateTypeContent(request),
                "create_subnet"       => CreateSubnet(request),
                "update_subnet"       => UpdateSubnet(request),
                "delete_subnet"       => DeleteSubnet(request),
                "get_tia_version"     => GetTiaVersion(request),
                "list_system_constants" => ListSystemConstants(request),
                "scan_project"        => ScanProject(request),
                _                     => Failure($"Unsupported worker method '{request.Method}'.")
            };
    }

    private static WorkerResponse BrowseProjectTree(WorkerRequest request)
    {
        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);
            var walker = new ProjectTreeWalker();

            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            Console.Error.WriteLine($"[BROWSE] Project='{session.Project.Name}' — walking tree (plcName='{request.PlcName}')...");
            var tree = walker.Walk(session.Project, request.PlcName);
            Console.Error.WriteLine($"[BROWSE] Walk complete: {tree.Count} root device node(s).");

            // Bounded traversal (depth/startPath/cursor): normalized order + depth/start pruning +
            // cursor paging, capped at TreeCursorPaging.DefaultMaxNodes. Kept strictly separate
            // from both legacy shapes below so they stay byte-identical for existing consumers.
            if (request.Depth.HasValue || !string.IsNullOrEmpty(request.StartPath) || !string.IsNullOrEmpty(request.Cursor))
            {
                return BoundedBrowse(tree, request);
            }

            // Paginate only when the caller opts in (maxNodes/skip). Default = whole tree, byte-identical
            // to the legacy response, so existing consumers are unaffected.
            if (request.MaxNodes.HasValue || request.Skip.HasValue)
            {
                var (page, totalCount, nextSkip) = TreePagination.Page(tree, request.MaxNodes, request.Skip);
                var envelope = new TreePage { Nodes = page, TotalCount = totalCount, NextSkip = nextSkip };
                return new WorkerResponse
                {
                    Success = true,
                    Payload = JsonSerializer.Serialize(envelope, JsonOptions)
                };
            }

            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(tree, JsonOptions)
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    /// <summary>
    /// Bounded browse_project_tree traversal (depth/startPath/cursor). The walk's raw composition
    /// order is not guaranteed stable across calls, so the view is name-sorted FIRST — cursor
    /// positions are only meaningful when every page sees the same order. The view is then pruned
    /// to depth/startPath and paged (cap defaults to <see cref="TreeCursorPaging.DefaultMaxNodes"/>)
    /// with an opaque continuation cursor. Response: { nodes, nodeCount, truncated, nextCursor }.
    /// </summary>
    private static WorkerResponse BoundedBrowse(List<ProjectTreeNode> tree, WorkerRequest request)
    {
        if (request.Depth is < 1)
        {
            return Failure("depth must be 1 or greater (the start level counts as 1).");
        }

        TreeCursorState? cursor = null;
        if (!string.IsNullOrEmpty(request.Cursor))
        {
            try
            {
                cursor = TreeCursorPaging.DecodeCursor(request.Cursor!);
            }
            catch (TreeCursorException ex)
            {
                return Failure(ex.Message);
            }

            if (!TreeCursorPaging.CursorMatchesRequest(cursor, request.Depth, request.StartPath))
            {
                return Failure("The cursor was issued for a different browse query (depth/startPath changed). Restart paging from the first page (no cursor).");
            }
        }

        var view = TreeCursorPaging.SortByName(tree);

        // Narrow to the start node FIRST, then prune: depth counts from the start level (1),
        // so a folder startPath descends into that folder's subtree. The old prune-first order
        // cut a deep start node away before the search ever reached it (a folder startPath
        // answered "not found" or a husk).
        if (!string.IsNullOrEmpty(request.StartPath))
        {
            if (!TreeCursorPaging.TryFindStartNode(view, request.StartPath!, out var startNode, out var rootNames))
            {
                return Failure(
                    $"startPath '{request.StartPath}' was not found in the project tree. Valid top-level paths: {string.Join(", ", rootNames)}");
            }

            view = new List<ProjectTreeNode> { startNode! };
        }

        if (request.Depth.HasValue)
        {
            view = TreeCursorPaging.PruneToDepth(view, request.Depth.Value);
        }

        var flat = TreePagination.Flatten(view);
        TreeCursorPage page;
        try
        {
            page = TreeCursorPaging.TakePage(flat, request.MaxNodes, cursor, request.Depth, request.StartPath);
        }
        catch (TreeCursorException ex)
        {
            return Failure(ex.Message);
        }

        Console.Error.WriteLine(
            $"[BROWSE] Bounded page: {page.Nodes.Count}/{page.NodeCount} node(s), truncated={page.Truncated}.");
        return new WorkerResponse
        {
            Success = true,
            Payload = JsonSerializer.Serialize(page, JsonOptions)
        };
    }

    private static WorkerResponse ListPlcs(WorkerRequest request)
    {
        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);
            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var plcs = PlcInventoryReader.ReadAll(session.Project);
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(plcs, JsonOptions),
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse ListBlocks(WorkerRequest request)
    {
        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);
            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var blocks = BlockListReader.Read(session.Project, request.PlcName);
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(blocks, JsonOptions),
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse ListPlcTypes(WorkerRequest request)
    {
        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);
            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var types = PlcTypeListReader.Read(session.Project, request.PlcName);
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(types, JsonOptions),
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse FindTags(WorkerRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Query))
        {
            return Failure("Query (tag name pattern) is required.");
        }

        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);
            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var matches = TagSearchReader.Search(session.Project, request.PlcName, request.Query!);
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(matches, JsonOptions),
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse DeleteBlock(WorkerRequest request)
    {
        if (string.IsNullOrEmpty(request.BlockPath))
        {
            return Failure("BlockPath is required.");
        }

        if (!request.Confirm)
        {
            return Failure("Operation not confirmed. Set confirm=true to proceed with the block deletion.");
        }

        try
        {
            using var session = new WorkerTiaPortalSession(request.AllowTiaConfirmations, request.TiaVersion);
            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var result = BlockDeleter.Delete(session.Project, request.BlockPath!);
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(result, JsonOptions),
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse SearchCode(WorkerRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Query))
        {
            return Failure("Query (search pattern) is required.");
        }

        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);
            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var result = CodeSearcher.Search(
                session.Project, request.ProjectPath, request.PlcName, request.Query!, request.IgnoreCase, request.ContextLines);
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(result, JsonOptions),
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse TagUsage(WorkerRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Query))
        {
            return Failure("Query (tag name) is required.");
        }

        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);
            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var result = CodeSearcher.TagUsage(session.Project, request.ProjectPath, request.PlcName, request.Query!);
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(result, JsonOptions),
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse KnowHowUnlock(WorkerRequest request)
    {
        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);
            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            // Resolve the password: explicit arg -> cached for this project -> env var.
            var password = KnowHowPasswordStore.Resolve(request.Password, request.ProjectPath);
            if (string.IsNullOrEmpty(password))
            {
                // No password available anywhere: signal the caller (AI) to ask the user.
                var need = new KnowHowUnlockResultInfo
                {
                    PasswordRequired = true,
                    Message = "Know-how password required. Ask the user for this project's know-how password and call knowhow_unlock with it; it will then be cached and never asked again.",
                };
                return new WorkerResponse { Success = true, Payload = JsonSerializer.Serialize(need, JsonOptions) };
            }

            var result = KnowHowUnlocker.Unlock(session.Project, request.PlcName, password!);

            // Cache the password for this project unless it was clearly wrong.
            if (!result.PasswordLikelyIncorrect)
            {
                KnowHowPasswordStore.Set(request.ProjectPath, password!);
                result.PasswordCached = true;
            }

            return new WorkerResponse { Success = true, Payload = JsonSerializer.Serialize(result, JsonOptions) };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse HmiTagTrace(WorkerRequest request)
    {
        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);
            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var trace = HmiTagTracer.Trace(
                session.Project, request.ProjectPath, request.DeviceName, request.ScreenName, request.PlcName);
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(trace, JsonOptions),
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse ReadHardwareConfig(WorkerRequest request)
    {
        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);

            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            // I/O-details extension (additive): without the flags the payload is byte-identical
            // to the legacy read. includeTagMatches implies includeIoDetails and resolves the
            // tag index up front (unique PLC selection; notes explain any skipped matching).
            var notes = new List<string>();
            IoTagIndex? tagIndex = null;
            string? tagMatchSource = null;
            if (request.IncludeTagMatches)
            {
                tagIndex = IoTagIndexResolver.Resolve(session.Project, request.PlcName, notes, out tagMatchSource);
            }

            var ioState = request.IncludeIoDetails || request.IncludeTagMatches
                ? new IoReadState(tagIndex, notes, new IoDetailBudget())
                : null;

            var config = HardwareConfigReader.Read(session.Project, ioState);
            if (ioState is not null)
            {
                config.IoTagMatchSource = tagMatchSource;

                if (ioState.Budget.Truncated)
                {
                    config.IoDetailsTruncated = true;
                    notes.Add("ioDetails covered only the first devices (entry budget); call read_hardware_config again with plcName set to read one device's I/O in full.");
                }

                if (notes.Count > 0)
                {
                    config.IoNotes = notes;
                }
            }

            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(config, JsonOptions)
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

#if !LEGACY_TIA_V16
    private static WorkerResponse SearchEquipmentCatalog(WorkerRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Query))
        {
            return Failure("Query is required.");
        }

        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);

            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.TiaPortal is null)
            {
                return Failure("No TIA Portal session is connected. Please start TIA Portal and try again.");
            }

            var entries = EquipmentCatalogSearcher.Search(session.TiaPortal, request.Query!);
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(entries, JsonOptions)
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse AddNetworkDevice(WorkerRequest request)
    {
        if (!CatalogTypeIdentifier.IsCreatable(request.TypeIdentifier))
        {
            return Failure(CatalogTypeIdentifier.BuildValidationMessage(request.TypeIdentifier));
        }

        if (string.IsNullOrWhiteSpace(request.DeviceName))
        {
            return Failure("DeviceName is required.");
        }

        if (!request.Confirm)
        {
            return Failure("Operation not confirmed. Set confirm=true to proceed with adding a network device.");
        }

        try
        {
            using var session = new WorkerTiaPortalSession(allowTiaConfirmations: true, tiaVersion: request.TiaVersion);

            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var result = NetworkDeviceCreator.Create(
                session.Project,
                request.TypeIdentifier!,
                request.DeviceName!,
                string.IsNullOrWhiteSpace(request.DeviceItemName) ? request.DeviceName! : request.DeviceItemName!);

            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(result, JsonOptions)
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse ConfigureNetworkDevice(WorkerRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.DeviceName))
        {
            return Failure("DeviceName is required.");
        }

        if (!request.Confirm)
        {
            return Failure("Operation not confirmed. Set confirm=true to proceed with configuring a network device.");
        }

        try
        {
            using var session = new WorkerTiaPortalSession(allowTiaConfirmations: true, tiaVersion: request.TiaVersion);

            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var result = NetworkDeviceConfigurator.Configure(
                session.Project,
                request.DeviceName!,
                request.IpAddress,
                request.SubnetMask,
                request.PnDeviceName,
                request.SubnetName,
                request.IoSystemName);

            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(result, JsonOptions)
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse ReadCrossReferences(WorkerRequest request)
    {
        if (!CrossReferenceFilterNames.TryNormalize(
                request.CrossReferenceFilter,
                out var filter,
                out var filterError))
        {
            return Failure(filterError ?? "Invalid cross-reference filter.");
        }

        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);

            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            if (!CrossReferenceArgs.TryValidateMaxSources(request.MaxSources, out var maxSourcesError))
            {
                return Failure(maxSourcesError!);
            }

            var report = CrossReferenceReader.Read(session.Project, request.PlcName, filter, XrefScope.All, request.MaxSources);
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(report, JsonOptions)
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    // Authoritative read/write locations for ONE tag, from the compiled cross-reference
    // (pierces know-how protection). Concise alternative to read_cross_references' full dump.
    private static WorkerResponse TagXref(WorkerRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Query))
        {
            return Failure("Query (tag name) is required.");
        }

        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);
            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var report = CrossReferenceReader.Read(
                session.Project, request.PlcName, CrossReferenceFilterNames.ObjectsWithReferences, XrefScope.Tags);
            var result = XrefWalker.BuildTagXref(report, request.Query!, request.LogicalAddress);
            return new WorkerResponse { Success = true, Payload = JsonSerializer.Serialize(result, JsonOptions) };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
    }

    // Callers + callees of ONE block, from the compiled cross-reference.
    private static WorkerResponse CallGraph(WorkerRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Query))
        {
            return Failure("Query (block name) is required.");
        }

        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);
            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var report = CrossReferenceReader.Read(
                session.Project, request.PlcName, CrossReferenceFilterNames.ObjectsWithReferences, XrefScope.Blocks);
            var result = XrefWalker.BuildCallGraph(report, request.Query!);
            return new WorkerResponse { Success = true, Payload = JsonSerializer.Serialize(result, JsonOptions) };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
    }
#endif

    private static WorkerResponse GetBlockContent(WorkerRequest request)
    {
        if (string.IsNullOrEmpty(request.BlockPath))
            return Failure("BlockPath is required.");

        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);

            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            try
            {
                // DIAGNOSTIC raw mode: return the un-reconstructed tokenized export XML so we can
                // see exactly why BlockSourceReconstructor drops content (e.g. a parameterized STL
                // CALL losing its parameter pins). Bypasses the re-read cache entirely — no skip-note,
                // no cache write — so it's a pure, side-effect-free diagnostic path.
                if (request.Raw)
                {
                    string rawXml = BlockExporter.Export(session.Project, request.BlockPath!, request.ProjectPath, raw: true);
                    return new WorkerResponse { Success = true, Payload = rawXml };
                }

                // DIAGNOSTIC source mode: TIA Portal's own extern-source text ("generate externals" — the text
                // TIA itself renders in the editor), for the accuracy comparison of the reconstruction. The
                // same consistency heal as a normal read (TIA refuses to generate externals for an
                // inconsistent block); bypasses the re-read cache, like raw.
                if (request.Source)
                {
                    string text = BlockExporter.Export(session.Project, request.BlockPath!, request.ProjectPath, source: true);
                    return new WorkerResponse { Success = true, Payload = text };
                }

                // autoHeal: a GUI-edited block is UDT-inconsistent and refuses to export —
                // compile JUST this block first (disclosed in-band) instead of bouncing the
                // read back to the user for a manual compile. read_batch rides this same path.
                string yaml = BlockExporter.Export(session.Project, request.BlockPath!, request.ProjectPath, autoHeal: true);

                // Avoid re-injecting a block's full source when the same (unchanged)
                // block was already read this session — repeat reads (8x for one block
                // observed) bloated the context and pushed the model past its quality
                // cliff. First read / changed block → full source; repeat unchanged →
                // short note. Edits are detected via the content hash (no invalidation
                // needed). The worker is a singleton, so the cache persists across calls.
                var hash = ShownBlocksCache.ContentHash(yaml);
                bool alreadyShown = ShownBlocksCache.WasAlreadyShown(request.BlockPath!, hash);
                // forceRefresh (write-tool previews/validations) bypasses the note: those
                // callers need the REAL current content for an accurate diff + safety hash.
                string payload = BlockRereadResponse.Respond(request.BlockPath!, yaml, alreadyShown, request.ForceRefresh);
                // Only record a chat read when we actually returned the full source. A
                // forceRefresh read must not flip the cache, or it would suppress the next
                // real get_block_content chat read.
                if (!alreadyShown && !request.ForceRefresh)
                {
                    ShownBlocksCache.Remember(request.BlockPath!, hash);
                }

                return new WorkerResponse { Success = true, Payload = payload };
            }
            catch (EngineeringException ex) when (IsKnowHowProtected(ex))
            {
                // The block's CODE is know-how-protected and cannot be exported.
                // The interface (parameter names/types) is usually still readable —
                // return that as a fallback so the caller gets partial info instead
                // of a bare error.
                var name = TryGetBlockName(request.BlockPath);
                try
                {
                    var iface = BlockInterfaceReader.Read(session.Project, request.BlockPath!);
                    var payload = JsonSerializer.Serialize(iface, JsonOptions);
                    return new WorkerResponse
                    {
                        Success = true,
                        Payload =
                            $"--- Block '{iface.BlockName}' is KNOW-HOW-PROTECTED: code body cannot be exported. ---\n" +
                            $"Returning the interface (parameter names/types) only. " +
                            $"To read the code, the block must be unlocked in TIA Portal with its password.\n\n" +
                            payload,
                    };
                }
                catch
                {
                    // Interface export also blocked — return an actionable error.
                    return Failure(
                        $"Block '{name}' is know-how-protected and cannot be read. " +
                        "The protection must be removed in TIA Portal (requires the know-how password) " +
                        "before its code can be exported.");
                }
            }
        }
        catch (EngineeringException ex) when (UdtInconsistencyHint.IsUdtInconsistency(ex.Message))
        {
            // UDT-inconsistent blocks cannot be exported until the PLC is compiled again —
            // point the agent at compile_check (read paths never auto-compile: compile mutates).
            return Failure(UdtInconsistencyHint.Append(
                $"TIA Portal operation failed: {ex.Message}",
                ResolveBlockPlcHint(request),
                AssemblyResolver.DetectedVersion?.MajorVersion));
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static bool IsKnowHowProtected(EngineeringException ex)
    {
        var msg = ex.Message ?? string.Empty;
        return msg.IndexOf("know-how-protected", StringComparison.OrdinalIgnoreCase) >= 0
            || msg.IndexOf("know how protected", StringComparison.OrdinalIgnoreCase) >= 0
            || msg.IndexOf("knowhow", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string TryGetBlockName(string? blockPath)
    {
        if (string.IsNullOrWhiteSpace(blockPath))
        {
            return "block";
        }

        var parts = blockPath.Split('/');
        return parts[parts.Length - 1];
    }

    /// <summary>Best-known PLC qualifier for block-read recovery hints: the PLC prefix of the
    /// block path, else the request's plcName. Parse failures degrade to the request value.</summary>
    private static string? ResolveBlockPlcHint(WorkerRequest request)
    {
        try
        {
            return BlockAddress.Parse(request.BlockPath!).PlcName ?? request.PlcName;
        }
        catch
        {
            return request.PlcName;
        }
    }

    // Bulk companion to list_blocks + get_block_content: returns roster AND reconstructed
    // source for EVERY block of one PLC in a single round-trip (host-side compare uses this
    // to fetch a whole PLC's source without N per-block calls). Resolution + enumeration
    // mirror ListBlocks (BlockListReader.Read); reconstruction mirrors GetBlockContent
    // (BlockExporter.Export). A single unreadable block (know-how protected, missing,
    // export error) degrades to source="" and the call continues — same philosophy as
    // GetBlockContent's protected-block fallback. Intentionally bypasses ShownBlocksCache
    // (the re-read skip-note cache): callers need the FULL current source for comparison.
    // Not registered as cacheable (heavy, source-bound payload) or mutating (pure read).
    private static WorkerResponse ExtractPlcBlocks(WorkerRequest request)
    {
        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);

            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var roster = BlockListReader.Read(session.Project, request.PlcName);

            // NO auto-heal in bulk extraction — measured live on this project class:
            // a whole-software compile exceeds 5 minutes, and a batch of block-scoped
            // compiles blows every sane budget, so healing made extraction time out instead
            // of returning results. The extraction stays fast; stale blocks export empty and
            // carry IsConsistent=false, which the analysis names. Single-block
            // reads (get_block_content / read_batch) keep their per-block auto-heal, which
            // IS fast; compile via compile_check or in TIA, then re-compare.
            var staleCount = roster.Count(r => r.IsStale);
            if (staleCount > 0)
            {
                Console.Error.WriteLine($"[EXTRACT_PLC_BLOCKS] {staleCount}/{roster.Count} stale blocks (uncompiled edits) will compare as 'not readable'");
            }

            var blocks = new List<ExtractedBlockInfo>(roster.Count);
            // Opt-in progress: when the caller set request.Progress, emit throttled interim lines
            // ("block 47/162: name") on stdout BEFORE the one response line; the client dispatches
            // them and keeps waiting. Without the flag nothing is written — old clients are safe.
            var progress = request.Progress
                ? new WorkerProgressThrottle(everyN: 10, minInterval: TimeSpan.FromMilliseconds(500))
                : null;
            var done = 0;
            foreach (var entry in roster)
            {
                done++;
                if (progress is not null && progress.ShouldEmit(done))
                {
                    Console.Out.WriteLine(WorkerProgressWire.Line(done, roster.Count, "block " + done + "/" + roster.Count + ": " + entry.Name));
                    Console.Out.Flush();
                }
                string source = string.Empty;
                string xml = string.Empty;
                try
                {
                    // autoHeal:false — see the stale-count note above: healing in bulk made
                    // extraction time out on real projects; stale blocks export empty and the
                    // analysis names them. The roster flags disclose staleness per block.
                    // One export per block: the raw XML (which the analysis layer parses for
                    // interfaces, calls and tag accesses), and the readable source made from it.
                    xml = BlockExporter.Export(session.Project, entry.Path, request.ProjectPath, raw: true, autoHeal: false);
                    source = BlockSourceReconstructor.Reconstruct(xml, entry.ProgrammingLanguage);
                }
                catch (Exception ex)
                {
                    // Per-block degradation: keep the roster entry with empty source so the
                    // caller still sees the block exists. Continues to the next block.
                    Console.Error.WriteLine($"[EXTRACT_PLC_BLOCKS] Failed to export '{entry.Path}': {ex.Message}");
                }

                blocks.Add(new ExtractedBlockInfo
                {
                    Name = entry.Name,
                    Type = entry.BlockType,
                    Number = entry.Number,
                    Language = entry.ProgrammingLanguage,
                    Source = source,
                    Xml = xml,
                    IsConsistent = entry.IsConsistent,
                    IsKnowHowProtected = entry.IsKnowHowProtected,
                });
            }

            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(blocks, JsonOptions),
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    // Serialization DTO for extract_plc_blocks: name/type/language/source per block plus the
    // roster's blind-spot flags. Local to the worker (the host deserializes the JSON shape).
    private sealed class ExtractedBlockInfo
    {
        public string Name { get; set; } = "";
        public string Type { get; set; } = "";
        public int Number { get; set; }
        public string Language { get; set; } = "";
        public string Source { get; set; } = "";

        /// <summary>The Openness XML export the source was made from; empty when the block could not be exported.</summary>
        public string Xml { get; set; } = "";

        /// <summary>Blind-spot flags from the roster: an empty Source + IsConsistent=false
        /// means "UDT-inconsistent (not compiled)", not "block vanished".</summary>
        public bool IsConsistent { get; set; } = true;

        public bool IsKnowHowProtected { get; set; }

        /// <summary>Why the block could not be read (empty when it read fine); mirrored on the
        /// host's LiveBlockInfo/BlockResult so a detail query explains the empty code.</summary>
        public string ReadIssue { get; set; } = "";
    }

    private static WorkerResponse UpdateBlockLogic(WorkerRequest request)
    {
        if (string.IsNullOrEmpty(request.BlockPath))
        {
            return Failure("BlockPath is required.");
        }

        if (string.IsNullOrEmpty(request.YamlContent))
        {
            return Failure("YamlContent is required.");
        }

        try
        {
            using var session = new WorkerTiaPortalSession(request.AllowTiaConfirmations, request.TiaVersion);

            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            string result = BlockImporter.Import(session.Project, request.BlockPath!, request.YamlContent!);
            // Compile-as-postcondition: never leave the written block in the UDT-inconsistent
            // state that would block every subsequent read; report compile errors loudly
            // (advisory — the import is not transactional and stands either way).
            result += "\n\n" + CompilePostcondition.VerifyBlock(session.Project, request.BlockPath!);
            // The write changed the block behind the read cache: the next read must return the full
            // source again, never an "[unchanged]" note about content that was never shown.
            ShownBlocksCache.Forget(request.BlockPath!);
            return new WorkerResponse { Success = true, Payload = result };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    /// <summary>
    /// duplicate_block: copies a block via export -> rewrite name -> import (the route that
    /// works on every TIA flavor and across PLCs). The target name must not exist yet
    /// (conflicts refuse; update_block_logic is the update path). A requested number is written
    /// into the XML as a wish and the result discloses the ACTUAL number TIA assigned.
    /// Know-how-protected sources refuse. On V21 a same-PLC duplicate is not supported yet
    /// (its export is SIMATIC SD; only the cross-PLC same-name copy is supported there).
    /// </summary>
    private static WorkerResponse DuplicateBlock(WorkerRequest request)
    {
        if (string.IsNullOrEmpty(request.BlockPath))
        {
            return Failure("BlockPath (the source block path) is required.");
        }

        if (string.IsNullOrEmpty(request.NewName))
        {
            return Failure("NewName (the copy's name) is required.");
        }

        try
        {
            using var session = new WorkerTiaPortalSession(request.AllowTiaConfirmations, request.TiaVersion);

            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var sourceAddress = BlockAddress.Parse(request.BlockPath!);
            var source = BlockTargetResolver.ResolveForExport(session.Project, sourceAddress);
            if (source.Block is null)
            {
                return Failure("Source block '" + request.BlockPath + "' was not found.");
            }

            if (source.Block.IsKnowHowProtected)
            {
                return Failure("Source block '" + source.Block.Name + "' is know-how protected; its contents cannot be read or copied.");
            }

            var sourcePlc = PlcSoftwareFinder.ResolveUnique(session.Project, sourceAddress.PlcName).Plc;
            var samePlc = string.IsNullOrEmpty(request.TargetBlockPath)
                || BlockAddress.Parse(request.TargetBlockPath).PlcName is null
                || string.Equals(BlockAddress.Parse(request.TargetBlockPath).PlcName, sourcePlc.Name, StringComparison.OrdinalIgnoreCase);

#if !LEGACY_TIA
            var targetAddress = BlockAddress.Parse(string.IsNullOrEmpty(request.TargetBlockPath)
                ? sourcePlc.Name + "/Blocks/" + request.NewName
                : request.TargetBlockPath);
            var targetPlcName = targetAddress.PlcName ?? sourcePlc.Name;
            if (string.Equals(targetPlcName, sourcePlc.Name, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(request.NewName, source.Block.Name, StringComparison.Ordinal))
            {
                return Failure("Duplicating within one PLC on TIA Portal V21 is not supported yet " +
                    "(V21 exports SIMATIC SD, whose declared name this route cannot rewrite yet). " +
                    "Duplicate cross-PLC under the same name, or run this on V16-V20.");
            }
#endif

            // Export the source as XML and rewrite the declared name (and the requested number,
            // which TIA treats as a wish and may replace with the next free one).
            var xml = BlockExporter.Export(session.Project, request.BlockPath!, request.ProjectPath, raw: true);
            var rewritten = RewriteDeclaredIdentity(xml, request.NewName!, request.NewNumber);
            if (rewritten is null)
            {
                return Failure("The export of '" + request.BlockPath + "' does not declare a name/number this route can rewrite " +
                    "(V21 SIMATIC SD exports are text, not XML). On V21 duplicate cross-PLC under the same name only.");
            }

            var targetPath = request.TargetBlockPath;
            if (string.IsNullOrEmpty(targetPath))
            {
                targetPath = sourcePlc.Name + "/Blocks/" + request.NewName;
            }

            var importResult = BlockImporter.Import(session.Project, targetPath, rewritten);
            ShownBlocksCache.Forget(request.NewName!);
            ShownBlocksCache.Forget(request.BlockPath!);
            return new WorkerResponse { Success = true, Payload = "Duplicated '" + source.Block.Name + "' as '" + request.NewName + "'. " + importResult };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    /// <summary>Rewrites the declared <Name> (and optionally <Number>) of a SimaticML block
    /// export. Null when the export is not rewriteable XML (V21 SIMATIC SD).</summary>
    private static string? RewriteDeclaredIdentity(string xml, string newName, int? newNumber)
    {
        try
        {
            var document = System.Xml.Linq.XDocument.Parse(xml);
            var blockElement = document.Root?.Elements()
                .FirstOrDefault(e => e.Name.LocalName.StartsWith("SW.Blocks.", StringComparison.Ordinal));
            if (blockElement is null)
            {
                return null;
            }
            var attributes = blockElement.Elements().FirstOrDefault(e => e.Name.LocalName == "AttributeList");
            var nameElement = attributes?.Elements().FirstOrDefault(e => e.Name.LocalName == "Name");
            if (nameElement is null)
            {
                return null;
            }
            nameElement.Value = newName;
            if (newNumber is int number)
            {
                var numberElement = attributes!.Elements().FirstOrDefault(e => e.Name.LocalName == "Number");
                if (numberElement is not null)
                {
                    numberElement.Value = number.ToString();
                }
            }
            return document.ToString();
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }

    private static WorkerResponse ListTagTables(WorkerRequest request)
    {
        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);

            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var tables = TagTableReader.ReadAll(session.Project, request.PlcName);
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(tables, JsonOptions)
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse CompileCheck(WorkerRequest request)
    {
        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);

            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var report = CompileChecker.Compile(session.Project, request.PlcName, request.BlockPath);
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(report, JsonOptions)
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse CreateTagTable(WorkerRequest request)
    {
        return TagMutation(request, project =>
            TagMutationService.CreateTagTable(project, request.PlcName, request.TableName!, request.FolderPath));
    }

    private static WorkerResponse DeleteTagTable(WorkerRequest request)
    {
        return TagMutation(request, project =>
            TagMutationService.DeleteTagTable(project, request.PlcName, request.TableName!, request.FolderPath));
    }

    private static WorkerResponse CreateTag(WorkerRequest request)
    {
        return TagMutation(request, project =>
            TagMutationService.CreateTag(
                project,
                request.PlcName,
                request.TableName!,
                request.FolderPath,
                request.Name!,
                request.DataType!,
                request.LogicalAddress));
    }

    private static WorkerResponse UpdateTag(WorkerRequest request)
    {
        return TagMutation(request, project =>
            TagMutationService.UpdateTag(
                project,
                request.PlcName,
                request.TableName!,
                request.FolderPath,
                request.Name!,
                request.NewName,
                request.DataType,
                request.LogicalAddress,
                request.ExternalAccessible,
                request.ExternalVisible,
                request.ExternalWritable,
                request.IsSafety));
    }

    private static WorkerResponse DeleteTag(WorkerRequest request)
    {
        return TagMutation(request, project =>
            TagMutationService.DeleteTag(
                project,
                request.PlcName,
                request.TableName!,
                request.FolderPath,
                request.Name!));
    }

    private static WorkerResponse CreateUserConstant(WorkerRequest request)
    {
        return TagMutation(request, project =>
            TagMutationService.CreateUserConstant(
                project,
                request.PlcName,
                request.TableName!,
                request.FolderPath,
                request.Name!,
                request.DataType!,
                request.Value!));
    }

    private static WorkerResponse UpdateUserConstant(WorkerRequest request)
    {
        return TagMutation(request, project =>
            TagMutationService.UpdateUserConstant(
                project,
                request.PlcName,
                request.TableName!,
                request.FolderPath,
                request.Name!,
                request.DataType,
                request.Value));
    }

    private static WorkerResponse DeleteUserConstant(WorkerRequest request)
    {
        return TagMutation(request, project =>
            TagMutationService.DeleteUserConstant(
                project,
                request.PlcName,
                request.TableName!,
                request.FolderPath,
                request.Name!));
    }

    private static WorkerResponse TagMutation(WorkerRequest request, Func<Project, TagMutationResultInfo> mutate)
    {
        if (!request.Confirm)
        {
            return Failure("Operation not confirmed. Set confirm=true to proceed with the tag operation.");
        }

        try
        {
            using var session = new WorkerTiaPortalSession(request.AllowTiaConfirmations, request.TiaVersion);

            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var result = mutate(session.Project);
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(result, JsonOptions)
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse GetProjectStatus(WorkerRequest request)
    {
        return ProjectLifecycle(request, session =>
        {
            var status = ProjectLifecycleService.GetStatus(session, request.ProjectPath);
            return new ProjectLifecycleResultInfo
            {
                Operation = "get_project_status",
                ProjectPath = status.Path,
                Project = status
            };
        }, requiresConfirm: false);
    }

    private static WorkerResponse OpenProject(WorkerRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.ProjectPath))
        {
            return Failure("ProjectPath is required.");
        }

        // A ".apNN" project file names its version: without an explicit tiaVersion the newest
        // installed worker used to answer and bind the WRONG open project (a .ap18 request landed
        // on the V21 host and bound the V21 project). The extension is the version when the caller
        // names none.
        request.TiaVersion ??= VersionFromProjectFile(request.ProjectPath!);
        return ProjectLifecycle(
            request,
            session => ProjectLifecycleService.OpenProject(session, request.ProjectPath!),
            requiresConfirm: true);
    }

    /// <summary>The TIA Portal major version from a project file name: the two digits after
    /// ".ap" in ".ap16", ".ap18", ".ap21". Null when the name carries no such extension.</summary>
    private static int? VersionFromProjectFile(string projectPath)
    {
        var name = Path.GetFileName(projectPath.TrimEnd());
        var index = name.LastIndexOf(".ap", StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return null;
        }

        var digits = name.Substring(index + 3);
        if (digits.Length != 2 || !int.TryParse(digits, out var version) || version < 13)
        {
            return null;
        }

        return version;
    }

    private static WorkerResponse CreateProject(WorkerRequest request)
    {
        return ProjectLifecycle(
            request,
            session => ProjectLifecycleService.CreateProject(
                session,
                request.ProjectDirectory!,
                request.ProjectName!,
                request.Author,
                request.Comment),
            requiresConfirm: true);
    }

    private static WorkerResponse SaveProject(WorkerRequest request)
    {
        return ProjectLifecycle(
            request,
            session => ProjectLifecycleService.SaveProject(session, request.ProjectPath),
            requiresConfirm: true);
    }

    private static WorkerResponse SaveProjectAs(WorkerRequest request)
    {
        return ProjectLifecycle(
            request,
            session => ProjectLifecycleService.SaveProjectAs(
                session,
                request.ProjectPath,
                request.TargetDirectory!,
                request.TargetName!,
                request.Rebind),
            requiresConfirm: true);
    }

    private static WorkerResponse ArchiveProject(WorkerRequest request)
    {
        // Closed-project headless archive: a scoped WithoutUserInterface instance opens the .apNN
        // only when NO running instance holds it (a .apNN open elsewhere cannot be opened twice).
        if (request.AllowClosedProject && !string.IsNullOrWhiteSpace(request.ProjectPath))
        {
            if (!request.Confirm)
            {
                return Failure("Operation not confirmed. Set confirm=true to proceed with the project operation.");
            }
            try
            {
                var holder = ProjectLifecycleGuards.FindOpenInstance(
                    TiaPortal.GetProcesses().Select(p => (string?)p.ProjectPath?.FullName).ToList(),
                    request.ProjectPath!);
                if (holder is not null)
                {
                    return Failure($"'{request.ProjectPath}' is open in a running TIA Portal instance. " +
                                   "Archive it through the attached session (drop allowClosedProject), or close the instance first.");
                }
                var closed = ProjectLifecycleExtended.ArchiveClosedProject(
                    request.ProjectPath!,
                    request.ArchiveDirectory!,
                    request.ArchiveName!,
                    request.ArchiveMode ?? ArchiveModeNames.Compressed);
                return new WorkerResponse { Success = true, Payload = JsonSerializer.Serialize(closed, JsonOptions) };
            }
            catch (Exception ex)
            {
                return Failure(LifecycleErrorMessage(ex));
            }
        }

        return ProjectLifecycle(
            request,
            session => ProjectLifecycleService.ArchiveProject(
                session,
                request.ProjectPath,
                request.ArchiveDirectory!,
                request.ArchiveName!,
                request.ArchiveMode ?? ArchiveModeNames.Compressed,
                request.SaveBeforeArchive),
            requiresConfirm: true);
    }

    /// <summary>retrieve_project: a scoped headless instance retrieves the .zapNN into a folder,
    /// closes the project and disposes. Machine-wide exclusivity (WriteGate) keeps it out of
    /// concurrent operations.</summary>
    private static WorkerResponse RetrieveProject(WorkerRequest request)
    {
        if (!request.Confirm)
        {
            return Failure("Operation not confirmed. Set confirm=true to proceed with retrieving an archive.");
        }
        try
        {
            var result = ProjectLifecycleExtended.RetrieveProject(request.RetrieveZapPath!, request.RetrieveDirectory!);
            return new WorkerResponse { Success = true, Payload = JsonSerializer.Serialize(result, JsonOptions) };
        }
        catch (Exception ex)
        {
            return Failure(LifecycleErrorMessage(ex));
        }
    }

    /// <summary>list_global_library: read-only type listing of a .alNN; opens in the attached
    /// session when the request names an open project, otherwise in a scoped headless instance.</summary>
    private static WorkerResponse ListGlobalLibrary(WorkerRequest request)
    {
        try
        {
            WorkerTiaPortalSession? attached = null;
            var useAttached = !string.IsNullOrWhiteSpace(request.ProjectPath) && TiaPortal.GetProcesses().Any();
            if (useAttached)
            {
                attached = new WorkerTiaPortalSession(request.AllowTiaConfirmations, request.TiaVersion);
                attached.EnsureConnected();
                if (!string.IsNullOrEmpty(request.ProjectPath))
                {
                    attached.OpenProject(request.ProjectPath!);
                }
            }
            try
            {
                var payload = ProjectLifecycleExtended.ListGlobalLibrary(attached, request.LibraryPath!);
                return new WorkerResponse { Success = true, Payload = payload };
            }
            finally
            {
                attached?.Dispose();
            }
        }
        catch (Exception ex)
        {
            return Failure(LifecycleErrorMessage(ex));
        }
    }

    /// <summary>Honest lifecycle error text: known TIA failure classes name their cause and fix.</summary>
    private static string LifecycleErrorMessage(Exception ex)
    {
        if (ex.Message.Contains("MissingProducts", StringComparison.OrdinalIgnoreCase))
        {
            return "The archive needs optional TIA Portal products this machine does not have installed. " +
                   "Retrieve it on a machine with those products, or install them and try again.";
        }
        if (ex is EngineeringException)
        {
            return $"TIA Portal operation failed: {ex.Message}";
        }
        return ex.Message;
    }

    private static WorkerResponse CloseProject(WorkerRequest request)
    {
        return ProjectLifecycle(
            request,
            session => ProjectLifecycleService.CloseProject(session, request.ProjectPath, request.SaveBeforeClose),
            requiresConfirm: true);
    }

    private static WorkerResponse ProjectLifecycle(
        WorkerRequest request,
        Func<WorkerTiaPortalSession, ProjectLifecycleResultInfo> operation,
        bool requiresConfirm)
    {
        if (requiresConfirm && !request.Confirm)
        {
            return Failure("Operation not confirmed. Set confirm=true to proceed with the project operation.");
        }

        try
        {
            using var session = new WorkerTiaPortalSession(request.AllowTiaConfirmations, request.TiaVersion);
            var result = operation(session);
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(result, JsonOptions)
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse ReadBlockInterface(WorkerRequest request)
    {
        if (string.IsNullOrEmpty(request.BlockPath))
            return Failure("BlockPath is required.");

        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);

            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            // autoHeal: compile a UDT-inconsistent block first so its interface can be
            // exported at all (the note rides in DiagnosticMessage).
            var info = BlockInterfaceReader.Read(session.Project, request.BlockPath!, autoHeal: true);
            if ((info.Sections is null || info.Sections.Count == 0) && info.DiagnosticMessage is null)
            {
                info.DiagnosticMessage = BlockInterfaceNotes.EmptySectionsNote(
                    request.BlockPath ?? "", info.BlockType ?? "unknown block type");
            }
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(info, JsonOptions)
            };
        }
        catch (EngineeringException ex) when (UdtInconsistencyHint.IsUdtInconsistency(ex.Message))
        {
            // UDT-inconsistent blocks cannot be exported until the PLC is compiled again —
            // point the agent at compile_check (read paths never auto-compile: compile mutates).
            return Failure(UdtInconsistencyHint.Append(
                $"TIA Portal operation failed: {ex.Message}",
                ResolveBlockPlcHint(request),
                AssemblyResolver.DetectedVersion?.MajorVersion));
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.Xml.XmlException ex)
        {
            return Failure($"XML parsing error: {ex.Message}. The block may use an unsupported format or contain corrupted export data.");
        }
    }

    private static WorkerResponse ExportPlcType(WorkerRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.TypeName))
            return Failure("TypeName is required.");

        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);

            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            string xml = PlcTypeExporter.Export(session.Project, request.TypeName!, request.PlcName, request.FolderPath);
            return new WorkerResponse { Success = true, Payload = xml };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse ExportTagTableXml(WorkerRequest request)
    {
        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);

            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            string xml = TagTableExporter.Export(session.Project, request.TableName, request.PlcName, request.FolderPath);
            return new WorkerResponse { Success = true, Payload = xml };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse ExportTagTableJson(WorkerRequest request)
    {
        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);

            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            // Structured (compact JSON) variant of export_tag_table_xml: same data
            // (name/address/dataType/comment), no raw XML. folderPath/tableName narrow the set
            // (TagTableReader.ReadAll reads every table under the PLC; filter afterward).
            var tables = TagTableReader.ReadAll(session.Project, request.PlcName);
            tables = TagTableFilter.ByFolder(tables, request.FolderPath);
            tables = TagTableFilter.ByName(tables, request.TableName);
            return new WorkerResponse { Success = true, Payload = JsonSerializer.Serialize(tables, JsonOptions) };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse ListConnections(WorkerRequest request)
    {
        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);

            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var connections = ConnectionReader.Read(session.Project);
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(connections, JsonOptions)
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse BrowseHmiScreens(WorkerRequest request)
    {
        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);

            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var screens = HmiScreenReader.Read(session.Project, request.DeviceName, request.Mode, request.ScreenName);

            // Detail mode: export screen XML and parse into rich structured items.
            // This gives unified, complete data (animations, events, fonts, texts, links, colors)
            // across ALL TIA versions (V16, V18, V21+), rather than relying on the
            // Openness API which returns minimal data and fails entirely on V16.
            var isDetailMode = !string.Equals(request.Mode, "list", StringComparison.OrdinalIgnoreCase);
            if (isDetailMode)
            {
                // XML enrichment for every device of the result, not only when a deviceName was
                // given: the Openness API alone returns minimal data and fails entirely on V16.
                // HmiScreenDetailReader bounds the exports (150) and keeps API items as fallback.
                HmiScreenDetailReader.Enrich(session.Project!, screens);
            }
            else
            {
                // List mode: classic panels often answer ItemCount 0/null from the API alone.
                // Fill the count via one bounded XML export per screen (cap 150, then note).
                var counted = 0;
                var capped = false;
                foreach (var device in screens)
                {
                    foreach (var screen in device.Screens)
                    {
                        if (counted >= HmiScreenDetailReader.MaxEnrichedScreens)
                        {
                            capped = true;
                            break;
                        }
                        if (screen.ItemCount is > 0)
                        {
                            continue;
                        }
                        try
                        {
                            var xml = HmiScreenExporter.Export(session.Project!, device.DeviceName, screen.ScreenName);
                            counted++;
                            screen.ItemCount = HmiScreenXmlParser.Parse(xml).Count;
                        }
                        catch (Exception ex)
                        {
                            Console.Error.WriteLine($"item count for '{screen.ScreenName}' unavailable: {ex.Message}");
                        }
                    }
                    if (capped) break;
                }
                if (capped)
                {
                    Console.Error.WriteLine($"[BROWSE] item counts capped at {HmiScreenDetailReader.MaxEnrichedScreens} screens; narrow with deviceName.");
                }
            }

            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(screens, JsonOptions)
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse ExportHmiScreen(WorkerRequest request)
    {
        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);

            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            if (string.IsNullOrEmpty(request.DeviceName))
            {
                return Failure("deviceName is required. Specify the HMI device name containing the screen.");
            }

            if (string.IsNullOrEmpty(request.ScreenName))
            {
                return Failure("screenName is required. Specify the name of the screen to export.");
            }

            var xml = HmiScreenExporter.Export(session.Project, request.DeviceName!, request.ScreenName!);
            return new WorkerResponse
            {
                Success = true,
                Payload = xml
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse ImportHmiScreen(WorkerRequest request)
    {
        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);

            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            if (string.IsNullOrEmpty(request.DeviceName))
            {
                return Failure("deviceName is required. Specify the HMI device name to import into.");
            }

            if (string.IsNullOrEmpty(request.ScreenName))
            {
                return Failure("screenName is required. Specify the name for the imported screen.");
            }

            if (string.IsNullOrEmpty(request.YamlContent))
            {
                return Failure("xmlContent is required. Provide the XML content of the HMI screen to import.");
            }

            var result = HmiScreenImporter.Import(session.Project, request.DeviceName!, request.ScreenName!, request.FolderPath, request.YamlContent!, request.AllowReplace == true);
            return new WorkerResponse
            {
                Success = true,
                Payload = result
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse ListHmiClassicTags(WorkerRequest request)
    {
        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);

            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var payload = HmiClassicTagReader.Read(session.Project, request.DeviceName);
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(payload, JsonOptions)
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse CreateHmiScreen(WorkerRequest request)
    {
        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);

            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            if (string.IsNullOrEmpty(request.DeviceName))
            {
                return Failure("deviceName is required. Specify the HMI device to create the screen on.");
            }

            if (string.IsNullOrEmpty(request.ScreenName))
            {
                return Failure("screenName is required. Specify the name for the new screen.");
            }

            var result = HmiScreenImporter.CreateScreen(session.Project, request.DeviceName!, request.FolderPath, request.ScreenName!);
            return new WorkerResponse
            {
                Success = true,
                Payload = result
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    // PLC run-state control (runtime-mutating, NOT a project-structure change — no cache
    // invalidation needed). Without request.Confirm the handler is a dry run that reads the
    // current operating state and reports what WOULD happen; with Confirm the transition runs.
    // download_plc: confirm=false = read-only readiness preview; confirm=true performs the
    // download (TIA's pre/post prompts answered from the request options, each logged).
    private static WorkerResponse DownloadPlc(WorkerRequest request)
    {
        try
        {
            using var session = new WorkerTiaPortalSession(allowTiaConfirmations: request.Confirm, tiaVersion: request.TiaVersion);
            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var options = new SuperTia.Openness.Openness.DownloadPromptOptions
            {
                Scope = string.IsNullOrWhiteSpace(request.DownloadScope) ? "changed" : request.DownloadScope!,
                KeepActualValues = request.KeepActualValues ?? true,
                StartAfterDownload = request.StartAfterDownload ?? true,
                StopBeforeDownload = request.StopBeforeDownload ?? true,
                ConsistentBlocksOnly = request.ConsistentBlocksOnly ?? true,
                AbortActiveTests = request.AbortActiveTests ?? false,
            };

            var result = SuperTia.Openness.Openness.PlcDownloadService.Download(
                session.Project, request.PlcName, request.Confirm, options, request.Password, request.PgPcInterface, request.AutoCompile ?? true, request.ValueProtect ?? true);
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(result, JsonOptions)
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse StartPlc(WorkerRequest request)
        => PlcRunState(request, (project, confirm) => PlcOnlineService.Start(project, request.PlcName, confirm));

    private static WorkerResponse StopPlc(WorkerRequest request)
        => PlcRunState(request, (project, confirm) => PlcOnlineService.Stop(project, request.PlcName, confirm));

    private static WorkerResponse PlcRunState(WorkerRequest request, Func<Project, bool, PlcOnlineResultInfo> control)
    {
        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);
            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var result = control(session.Project, request.Confirm);
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(result, JsonOptions)
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    // Block-folder lifecycle. Mutating (project structure): registered in WorkerCache.
    // MutatingMethods so structural reads invalidate. Without request.Confirm the handler is a
    // preview (existence check / blast-radius counts); with Confirm it executes.
    private static WorkerResponse CreateBlockGroup(WorkerRequest request)
        => BlockGroupLifecycle(request, (project, confirm) =>
            BlockGroupService.Create(project, request.BlockPath!, confirm));

    private static WorkerResponse DeleteBlockGroup(WorkerRequest request)
        => BlockGroupLifecycle(request, (project, confirm) =>
            BlockGroupService.Delete(project, request.BlockPath!, confirm));

    private static WorkerResponse BlockGroupLifecycle(WorkerRequest request, Func<Project, bool, BlockGroupResultInfo> operation)
    {
        if (string.IsNullOrEmpty(request.BlockPath))
        {
            return Failure("BlockPath (the group path, e.g. 'PLC_1/Blocks/MyGroup') is required.");
        }

        try
        {
            using var session = new WorkerTiaPortalSession(allowTiaConfirmations: true, tiaVersion: request.TiaVersion);
            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var result = operation(session.Project, request.Confirm);
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(result, JsonOptions)
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    // Subnet lifecycle. Mutating (project structure/network): registered in WorkerCache
    // MutatingMethods so structural reads invalidate. Pure validation runs BEFORE a session is
    // opened (invalid requests never touch TIA Portal); without request.Confirm the service is a
    // read-only preview. delete_subnet additionally refuses a non-empty subnet without Force.
    private static WorkerResponse CreateSubnet(WorkerRequest request)
    {
        var errors = SubnetLifecycleValidator.ValidateCreate(
            request.SubnetName, request.SubnetNetworkType, request.SubnetHighestAddress, request.SubnetTransmissionSpeed);
        if (errors.Count > 0)
        {
            return Failure(string.Join(" ", errors));
        }

        return SubnetLifecycle(request, (project, confirm) => SubnetLifecycleService.Create(
            project, request.SubnetName!, request.SubnetNetworkType!,
            request.SubnetHighestAddress, request.SubnetTransmissionSpeed, confirm));
    }

    private static WorkerResponse UpdateSubnet(WorkerRequest request)
    {
        var errors = SubnetLifecycleValidator.ValidateUpdate(
            request.SubnetName, request.NewName, request.SubnetHighestAddress, request.SubnetTransmissionSpeed);
        if (errors.Count > 0)
        {
            return Failure(string.Join(" ", errors));
        }

        return SubnetLifecycle(request, (project, confirm) => SubnetLifecycleService.Update(
            project, request.SubnetName!, request.NewName,
            request.SubnetHighestAddress, request.SubnetTransmissionSpeed, confirm));
    }

    private static WorkerResponse DeleteSubnet(WorkerRequest request)
    {
        var errors = SubnetLifecycleValidator.ValidateDelete(request.SubnetName);
        if (errors.Count > 0)
        {
            return Failure(string.Join(" ", errors));
        }

        return SubnetLifecycle(request, (project, confirm) => SubnetLifecycleService.Delete(
            project, request.SubnetName!, confirm, request.Force));
    }

    private static WorkerResponse SubnetLifecycle(WorkerRequest request, Func<Project, bool, SubnetLifecycleResultInfo> operation)
    {
        try
        {
            using var session = new WorkerTiaPortalSession(allowTiaConfirmations: true, tiaVersion: request.TiaVersion);
            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var result = operation(session.Project, request.Confirm);
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(result, JsonOptions)
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    // PLC type (UDT) read: export XML (existing route) then render it READABLE through the same
    // reconstructor the block reads use — a type's <Interface> matches the DB branch, so users
    // see a STRUCT listing instead of raw tokenized XML. Falls back to the raw XML (with a note)
    // when reconstruction cannot handle the shape.
    private static WorkerResponse GetTypeContent(WorkerRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.TypeName))
        {
            return Failure("TypeName is required.");
        }

        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);
            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            string xml = PlcTypeExporter.Export(session.Project, request.TypeName!, request.PlcName, request.FolderPath);
            string readable = BlockSourceReconstructor.Reconstruct(xml, programmingLanguage: null);
            if (string.Equals(readable, xml, StringComparison.Ordinal))
            {
                return new WorkerResponse
                {
                    Success = true,
                    Payload =
                        $"--- PLC type '{request.TypeName}': no readable reconstruction available for this " +
                        $"export shape; raw XML below (use export_plc_type for the canonical XML). ---\n{xml}"
                };
            }

            return new WorkerResponse
            {
                Success = true,
                Payload = $"--- PLC type '{request.TypeName}' (reconstructed interface listing) ---\n{readable}"
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    // PLC type (UDT) update — XML-only, UPDATE-ONLY (both guards refuse before any write), via
    // Types.Import(FileInfo, ImportOptions.Override) into the owning group. Mutating: registered
    // in WorkerCache.MutatingMethods.
    private static WorkerResponse UpdateTypeContent(WorkerRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.TypeName))
        {
            return Failure("TypeName is required.");
        }

        if (string.IsNullOrEmpty(request.YamlContent))
        {
            return Failure("XmlContent is required (a TIA type export XML whose declared <Name> matches TypeName).");
        }

        if (!request.Confirm)
        {
            return Failure("Operation not confirmed. Set confirm=true to proceed with the type update.");
        }

        try
        {
            using var session = new WorkerTiaPortalSession(allowTiaConfirmations: true, tiaVersion: request.TiaVersion);
            session.EnsureConnected();

            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath);
            }

            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var result = PlcTypeUpdater.Update(
                session.Project, request.TypeName!, request.PlcName, request.FolderPath, request.YamlContent!);
            // Software-scope postcondition: a UDT change silently invalidates every block
            // that reads its members — compile the PLC software so dependents regenerate and
            // stay readable (and broken dependents are named, not discovered block-by-block).
            result.Message += "\n\n" + CompilePostcondition.VerifySoftware(session.Project, request.PlcName);
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(result, JsonOptions)
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
        catch (System.IO.IOException ex)
        {
            return Failure(ex.Message);
        }
    }

    // Lightweight scan (see ProjectScanReader): names + pairing + counts without the
    // deep per-block tree walk that made cold projects time out. Read-only session.
    private static WorkerResponse ScanProject(WorkerRequest request)
    {
        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);

            session.EnsureConnected();

            if (session.Project is null)
            {
                return Failure("No project is open in this TIA Portal instance.");
            }

            Console.Error.WriteLine("[SCAN] Light scan: enumerating devices + counts (no per-block attribute reads)");
            var payload = ProjectScanReader.Read(session.Project);
            return new WorkerResponse { Success = true, Payload = payload };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
    }


    /// <summary>list_system_constants: the PLC's system-constants tables (hardware identifiers
    /// such as HW_LADDR values), bounded and filterable. Read-only.</summary>
    private static WorkerResponse ListSystemConstants(WorkerRequest request)
    {
        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);
            session.EnsureConnected();
            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath);
            }
            if (session.Project is null)
            {
                return Failure("No project is open. Provide a projectPath argument or open a project in TIA Portal.");
            }

            var result = SystemConstantReader.Read(session.Project, request.PlcName, request.Filter, request.Top);
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(new
                {
                    plc = request.PlcName,
                    total = result.Total,
                    truncated = result.Truncated,
                    tables = result.Tables,
                    constants = result.Constants.Select(c => new { table = c.Table, name = c.Name, value = c.Value, dataType = c.DataType })
                }, JsonOptions)
            };
        }
        catch (EngineeringException ex)
        {
            return Failure($"TIA Portal operation failed: {ex.Message}");
        }
        catch (NonRecoverableException ex)
        {
            return Failure($"TIA Portal was closed unexpectedly: {ex.Message}. Please restart TIA Portal and try again.");
        }
        catch (InvalidOperationException ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse GetTiaVersion(WorkerRequest request)
    {
        try
        {
            var versions = TiaVersionDetector.DetectInstalledVersions();
            var active = AssemblyResolver.DetectedVersion;
            var summary = $"Active TIA Portal version: {active?.MajorVersion} ({active?.DisplayName ?? "Unknown"}).";

            // A session-scoped call (explicit or plugin-injected tiaVersion) answers THAT version
            // first from the non-attaching process probe, and keeps the global answer under "global".
            if (request.TiaVersion.HasValue)
            {
                var wanted = request.TiaVersion.Value;
                object? session = null;
                try
                {
                    var instances = TiaPortal.GetProcesses()
                        .Select(p =>
                        {
                            string? path = null;
                            try { path = p.ProjectPath?.FullName; } catch { /* not readable */ }
                            return new { path };
                        })
                        .ToList();
                    session = new
                    {
                        requestedVersion = wanted,
                        running = instances.Count > 0,
                        instances = instances.Select(i => new { projectPath = i.path })
                    };
                    summary = instances.Count > 0
                        ? $"Session version V{wanted}: TIA Portal is running ({instances.Count} instance(s))."
                        : $"Session version V{wanted}: TIA Portal is NOT running.";
                }
                catch (Exception ex)
                {
                    session = new { requestedVersion = wanted, running = (bool?)null, note = ex.Message };
                }

                return new WorkerResponse
                {
                    Success = true,
                    Payload = JsonSerializer.Serialize(new
                    {
                        summary,
                        sessionVersion = wanted,
                        scope = "session",
                        session,
                        global = new
                        {
                            activeVersion = active?.MajorVersion,
                            activeDisplayName = active?.DisplayName,
                            installedVersions = versions.Select(v => new
                            {
                                v.MajorVersion,
                                v.DisplayName,
                                v.UsesSplitDlls
                            })
                        }
                    }, JsonOptions)
                };
            }

            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(new
                {
                    summary,
                    activeVersion = active?.MajorVersion,
                    activeDisplayName = active?.DisplayName,
                    installedVersions = versions.Select(v => new
                    {
                        v.MajorVersion,
                        v.DisplayName,
                        v.UsesSplitDlls
                    })
                }, JsonOptions)
            };
        }
        catch (Exception ex)
        {
            return Failure(ex.Message);
        }
    }

    /// <summary>
    /// Resolve the live-read endpoint: an explicit CpuIp skips the TIA session entirely;
    /// otherwise resolve the cpu name against the open project (device or software name)
    /// and read the PROFINET address from its hardware configuration.
    /// </summary>
    private static (string? Error, string Ip, int Rack, int Slot, PlcSoftware? Plc) ResolveLiveEndpoint(
        WorkerRequest request,
        out PlcSoftware? plcSoftware)
    {
        plcSoftware = null;
        if (!string.IsNullOrWhiteSpace(request.CpuIp))
        {
            return (null, request.CpuIp.Trim(),
                request.Rack ?? CpuEndpointResolver.DefaultRack,
                request.Slot ?? CpuEndpointResolver.DefaultSlot, null);
        }

        using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);
        session.EnsureConnected();
        if (!string.IsNullOrEmpty(request.ProjectPath))
        {
            session.OpenProject(request.ProjectPath!);
        }

        if (session.Project is null)
        {
            return ("No project is open: pass cpu as an explicit ip with rack/slot, or open a project.", "", 0, 0, null);
        }

        var name = string.IsNullOrWhiteSpace(request.Cpu) ? request.PlcName : request.Cpu;
        var (device, plc) = PlcSoftwareFinder.ResolveUnique(session.Project, name);
        plcSoftware = plc;
        var result = CpuEndpointResolver.Resolve(name ?? "", null, request.Rack, request.Slot, _ => plc);
        return (result.Error, result.Ip, result.Rack, result.Slot, plc);
    }

    private static WorkerResponse TestPlcConnection(WorkerRequest request)
    {
        try
        {
            var (endpointError, ip, rack, slot, _) = ResolveLiveEndpoint(request, out _);
            if (endpointError is not null)
            {
                return Failure(endpointError);
            }

            var client = new S7ReadonlyClient();
            try
            {
                var connectError = client.ConnectTo(ip, rack, slot);
                if (connectError is not null)
                {
                    return Failure($"CPU {ip} (rack {rack}, slot {slot}): {connectError}");
                }

                int status = 0;
                var statusError = client.PlcGetStatus(ref status);
                var statusText = statusError ?? (status == 0x08 ? "run" : status == 0x04 ? "stop" : "unknown");

                var orderInfo = default(S7Client.S7OrderCode);
                var order = "";
                if (client.GetOrderCode(ref orderInfo) is null)
                {
                    order = orderInfo.Code;
                }

                var protectionText = "unknown";
                var protection = default(S7Client.S7Protection);
                if (client.GetProtection(ref protection) is null)
                {
                    protectionText = $"level {protection.sch_schal}";
                }

                return new WorkerResponse
                {
                    Success = true,
                    Payload = JsonSerializer.Serialize(new { ip, rack, slot, status = statusText, orderCode = order, protection = protectionText }, JsonOptions),
                };
            }
            finally
            {
                client.Disconnect();
            }
        }
        catch (Exception ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse ReadPlcValues(WorkerRequest request)
    {
        try
        {
            var items = request.Items ?? new System.Collections.Generic.List<PlcValueItemInfo>();
            if (items.Count == 0)
            {
                return Failure("items is required: give at least one absolute address (e.g. %MW10, %M0.0, DB5.DBD0).");
            }

            if (items.Count > 20)
            {
                return Failure("At most 20 items per call (the S7 read limit). Split the list.");
            }

            var (endpointError, ip, rack, slot, _) = ResolveLiveEndpoint(request, out _);
            if (endpointError is not null)
            {
                return Failure(endpointError);
            }

            var client = new S7ReadonlyClient();
            try
            {
                var connectError = client.ConnectTo(ip, rack, slot);
                if (connectError is not null)
                {
                    return Failure($"CPU {ip} (rack {rack}, slot {slot}): {connectError}");
                }

                var results = new System.Collections.Generic.List<PlcValueReadInfo>();
                var passwordTried = false;
                foreach (var item in items)
                {
                    var address = S7ValueAddressParser.Parse(item.Address, item.Type);
                    if (address is null)
                    {
                        results.Add(new PlcValueReadInfo(item.Address, item.Type, false, null,
                            "not a supported absolute address (try %MW10, %M0.0, %I4.0, DB5.DBD0 or %DB5.DBX0.1)"));
                        continue;
                    }

                    var read = ReadOnePlcValue(client, request, address, item, passwordTried);
                    if (read.retryWithPassword)
                    {
                        passwordTried = true;
                    }

                    results.Add(read.info);
                }

                int succeeded = 0;
                int failed = 0;
                foreach (var r in results)
                {
                    if (r.Success)
                    {
                        succeeded++;
                    }
                    else
                    {
                        failed++;
                    }
                }

                var cpuName = string.IsNullOrWhiteSpace(request.Cpu) ? request.PlcName ?? "" : request.Cpu!;
                return new WorkerResponse
                {
                    Success = true,
                    Payload = JsonSerializer.Serialize(new PlcValueReadResultInfo(cpuName, ip, rack, slot,
                        $"connected to {ip} (rack {rack}, slot {slot})",
                        succeeded, failed, results.Count, false, results), JsonOptions),
                };
            }
            finally
            {
                client.Disconnect();
            }
        }
        catch (Exception ex)
        {
            return Failure(ex.Message);
        }
    }

    private static (bool retryWithPassword, PlcValueReadInfo info) ReadOnePlcValue(
        S7ReadonlyClient client,
        WorkerRequest request,
        S7ValueAddress address,
        PlcValueItemInfo item,
        bool passwordTried)
    {
        var size = S7ValueAddressParser.ReadBytes(address);
        var buffer = new byte[size];
        var error = client.ReadArea((int)address.Area, address.DbNumber, address.Start, address.IsBit ? 1 : size, (int)address.WordLen, buffer);
        if (error is not null && client.NeedsPassword && !passwordTried && !string.IsNullOrEmpty(request.Password))
        {
            var pwError = client.SetSessionPassword(request.Password);
            if (pwError is null)
            {
                // The password opened the session: retry the read once and fall through to decode.
                error = client.ReadArea((int)address.Area, address.DbNumber, address.Start, address.IsBit ? 1 : size, (int)address.WordLen, buffer);
            }
            else
            {
                return (true, new PlcValueReadInfo(item.Address, item.Type, false, null, pwError));
            }
        }

        if (error is not null)
        {
            return (false, new PlcValueReadInfo(item.Address, item.Type, false, null, error));
        }

        var decodeError = S7ReadonlyClient.DecodeValue(buffer, address, out var value);
        if (decodeError is not null)
        {
            return (false, new PlcValueReadInfo(item.Address, item.Type, false, null, decodeError));
        }

        return (false, new PlcValueReadInfo(item.Address, item.Type, true, value, null));
    }

    private static WorkerResponse ProtectionReport(WorkerRequest request)
    {
        try
        {
            PlcSoftware? plc = null;
            var (endpointError, ip, rack, slot, _) = ResolveLiveEndpoint(request, out plc);
            if (endpointError is not null)
            {
                return Failure(endpointError);
            }

            var client = new S7ReadonlyClient();
            try
            {
                var connectError = client.ConnectTo(ip, rack, slot);
                if (connectError is not null)
                {
                    return Failure($"CPU {ip} (rack {rack}, slot {slot}): {connectError}");
                }

                var report = new ProtectionReportInfo
                {
                    Cpu = string.IsNullOrWhiteSpace(request.Cpu) ? request.PlcName ?? "" : request.Cpu!,
                    Ip = ip,
                    Rack = rack,
                    Slot = slot,
                };

                int status = 0;
                if (client.PlcGetStatus(ref status) is null)
                {
                    report.Status = status == 0x08 ? "run" : status == 0x04 ? "stop" : "unknown";
                }

                var orderInfo = default(S7Client.S7OrderCode);
                if (client.GetOrderCode(ref orderInfo) is null)
                {
                    report.OrderCode = orderInfo.Code ?? "";
                }

                var szlError = client.ReadProtectionSecurity(out var security);
                report.Security = szlError is null
                    ? security
                    : new ProtectionSecurityInfo { Level = $"unavailable: {szlError}" };
                report.PutGet = ProtectionReportDecoder.PutGetVerdict(ProbePutGet(client, request));

                if (plc is not null)
                {
                    var counts = ReadProjectCounts(request, request.Cpu ?? request.PlcName);
                    report.TotalBlocks = counts.totalBlocks;
                    report.KnowHowProtectedBlocks = counts.knowHowBlocks;
                    report.ExternallyWritableTags = counts.writableTags;
                    report.TotalTags = counts.totalTags;
                }
                else
                {
                    report.Note = "Counts are not available: the CPU was targeted by explicit IP without a project session (pass cpu with projectPath for the block and tag counts).";
                }

                report.Note = (report.Note + " " + "User names are reported; passwords are never read. Files holding plaintext credentials in or near the project folder are outside TIA protection - review them separately.").Trim();
                return new WorkerResponse
                {
                    Success = true,
                    Payload = JsonSerializer.Serialize(report, JsonOptions),
                };
            }
            finally
            {
                client.Disconnect();
            }
        }
        catch (Exception ex)
        {
            return Failure(ex.Message);
        }
    }

    /// <summary>The behavioral PUT/GET verdict: one word read from %MW0. Success proves external
    /// reads are permitted; the refused error proves protection keeps them out; anything else is
    /// reported with its reason.</summary>
    private static string? ProbePutGet(S7ReadonlyClient client, WorkerRequest request)
    {
        var buffer = new byte[2];
        return client.ReadArea(0x83, 0, 0, 1, 0x05, buffer);
    }

    private static WorkerResponse HmiUsersRead(WorkerRequest request)
    {
        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);
            session.EnsureConnected();
            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open: pass projectPath or open a project in TIA Portal.");
            }

            var result = HmiDeviceUserReader.Read(session.Project, request.DeviceName);
            result.Device = string.IsNullOrWhiteSpace(request.DeviceName)
                ? $"all devices ({result.Items.Count} item(s) with a user-management feature or none)"
                : result.Device;
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(result, JsonOptions),
            };
        }
        catch (Exception ex)
        {
            return Failure(ex.Message);
        }
    }

    private static WorkerResponse ProjectUsersRead(WorkerRequest request)
    {
        try
        {
            using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);
            session.EnsureConnected();
            if (!string.IsNullOrEmpty(request.ProjectPath))
            {
                session.OpenProject(request.ProjectPath!);
            }

            if (session.Project is null)
            {
                return Failure("No project is open: pass projectPath or open a project in TIA Portal.");
            }

            var payload = ProjectUserReader.Read(session.Project, request.TiaVersion);
            return new WorkerResponse
            {
                Success = true,
                Payload = JsonSerializer.Serialize(payload, JsonOptions),
            };
        }
        catch (Exception ex)
        {
            return Failure(ex.Message);
        }
    }

    /// <summary>The block/tag counts for the protection report, read from the project session
    /// (the S7 read and this read share the same worker session cache, so the second rent is cheap).</summary>
    private static (int totalBlocks, int knowHowBlocks, int writableTags, int totalTags) ReadProjectCounts(
        WorkerRequest request,
        string? cpuName)
    {
        using var session = WorkerSessionCache.Rent(request.TiaVersion, request.ProjectPath);
        session.EnsureConnected();
        if (!string.IsNullOrEmpty(request.ProjectPath))
        {
            session.OpenProject(request.ProjectPath!);
        }

        if (session.Project is null)
        {
            return (-1, -1, -1, -1);
        }

        var blocks = BlockListReader.Read(session.Project, cpuName);
        var tables = TagTableReader.ReadAll(session.Project, cpuName);
        var addresses = tables.SelectMany(t => t.Tags).Select(t => t.LogicalAddress).ToList();
        var (writable, total) = ProtectionReportDecoder.WritableTagShare(addresses);
        return (blocks.Count, blocks.Count(b => b.IsKnowHowProtected), writable, total);
    }

    private static WorkerResponse Failure(string error)
    {
        return new WorkerResponse
        {
            Success = false,
            Error = error
        };
    }
}
