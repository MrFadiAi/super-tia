namespace SuperTia.Contracts;

public class WorkerRequest
{
    public string Method { get; set; } = string.Empty;

    /// <summary>merge: what to do; one of the actions in worker/docs/merge-actions.md.</summary>
    public string? MergeAction { get; set; }

	/// <summary>Opt-in: the worker host may emit interim {"type":"progress",...} stdout lines before
	/// the one response line; the client only dispatches them when it asked for them. Old hosts ignore
	/// the unknown field; old clients never set it, so the wire stays byte-identical for them.</summary>
	public bool Progress { get; set; }

    /// <summary>merge: the arguments of the action, as JSON.</summary>
    public string? MergeArgs { get; set; }

    public string? ProjectPath { get; set; }

    public string? BlockPath { get; set; }

    /// <summary>The block/screen/type content in its export format: TIA export XML on V16-V20,
    /// SIMATIC SD (YAML) on V21+ (the field name is kept from the first V21 implementation).</summary>
    public string? YamlContent { get; set; }

    public string? PlcName { get; set; }

    public string? CrossReferenceFilter { get; set; }

    /// <summary>read_cross_references: stop the cross-reference walk after this many top-level
    /// sources (children ride along) so the raw dump stays chat-sized.</summary>
    public int? MaxSources { get; set; }

    /// <summary>knowhow_unlock: the know-how protection password (provided once by the user, then cached to disk).</summary>
    public string? Password { get; set; }

    /// <summary>The audit actor: the app's plugin overwrites this per session, so the model cannot spoof it. Client-asserted otherwise - documented trust level.</summary>
    public string? Actor { get; set; }

    public bool AllowTiaConfirmations { get; set; }

    public string? Query { get; set; }

    public string? TypeIdentifier { get; set; }

    public string? DeviceName { get; set; }

    public string? DeviceItemName { get; set; }

    public string? IpAddress { get; set; }

    public string? SubnetMask { get; set; }

    /// <summary>read_plc_values / test_plc_connection: the CPU to target, by device or
    /// software name (resolved against the open project).</summary>
    public string? Cpu { get; set; }

    /// <summary>read_plc_values / test_plc_connection: explicit CPU IP override (skips the TIA
    /// session entirely - no project attach needed for a bare-IP read).</summary>
    public string? CpuIp { get; set; }

    /// <summary>read_plc_values / test_plc_connection: explicit rack (default 0).</summary>
    public int? Rack { get; set; }

    /// <summary>read_plc_values / test_plc_connection: explicit slot (default 1).</summary>
    public int? Slot { get; set; }

    /// <summary>read_plc_values: the absolute-address items to read (address + optional decode type).</summary>
    public System.Collections.Generic.List<SuperTia.Contracts.PlcValueItemInfo>? Items { get; set; }

    public string? PnDeviceName { get; set; }

    public string? SubnetName { get; set; }

    public string? IoSystemName { get; set; }

    public bool Confirm { get; set; }

    /// <summary>get_block_content: bypass the "already shown" re-read optimization and return the FULL source.
    /// Used by write-tool previews (update/delete block), which need the real current content to compute an
    /// accurate diff and a stable safety hash — the skip-note would make every requested line show as an
    /// addition and hash the note instead of the block.</summary>
    public bool ForceRefresh { get; set; }

    /// <summary>get_block_content: DIAGNOSTIC — return TIA Portal's own extern-source text for the block (what
    /// "generate externals" produces: the text TIA itself renders) instead of Super Tia's reconstruction. Read-only
    /// beyond the consistency compile a stale block may get; bypasses the re-read cache like raw does.</summary>
    public bool Source { get; set; }

    /// <summary>download_plc prompt options (defaults mirror the TIA download dialog:
    /// keep actual values, stop before, start after, consistent blocks only; active
    /// tests are NOT cancelled unless explicitly requested).</summary>
    public bool? KeepActualValues { get; set; }
    public bool? StartAfterDownload { get; set; }
    public bool? StopBeforeDownload { get; set; }
    public bool? ConsistentBlocksOnly { get; set; }
    public bool? AbortActiveTests { get; set; }

    /// <summary>download_plc: PG/PC interface name filter (substring, case-insensitive) —
    /// e.g. "TAP-Windows Adapter V9". Null = automatic ranking.</summary>
    public string? PgPcInterface { get; set; }

    /// <summary>download_plc: auto-compile stale blocks/types (block-scoped) before the
    /// download instead of refusing. Default true.</summary>
    public bool? AutoCompile { get; set; }

    /// <summary>download_plc: "consistent" (whole program, DBs reinitialize) or "changed"
    /// (delta download — only changed blocks transfer, unchanged DBs keep values). Default
    /// "changed".</summary>
    public string? DownloadScope { get; set; }

    /// <summary>download_plc: snapshot global DB values over S7 before the download and
    /// restore them after (the keep-values mechanism around the Openness gap). Default true.</summary>
    public bool? ValueProtect { get; set; }

    /// <summary>get_block_content: DIAGNOSTIC — return the raw tokenized Openness export XML
    /// BEFORE source reconstruction (BlockSourceReconstructor). Used to inspect WHY reconstruction
    /// drops content (e.g. a parameterized STL CALL exporting its parameter pins). Bypasses the
    /// re-read cache and the skip-note so the full raw export is always returned. Not for normal
    /// chat reads — the output is large and unreadable.</summary>
    public bool Raw { get; set; }

    public string? TableName { get; set; }

    public string? FolderPath { get; set; }

    public string? Name { get; set; }

    public string? NewName { get; set; }

    public int? NewNumber { get; set; }

    /// <summary>duplicate_block: optional target block path ("PLC/Blocks/Folder/NewName"); when
    /// omitted the copy lands in the source's own PLC and group.</summary>
    public string? TargetBlockPath { get; set; }

    public string? DataType { get; set; }

    public string? LogicalAddress { get; set; }

    public bool? ExternalAccessible { get; set; }

    public bool? ExternalVisible { get; set; }

    public bool? ExternalWritable { get; set; }

    public bool? IsSafety { get; set; }

    public string? Value { get; set; }

    public string? ProjectDirectory { get; set; }

    public string? ProjectName { get; set; }

    public string? Author { get; set; }

    public string? Comment { get; set; }

    public string? TargetDirectory { get; set; }

    public string? TargetName { get; set; }

    public bool ForceRebind { get; set; }

    public bool Rebind { get; set; } = true;

    public string? ArchiveDirectory { get; set; }

    public string? ArchiveName { get; set; }

    public string? ArchiveMode { get; set; }

    public bool SaveBeforeArchive { get; set; } = true;

    /// <summary>Archive a CLOSED project headless (a scoped WithoutUserInterface TiaPortal opens the
    /// .apNN, archives, closes). The host refuses when any running instance holds the project.</summary>
    public bool AllowClosedProject { get; set; }

    /// <summary>The .zapNN archive file for retrieve_project.</summary>
    public string? RetrieveZapPath { get; set; }

    /// <summary>The destination folder for retrieve_project.</summary>
    public string? RetrieveDirectory { get; set; }

    /// <summary>Path to a global library file (.al16/.al18/.al21) for list_global_library.</summary>
    public string? LibraryPath { get; set; }

    public bool SaveBeforeClose { get; set; } = true;

    public string? TypeName { get; set; }

    public int? TiaVersion { get; set; }

    /// <summary>scan_project: connect although the TIA Portal of the version does not trust the worker yet, so that
    /// it asks the person at the screen ("Yes to all" there puts the worker on its allow list). Every other call
    /// answers at once with what to do: without it, the connect would wait for the answer, for minutes.</summary>
    public bool AskTrust { get; set; }

    public string? Mode { get; set; }

    public string? ScreenName { get; set; }

    /// <summary>import_hmi_screen: replacing an existing screen is gated; when true, the current screen is backed up first.</summary>
    public bool? AllowReplace { get; set; }

    // --- HMI tag tools (list_hmi_tags / create_hmi_tag / update_hmi_tag / delete_hmi_tag) ---

    /// <summary>list_hmi_tags: filter to one tag table of the panel.</summary>
    public string? TagTableName { get; set; }

    /// <summary>HMI tag: the connection name; omit (or the sentinel) for an internal tag.</summary>
    public string? Connection { get; set; }

    /// <summary>HMI external tag: the name of the PLC tag it reads/writes.</summary>
    public string? PlcTag { get; set; }

    /// <summary>HMI external tag: the access mode (HmiAccessMode enum name, e.g. Read, Write).</summary>
    public string? AccessMode { get; set; }

    /// <summary>HMI external tag: the acquisition mode (HmiAcquisitionMode enum name).</summary>
    public string? AcquisitionMode { get; set; }

    /// <summary>HMI external tag: the acquisition cycle as the HMI time literal (e.g. "1 s", "100 ms").</summary>
    public string? AcquisitionCycle { get; set; }

    /// <summary>HMI internal tag: the scope (HmiTagScope enum name, e.g. Session, System).</summary>
    public string? Scope { get; set; }

    /// <summary>list_hmi_tags: cap the number of tags answered (truncated flag set when capped).</summary>
    public string? Filter
    { get; set; }

    /// <summary>list_system_constants: case-insensitive substring on constant name or value.</summary>
    public int? Top
    { get; set; }

    /// <summary>list_system_constants: cap on the returned constant entries.</summary>
    public int? MaxTags { get; set; }

    /// <summary>search_code: case-insensitive matching (default true).</summary>
    public bool IgnoreCase { get; set; } = true;

    /// <summary>search_code: lines of context around each match (default 2).</summary>
    public int ContextLines { get; set; } = 2;

    /// <summary>browse_project_tree: max nodes to return per page (pagination). null = whole tree (legacy behavior).</summary>
    public int? MaxNodes { get; set; }

    /// <summary>browse_project_tree: nodes to skip (continuation offset from a previous page's nextSkip). null/0 = start.</summary>
    public int? Skip { get; set; }

    /// <summary>browse_project_tree: max levels to descend (the start level counts as 1). null = unlimited (legacy behavior). Enables the bounded cursor-paged response.</summary>
    public int? Depth { get; set; }

    /// <summary>browse_project_tree: tree path of a node to start the traversal at (e.g. "MyPLC/Blocks"). null = whole tree. Enables the bounded cursor-paged response.</summary>
    public string? StartPath { get; set; }

    /// <summary>browse_project_tree: continuation cursor from a previous page's nextCursor. Enables the bounded cursor-paged response.</summary>
    public string? Cursor { get; set; }

    /// <summary>create_subnet: network type of the subnet to create — "Ethernet" or "Profibus".</summary>
    public string? SubnetNetworkType { get; set; }

    /// <summary>create_subnet/update_subnet: PROFIBUS highest station address (0-126). PROFIBUS-only.</summary>
    public int? SubnetHighestAddress { get; set; }

    /// <summary>create_subnet/update_subnet: PROFIBUS transmission speed (e.g. "Baud187500"). PROFIBUS-only.</summary>
    public string? SubnetTransmissionSpeed { get; set; }

    /// <summary>delete_subnet: delete even though devices are still connected to the subnet
    /// (their interfaces become subnet-less). Without force a non-empty subnet is refused.</summary>
    public bool Force { get; set; }

    /// <summary>read_hardware_config: include per-device-item I/O details (addresses + channels).
    /// Default false keeps the payload byte-identical to earlier versions.</summary>
    public bool IncludeIoDetails { get; set; }

    /// <summary>read_hardware_config: match each channel against the selected PLC's tag tables
    /// (exact absolute-address match; requires the channel's controller association). Implies
    /// IncludeIoDetails. PlcName selects the PLC (required when the project has more than one).</summary>
    public bool IncludeTagMatches { get; set; }
}
