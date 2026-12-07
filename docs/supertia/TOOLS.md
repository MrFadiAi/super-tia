# The tools of Super Tia

Super Tia gives its agents the tools of its TIA Portal worker, one MCP server named `tia-portal`, and a few of its own.

> Hand-maintained: the descriptions here are read from the worker's `tools/list`, but the set changes as rounds land. Regenerate the descriptions with `SUPERTIA_WORKER=<build>/SuperTia.McpServer.exe bun tmp/tools-list.ts` and keep this file current. The names here are what the agent calls; in the list of MCP tools of the app they carry the server's name in front (`tia-portal_list_blocks`). The tools of the worker were read from the worker itself (`tools/list`), so their descriptions are the ones the agent reads.

## Code Mode (scripts and automations)

**Callable from Code Mode scripts and scheduled automations:** the read sections below ("Read the project", "Analysis of what was extracted", "Previews of writes", the roll-out reads), plus `worker_status`, `get_tia_version` and `scan_open_projects`. Scripts reach them as `await tools["tia-portal"].<tool>({ ... })`.

**Direct chat only:** everything under "Write to the project", the download and PLC start/stop tools, the merge writes (`merge_sync`, `merge_rollback`, `merge_copy`, `merge_undo`, `merge_hmi_copy`, `merge_hmi_undo`, `merge_job_stop`), and `compile_check` — their preview → token → apply chain (and the trusted-root policy) stays the human-gated path.

See `automations.md` for recipes and the 30-second script cap.

## Super Tia's own tools

| Tool | What it does |
|---|---|
| `tia_status` | Show whether Super Tia's TIA Portal worker is installed and connected, which TIA Portal project this session is bound to, and how to fix a missing worker. Read-only; call it first when a TIA Portal tool fails or is missing. |
| `tia_bind` | Bind this session to a TIA Portal project: every tool of the worker that names no version then gets its `tiaVersion`, and the model is told which project and devices to work on. Call it after `scan_open_projects` when the user wants to work on a project, optionally with a device scope. |
| `tia_unbind` | Remove this session's binding to a TIA Portal project. |
| `skills` | Manage Super Tia's skills (SKILL.md playbooks the agent loads): list them, search them, read one, create one, install or uninstall one. |
| `tia_presets` | The MCP presets and the secrets they can need. |
| `tia_add_preset` | Add an MCP server with one token or key instead of a form (the user is asked first). |
| `tia_import` | Show what an import from TIA Agent would take over, told without keys. |
| `tia_import_apply` | Take over the model with its key, the MCP servers with their tokens, the rules, the default version and the languages of TIA Agent (the user is asked first). |
| `index_docs` | Index files or folders (PDF, TXT, MD, RST, HTML) for the documentation search; without paths, the sources of the last run. Long: it goes on in the background and `list_indexed_docs` shows how far it is. |
| `search_docs` | Search the indexed documentation for excerpts with their source and page. `index_docs` first. |
| `list_indexed_docs` | What the documentation index holds and how far an indexing run is. |

## The tools of the worker (126)

How a call behaves:

- A tool that reads answers at once with JSON; a tool that fails answers `Error: ...` with the reason.
- A tool that writes to the project, a PLC or a panel asks the user first: the `build` agent asks before every write, the `guide` agent never writes. Compiling is the exception: `build` compiles without asking, `guide` never compiles.
- `tiaVersion` (16, 18 or 21) is needed only when the session is bound to no project; Super Tia fills it in from the binding of the session.
- A TIA Portal that does not trust Super Tia yet answers every tool with what to do (see [TIA trust](TIA-TRUST.md)); nothing waits for a question in the window of TIA Portal.

### Super Tia and this computer (4)

#### `doctor`

Self-diagnosis for the TIA Portal Openness environment — answers even when the TIA tools themselves are broken. Checks (host-side only, no TIA interaction, no Siemens DLLs): os, dotnet-runtime, dotnet-framework (4.8 for the net48 workers), tia-installations (V16/V18/V21 registry + PublicAPI assemblies), openness-group (user in 'Siemens TIA Openness'), whitelist (the Business-access approval: does the registry Entry's FileHash match the CURRENT exe SHA-256 — detects rebuilt-but-not-re-approved workers), worker-binaries (three version-routed workers exist and are not older than the host exe — detects copy-locked stale builds), tia-processes (is a TIA Portal running), host-worker-version. Returns per-check status (ok/info/warn/fail), evidence, and a summary; pass format:'json' for machine-readable output.

Parameters: `format`?

#### `get_tia_version`

Detect the installed TIA Portal version(s) and which version the MCP server is connected to.

Parameters: none

#### `scan_open_projects`

Scan all installed TIA Portal versions for open projects. Returns a combined list of projects from every running TIA Portal instance across all versions (V16, V18, V21, etc.). A TIA Portal that does not trust Super Tia yet is not asked: its entry says so (needsApproval) and what to do.

Parameters: `tiaVersion`?, `askTrust`?

#### `worker_status`

Report whether the TIA Openness worker process is alive, which TIA version it was spawned for, and whether it has ever been started. Use this to diagnose slowness or errors (a dead worker is auto-respawned on the next call, so 'not alive' just means no call has run since the last exit/timeout). Does not touch TIA Portal.

Parameters: none

### Read the project (31)

#### `browse_hmi_screens`

Browse HMI screens from Unified HMI devices in the TIA Portal project. Use mode='list' (default) to get all screen names quickly. Use mode='detail' with a screenName to get full items, PLC tag bindings, and events for a specific screen.

Parameters: `mode`?, `screenName`?, `deviceName`?, `projectPath`?, `tiaVersion`?

#### `browse_project_tree`

Recursively enumerate the TIA Portal project tree: devices, PLC software, block folders, blocks, tag tables, and types. Returns a structured JSON tree. For large projects, pass plcName to return only that PLC's tree. For very large PLCs (a full tree can be hundreds of KB), use BOUNDED PAGING: start with depth=2 to see the top structure, then page deeper with depth/startPath; the response is { nodes (a FLAT list where each node's path shows its position), nodeCount, truncated, nextCursor } — when truncated is true, call again with the same depth/startPath plus cursor=nextCursor until nextCursor is null. Use startPath (a node path from a previous page, e.g. 'MyPLC/Program blocks') to drill into one subtree. Pages are capped at 2000 nodes unless maxNodes is set lower. The legacy maxNodes/skip offset paging ({ nodes, totalCount, nextSkip }) still works; omit all paging params to get the whole tree at once.

Parameters: `projectPath`?, `plcName`?, `tiaVersion`?, `maxNodes`?, `skip`?, `depth`?, `startPath`?, `cursor`?

#### `export_hmi_screen`

Export an HMI screen from the TIA Portal project to XML. Returns the full XML definition of the screen including layout, elements, bindings, and events. Use this to inspect screen structure, back up screens, or prepare modifications before re-importing.

Parameters: `deviceName`, `screenName`, `projectPath`?, `tiaVersion`?

#### `list_hmi_classic_tags`

Read the tag tables of a CLASSIC HMI panel (WinCC Comfort, V16-era HmiTarget): tag name plus the PLC side each tag points at (connection, PLC tag, address) when the panel exposes it. Capped at 500 rows with an honest truncated flag. WinCC Unified panels refuse with a pointer to list_hmi_tags; a device that is not a classic panel answers with the reason. Read-only; the tracer uses these rows to search PLC code by the tag's PLC operand forms.

#### `list_system_constants`
Reads a PLC's system-constants table (name, value, data type), filtered and capped, so hard-coded hardware identifiers in code can be named.

#### `protection_report`
Read-only per-PLC security report for a live CPU: the full SZL security record (protection level and PUT/GET-related fields), the behavioral PUT/GET verdict (a probe read decides), run/stop, order code, know-how-protected block count and the external-writable tag share from the project. User names are reported; passwords are never read.

#### `hmi_users_read`
Read-only: the webserver, simple-webserver and OPC UA users of the project's devices with their permission structure. Per-item honest refusals where a feature is absent.

#### `project_users_read`
Read-only: the project users, roles and anonymous-user presence via the Umac configurator (TIA V17+; V16 refuses honestly). Names and structure only - passwords are never read.

#### `list_hmi_tags`

List the tags of one WinCC Unified HMI panel grouped by tag table, with the panel's HMI connections. A tag's connection names the PLC link it reads/writes; '<Internal tag>' marks an internal tag (no PLC link; it has a data type and a scope instead). WinCC Unified panels only (TIA Portal V18/V21): V16 has no WinCC Unified and classic HMI panels are refused with a clear error. Bounded: pass tableName to filter one tag table; the result reports truncation.

#### `list_system_constants`

Read a PLC's system-constants tables - the hardware identifiers TIA Portal generates (HW_LADDR, HW_ANY values, module addresses). Use it to name hard-coded literals found with search_code (for example the input 283 names the module it addresses). Read-only; no compile, no attach side effects. V16, V18 and V21.

#### `export_plc_type`

Export a PLC user-defined type (UDT/struct) to XML. Returns the full type definition including members, data types, and offsets.

Parameters: `typeName`, `plcName`?, `folderPath`?, `projectPath`?, `tiaVersion`?

#### `export_tag_table_json`

Export PLC tag tables as compact structured JSON (name, address, dataType, comment) instead of raw XML. If tableName is omitted, returns all tag tables. Use this (not export_tag_table_xml) when you need the tag data for analysis — it is much smaller and includes comments.

Parameters: `tableName`?, `plcName`?, `folderPath`?, `projectPath`?, `tiaVersion`?

#### `export_tag_table_xml`

Export PLC tag tables to XML format. If tableName is omitted, exports all tag tables. Returns the full XML definition with tags, constants, and addresses.

Parameters: `tableName`?, `plcName`?, `folderPath`?, `projectPath`?, `tiaVersion`?

#### `extract_hmi_screens`

Extract and analyze HMI screens — either live from one HMI device of the open TIA Portal project (deviceName) or scraped from the compiled screen files under a project folder's IM/HMI tree (projectPath, no TIA Portal contact). Parses UI elements, events, real screen names, navigation (ChangeScreen and OpenScreenInPopup), and PLC tag bindings (HMITags.xlsx when present; otherwise the compiled tag-name catalog in dpIdentification.rdf proves presence, connection/PLC tag unknown). Saved/deltas change-set copies are excluded, a newest instance without screens no longer blanks the extraction (Context/screens is used when Saved has none), and a Compile.dirty marker newer than the newest screen file surfaces as a staleness warning. Screens are addressable by file name (screen_<id>.rdf). Caches for 30 minutes of inactivity; use the returned cache_key with query_hmi_screens.

Parameters: `deviceName`?, `projectPath`?, `tiaVersion`?, `hmiTagsPath`?, `instanceId`?

#### `extract_plc_blocks`

Extract and analyze the PLC program blocks of one PLC — either live from the open TIA Portal project (plcName, no export needed) or from a folder of exported Openness XML (blocksPath, typically the 'DATA_Program blocks' folder). Parses block interfaces, SCL/STL code, tag cross-references and call trees, caches the result for 30 minutes of inactivity and returns a summary table of all blocks. Use the returned cache_key with query_plc_blocks to read a block's code, trace a tag or draw the call tree.

Parameters: `plcName`?, `projectPath`?, `tiaVersion`?, `blocksPath`?, `tagsPath`?

#### `find_tags`

Search PLC tags by NAME (case-insensitive substring) across all tag tables. Returns matches with their table, data type, and logical address. Use this instead of list_tag_tables when you only need specific tags (e.g. find_tags('MOTOR')). Accepts either the device name or the PLC-software name as plcName.

Parameters: `query`, `plcName`?, `projectPath`?, `tiaVersion`?

#### `get_block_content`

Export a PLC block to its SIMATIC SD (YAML) representation. Supports all block languages: SCL, LAD, FBD, GRAPH, STL, and Data Blocks.

Parameters: `blockPath`, `projectPath`?, `tiaVersion`?, `raw`?

#### `get_project_status`

Get status and metadata for the active TIA Portal project.

Parameters: `projectPath`?, `tiaVersion`?

#### `get_type_content`

Read one PLC type (UDT/PlcStruct) as a READABLE interface listing (members, data types, start values — same reconstruction as block reads, derived from the export XML so it is timestamp-free and stable). Use list_plc_types to enumerate types and export_plc_type when you need the canonical raw XML (e.g. to prepare an update).

Parameters: `typeName`, `plcName`?, `folderPath`?, `projectPath`?, `tiaVersion`?

#### `list_blocks`

List the blocks of one PLC (or all PLCs): name, type (FC/FB/OB/DB), number, programming language, and path — WITHOUT the block code. Much smaller than browse_project_tree when you only need to find/locate blocks. Accepts either the device name or the PLC-software name as plcName.

Parameters: `plcName`?, `projectPath`?, `tiaVersion`?

#### `list_connections`

List network connections in the TIA Portal project: subnets, PROFINET IO systems, device network interfaces, and IP addresses.

Parameters: `projectPath`?, `tiaVersion`?

#### `list_extraction_cache`

List the TIA Portal extractions currently held in the in-memory cache (each entry's cache_key, whether it's PLC or HMI, and its age). Use this to discover what you can query instantly with query_plc_blocks / query_hmi_screens before re-running a slow extract. Entries expire after 30 minutes of inactivity (each cache hit refreshes them).

Parameters: none

#### `list_plc_types`

List the PLC user types (UDTs / data types) of one PLC (or all PLCs): name and path. Use to discover available user-defined types before referencing them in blocks. Accepts either the device name or the PLC-software name as plcName.

Parameters: `plcName`?, `projectPath`?, `tiaVersion`?

#### `list_plcs`

List every PLC in the project with its device name, PLC-software name, and block/tag-table/type counts. Use this FIRST to discover which PLCs exist and their exact names before calling list_blocks/get_block_content. Note: the device name and PLC-software name often differ; both are accepted by plcName filters.

Parameters: `projectPath`?, `tiaVersion`?

#### `list_tag_tables`

Retrieve all PLC tag tables with their tags and user constants. Returns a JSON array of tag tables.

Parameters: `plcName`?, `projectPath`?, `tiaVersion`?

#### `read_batch`

Run N read operations in ONE call through the persistent TIA worker — version routing, export fallback chain and source reconstruction included. Whitelisted operations (required fields): get_block_content(blockPath — plcName not used, put the PLC in the path like 'PLC_1/FC100'), read_block_interface(blockPath), list_blocks(none), list_tag_tables(none), find_tags(query), search_code(query, optional contextLines), tag_usage(tag). Every item also accepts operationId (required, echoed back), plcName (optional scoping where the op supports it), projectPath, tiaVersion. Operations run sequentially with per-item isolation: each returns status succeeded|failed|omitted + ms + result, and one failure never aborts the rest. Payload caps: each result truncates at 20k chars; once the batch exceeds 150k chars, later items are omitted (re-run with fewer or narrower operations). Max 25 items.

Parameters: `operations`

#### `read_block_interface`

Extract the interface of a PLC block: inputs, outputs, in/out, static, temp, and constant variables with data types, start values, offsets, and comments. Works for FB, FC, OB, and DB blocks (.ap16, .ap18, .ap19, .ap21).

Parameters: `blockPath`, `plcName`?, `projectPath`?, `tiaVersion`?

#### `read_cross_references`

Export TIA Portal cross-reference diagnostics for PLC software. Returns JSON with source objects, referenced objects, locations, access types, reference types, and skip messages. Large projects can return large JSON; use plcName and filter to narrow the result.

Parameters: `projectPath`?, `plcName`?, `filter`?, `tiaVersion`?

#### `read_hardware_config`

Export the hardware configuration and network topology from the TIA Portal project. Returns a JSON document with all devices, their rack modules, network interfaces, IP addresses, PROFINET device names, subnets, and IO systems. Set includeIoDetails=true to additionally report each IO module's absolute addresses and channels (channel logical address, e.g. %I4.0, is derived only from complete aligned evidence). Set includeTagMatches=true (implies includeIoDetails) to match each channel against a PLC's tag tables by EXACT absolute address; supply plcName when the project has more than one PLC. Note: with an explicit plcName, tag matching requires that PLC to be the channel's controller (AddressControllers association); channels without a resolvable controller get no matches. The extended payload is capped (ioDetailsTruncated=true notes the cap). Read-only.

Parameters: `projectPath`?, `tiaVersion`?, `includeIoDetails`?, `includeTagMatches`?, `plcName`?

#### `search_equipment_catalog`

Search the installed TIA Portal hardware catalog for devices, modules, and components. Returns matching catalog entries with type identifiers that can be used with add_network_device. Includes locally installed GSD/HSP packages.

Parameters: `query`, `projectPath`?, `tiaVersion`?

#### `tag_usage`

Find every place a PLC TAG is referenced in block source (no compile needed). Resolves the tag's logical address and ALSO searches its absolute-address forms (English + German STL, e.g. %I301.0 / 'E 301.0'). Each block is exported via a fallback chain (ExportAsDocuments -> Export(FileInfo)), so MOST know-how-protected blocks ARE readable; only truly-unreadable ones are skipped (reported as skippedProtectedCount). For STL, read vs write is classified from the instruction token. For authoritative read/write access (matching TIA's cross-reference editor), or if references are 0/suspiciously few with skippedProtectedCount > 0, escalate to read_cross_references (TIA's COMPILED cross-reference, pierces all protection). Do not call a tag 'unused' while skippedProtectedCount > 0 unless read_cross_references was tried. To make protected blocks fully readable, ask the user for the know-how password and call knowhow_unlock (cached per-project, never asked again).

Parameters: `tag`, `plcName`?, `projectPath`?, `tiaVersion`?

#### `tag_xref`

Authoritative read/write locations for ONE PLC tag, from TIA's COMPILED cross-reference (pierces know-how protection). Returns each referencing block + network + access (Read/Write/ReadWrite). Use this instead of tag_usage when you need EXACT read/write access, when blocks are know-how-protected, or when tag_usage returned suspiciously few references. The project is compiled automatically if needed.

Parameters: `tag`, `plcName`?, `projectPath`?, `tiaVersion`?

### Write to the project (the agent asks first) (34)

Every tool here changes the project, a PLC or the configuration: the agent asks before it calls one.

#### `add_network_device`

Insert a device from the TIA Portal hardware catalog into the project. Requires confirm=true and a safetyToken from preview_add_network_device.

Parameters: `typeIdentifier`, `deviceName`, `deviceItemName`?, `confirm`?, `safetyToken`?, `projectPath`?, `tiaVersion`?

#### `apply_write_batch`

Apply a previewed batch of write operations sequentially, STOPPING on the first failure (later items are skipped; there is no rollback). Requires confirm=true and the single-use safetyToken from preview_write_batch, plus the IDENTICAL ordered operations list: the token rejects any added, removed, or reordered operation, and rejects the batch if the project state changed since the preview. A failed item carries a warning that earlier operations may already have changed state. Valid operations: create_tag, update_tag, delete_tag, create_tag_table, delete_tag_table, create_user_constant, update_user_constant, delete_user_constant, create_block_group, delete_block_group (same required fields as preview_write_batch).

Parameters: `operations`, `confirm`?, `safetyToken`?

#### `archive_project`

Archive the active TIA Portal project. Requires confirm=true and a safetyToken from preview_archive_project. With allowClosedProject=true the .apNN must be closed everywhere (a scoped headless instance archives it; saveBeforeArchive is ignored) and the tool refuses when any running TIA Portal instance holds the project.

#### `retrieve_project`

Retrieve a .zapNN TIA Portal archive into a folder with a scoped headless instance (the retrieved project is closed afterwards). Requires confirm=true and a safetyToken from preview_retrieve_project. Refuses a missing/wrong-extension archive, a non-empty destination, or a destination already holding a same-named project; archives older than the worker's version are retrieved with upgrade.

Parameters: `archiveDirectory`, `archiveName`, `mode`?, `saveBeforeArchive`?, `projectPath`?, `confirm`?, `safetyToken`?, `tiaVersion`?

#### `close_project`

Close the active TIA Portal project and clear this MCP session binding. Requires confirm=true and a safetyToken from preview_close_project.

Parameters: `projectPath`?, `saveBeforeClose`?, `confirm`?, `safetyToken`?, `tiaVersion`?

#### `compile_check`

Invoke TIA Portal compile/check on PLC software and return errors and warnings. Without blockPath, compiles full PLC software. With blockPath, compiles only the specified block.

Parameters: `blockPath`?, `plcName`?, `projectPath`?, `tiaVersion`?

#### `configure_network_device`

Configure network identity and interface properties for a device in the TIA Portal project. Requires confirm=true and a safetyToken from preview_configure_network_device.

Parameters: `deviceName`, `ipAddress`?, `subnetMask`?, `pnDeviceName`?, `subnetName`?, `ioSystemName`?, `confirm`?, `safetyToken`?, `projectPath`?, `tiaVersion`?

#### `create_block_group`

Create a PLC block folder (group). The groupPath must be the FULL deterministic path ending in the NEW group name, e.g. 'PLC_1/Blocks/MyGroup' (root child) or 'PLC_1/Blocks/Parent/MyGroup' (nested); software units work too: 'PLC_1/Units/UnitName/Blocks/MyGroup'. First call WITHOUT confirm is a DRY RUN that verifies the parent exists and the name is free; call again with confirm=true to create.

Parameters: `groupPath`, `confirm`?, `projectPath`?, `tiaVersion`?

#### `create_hmi_screen`

Create an EMPTY screen on a WinCC Unified panel. Requires confirm=true and a safetyToken from preview_create_hmi_screen. The screen is created without any items; item population is not available via Openness, and classic HMI compositions have no Create method (they refuse with an honest error).

#### `create_hmi_tag`

Create an HMI tag on a WinCC Unified panel. Requires confirm=true and a safetyToken from preview_create_hmi_tag. The connection of an external tag must already exist on the panel. No compile is needed afterwards; TIA Portal applies HMI tag changes directly. V16 and classic HMI panels are refused with an honest error.

#### `delete_hmi_screen`

Delete a screen from a WinCC Unified panel (HmiScreenBase.Delete). Requires confirm=true and a safetyToken from preview_delete_hmi_screen. WinCC Unified panels only; classic HMI screens are refused with an honest error. Deleting a screen can leave dangling navigation links; the Openness API cannot list them.

#### `delete_hmi_tag`

Delete an HMI tag from a WinCC Unified panel. Requires confirm=true and a safetyToken from preview_delete_hmi_tag. The screen usage found by the preview is informational, not a block. V16 and classic HMI panels are refused with an honest error.

#### `duplicate_block`

Duplicate a PLC block (native TIA copy: CreateFrom + rename). The copy's name must not exist yet - never replaces; a requested number is disclosed, never claimed (the result reports the actual number); know-how-protected sources refuse. Requires confirm=true and a safetyToken from preview_duplicate_block.

#### `update_hmi_tag`

Update an HMI tag on a WinCC Unified panel. Requires confirm=true and a safetyToken from preview_update_hmi_tag. Rename is not supported (delete and recreate instead). No compile is needed afterwards. V16 and classic HMI panels are refused with an honest error.

#### `create_project`

Create a new TIA Portal project and bind this MCP session to it. Requires confirm=true and a safetyToken from preview_create_project.

Parameters: `projectDirectory`, `projectName`, `author`?, `comment`?, `confirm`?, `safetyToken`?, `tiaVersion`?

#### `create_subnet`

Create a project subnet. networkType is 'Ethernet' or 'Profibus'; highestAddress (0-126) and transmissionSpeed (e.g. 'Baud187500') are PROFIBUS-only and rejected for Ethernet. First call WITHOUT confirm is a DRY RUN that checks the name is free; call again with confirm=true to create.

Parameters: `name`, `networkType`, `highestAddress`?, `transmissionSpeed`?, `confirm`?, `projectPath`?, `tiaVersion`?

#### `create_tag`

Create a PLC tag in an existing tag table. Requires confirm=true and a safetyToken from preview_create_tag.

Parameters: `tableName`, `name`, `dataType`, `plcName`?, `folderPath`?, `logicalAddress`?, `confirm`?, `safetyToken`?, `projectPath`?, `tiaVersion`?

#### `create_tag_table`

Create a PLC tag table. Requires confirm=true and a safetyToken from preview_create_tag_table.

Parameters: `tableName`, `plcName`?, `folderPath`?, `confirm`?, `safetyToken`?, `projectPath`?, `tiaVersion`?

#### `create_user_constant`

Create a PLC user constant in an existing tag table. Requires confirm=true and a safetyToken from preview_create_user_constant.

Parameters: `tableName`, `name`, `dataType`, `value`, `plcName`?, `folderPath`?, `confirm`?, `safetyToken`?, `projectPath`?, `tiaVersion`?

#### `delete_block`

Delete a PLC block from the project. Destructive — requires confirm=true and a safetyToken from preview_delete_block. Use list_blocks first to find the exact block path.

Parameters: `blockPath`, `confirm`?, `safetyToken`?, `projectPath`?, `tiaVersion`?

#### `delete_block_group`

Delete a PLC block folder (group) AND EVERYTHING INSIDE IT (blocks and nested groups — destructive). The groupPath is the full deterministic path of the group, e.g. 'PLC_1/Blocks/MyGroup'. First call WITHOUT confirm is a DRY RUN that reports the blast radius (direct blocks, nested groups, total blocks); call again with confirm=true to delete. Only user-created groups can be deleted.

Parameters: `groupPath`, `confirm`?, `projectPath`?, `tiaVersion`?

#### `delete_subnet`

Delete a project subnet. First call WITHOUT confirm is a DRY RUN that lists the connected devices. A subnet that still has connected nodes is REFUSED unless force=true (their network interfaces then become subnet-less). Call with confirm=true (and force=true if nodes are connected) to delete.

Parameters: `name`, `force`?, `confirm`?, `projectPath`?, `tiaVersion`?

#### `delete_tag`

Delete a PLC tag from an existing tag table. Requires confirm=true and a safetyToken from preview_delete_tag.

Parameters: `tableName`, `name`, `plcName`?, `folderPath`?, `confirm`?, `safetyToken`?, `projectPath`?, `tiaVersion`?

#### `delete_tag_table`

Delete a PLC tag table. The default tag table cannot be deleted. Requires confirm=true and a safetyToken from preview_delete_tag_table.

Parameters: `tableName`, `plcName`?, `folderPath`?, `confirm`?, `safetyToken`?, `projectPath`?, `tiaVersion`?

#### `delete_user_constant`

Delete a PLC user constant from an existing tag table. Requires confirm=true and a safetyToken from preview_delete_user_constant.

Parameters: `tableName`, `name`, `plcName`?, `folderPath`?, `confirm`?, `safetyToken`?, `projectPath`?, `tiaVersion`?

#### `import_hmi_screen`

Import an HMI screen from XML into the TIA Portal project. Requires confirm=true and a safetyToken from preview_import_hmi_screen.

Parameters: `deviceName`, `screenName`, `xmlContent`, `confirm`?, `safetyToken`?, `folderPath`?, `projectPath`?, `tiaVersion`?

#### `knowhow_unlock`

Remove know-how protection from PLC blocks so their source becomes readable, via the official TIA PlcBlockProtectionProvider.Unprotect API. Call this when a read tool (tag_usage / search_code / get_block_content) reports know-how-protected blocks you need to see, OR when the user wants the protected source. Pass the project's know-how PASSWORD — ask the user for it ONCE in chat if not yet known; it is cached per-project on disk (%AppData%/SuperTia) and the env var TIA_KNOWHOW_PASSWORD is also honored, so it is NEVER asked for again. After unlock: formerly-protected blocks are fully readable, and future protected blocks are auto-unlocked silently on read. Returns counts; passwordLikelyIncorrect=true means the password was wrong; passwordRequired=true means none is available yet (ask the user). NOTE: removing protection is a PERMANENT change to the project.

Parameters: `password`?, `plcName`?, `projectPath`?, `tiaVersion`?

#### `open_project`

Open a TIA Portal project and bind this MCP session to it. Requires confirm=true and a safetyToken from preview_open_project.

Parameters: `projectPath`, `confirm`?, `safetyToken`?, `forceRebind`?, `tiaVersion`?

#### `save_project`

Save the active TIA Portal project. Requires confirm=true and a safetyToken from preview_save_project.

Parameters: `projectPath`?, `confirm`?, `safetyToken`?, `tiaVersion`?

#### `save_project_as`

Save the active TIA Portal project to a copy directory. Requires confirm=true and a safetyToken from preview_save_project_as.

Parameters: `targetDirectory`, `targetName`, `projectPath`?, `rebind`?, `confirm`?, `safetyToken`?, `tiaVersion`?

#### `update_block_logic`

Import YAML-formatted SIMATIC SD source to update or create a PLC block. Requires confirm=true and a safetyToken from preview_update_block_logic.

Parameters: `blockPath`, `yamlContent`, `confirm`?, `safetyToken`?, `projectPath`?, `tiaVersion`?

#### `update_subnet`

Update an existing project subnet: rename it (newName) and/or change PROFIBUS settings (highestAddress, transmissionSpeed — rejected for Ethernet subnets). A subnet's network type is fixed at creation. At least one change is required. First call WITHOUT confirm is a DRY RUN that locates the subnet and lists the pending changes; call again with confirm=true to apply.

Parameters: `name`, `newName`?, `highestAddress`?, `transmissionSpeed`?, `confirm`?, `projectPath`?, `tiaVersion`?

#### `update_tag`

Update a PLC tag name, data type, logical address, external access flags, or safety flag. Requires confirm=true and a safetyToken from preview_update_tag.

Parameters: `tableName`, `name`, `plcName`?, `folderPath`?, `newName`?, `dataType`?, `logicalAddress`?, `externalAccessible`?, `externalVisible`?, `externalWritable`?, `isSafety`?, `confirm`?, `safetyToken`?, `projectPath`?, `tiaVersion`?

#### `update_type_content`

Update an EXISTING PLC type (UDT) from a TIA type export XML. UPDATE-ONLY — two guards refuse before anything is written: (1) the type must already exist (create types in TIA Portal), (2) the XML's declared <Name> must equal typeName (prevents accidentally creating a different type). Workflow: export_plc_type -> edit the XML -> pass it here with confirm=true. Blocks that use the type need recompiling afterward (compile_check).

Parameters: `typeName`, `xmlContent`, `confirm`?, `plcName`?, `folderPath`?, `projectPath`?, `tiaVersion`?

#### `update_user_constant`

Update a PLC user constant data type or value. Requires confirm=true and a safetyToken from preview_update_user_constant.

Parameters: `tableName`, `name`, `plcName`?, `folderPath`?, `dataType`?, `value`?, `confirm`?, `safetyToken`?, `projectPath`?, `tiaVersion`?

### Previews of writes (26)

#### `preview_add_network_device`

Preview adding a device from the hardware catalog and return a short-lived safetyToken. Pass the token to add_network_device after reviewing the preview.

Parameters: `typeIdentifier`, `deviceName`, `deviceItemName`?, `projectPath`?, `tiaVersion`?

#### `preview_archive_project`

Preview archiving the active TIA Portal project and return a short-lived safetyToken. Pass the token to archive_project after reviewing the preview. Warns when the project has unsaved changes (saveBeforeArchive semantics) and refuses honestly when no TIA Portal instance is running unless allowClosedProject=true.

#### `preview_retrieve_project`

Preview retrieving a .zapNN TIA Portal archive into a folder and return a short-lived safetyToken. A scoped headless instance performs the retrieve and closes the project afterwards; the .zap must not be open anywhere and the destination folder must be fresh.

#### `list_global_library`

List the type entries of a global library (.alNN), read-only: name, comment, author, guid, versions per type and the master-copy folders. Opens read-only; V16 libraries open with upgrade on newer workers.

Parameters: `archiveDirectory`, `archiveName`, `mode`?, `saveBeforeArchive`?, `projectPath`?, `tiaVersion`?

#### `preview_close_project`

Preview closing the active TIA Portal project and return a short-lived safetyToken. Pass the token to close_project after reviewing the preview.

Parameters: `projectPath`?, `saveBeforeClose`?, `tiaVersion`?

#### `preview_configure_network_device`

Preview network identity/interface changes for a device and return a short-lived safetyToken. Pass the token to configure_network_device after reviewing the preview.

Parameters: `deviceName`, `ipAddress`?, `subnetMask`?, `pnDeviceName`?, `subnetName`?, `ioSystemName`?, `projectPath`?, `tiaVersion`?

#### `preview_create_project`

Preview creating a new TIA Portal project and return a short-lived safetyToken. Pass the token to create_project after reviewing the preview.

Parameters: `projectDirectory`, `projectName`, `author`?, `comment`?

#### `preview_create_tag`

Preview creating a PLC tag and return a short-lived safetyToken. Pass the token to create_tag after reviewing the preview.

Parameters: `tableName`, `name`, `dataType`, `plcName`?, `folderPath`?, `logicalAddress`?, `projectPath`?, `tiaVersion`?

#### `preview_create_tag_table`

Preview creating a PLC tag table and return a short-lived safetyToken. Pass the token to create_tag_table after reviewing the preview.

Parameters: `tableName`, `plcName`?, `folderPath`?, `projectPath`?, `tiaVersion`?

#### `preview_create_user_constant`

Preview creating a PLC user constant and return a short-lived safetyToken. Pass the token to create_user_constant after reviewing the preview.

Parameters: `tableName`, `name`, `dataType`, `value`, `plcName`?, `folderPath`?, `projectPath`?, `tiaVersion`?

#### `preview_delete_block`

Preview deleting a PLC block and return a short-lived safetyToken. Shows the block's current content (what will be removed). Pass the token to delete_block after reviewing.

Parameters: `blockPath`, `projectPath`?, `tiaVersion`?

#### `preview_delete_tag`

Preview deleting a PLC tag and return a short-lived safetyToken. Pass the token to delete_tag after reviewing the preview.

Parameters: `tableName`, `name`, `plcName`?, `folderPath`?, `projectPath`?, `tiaVersion`?

#### `preview_delete_tag_table`

Preview deleting a PLC tag table and return a short-lived safetyToken. Pass the token to delete_tag_table after reviewing the preview.

Parameters: `tableName`, `plcName`?, `folderPath`?, `projectPath`?, `tiaVersion`?

#### `preview_delete_user_constant`

Preview deleting a PLC user constant and return a short-lived safetyToken. Pass the token to delete_user_constant after reviewing the preview.

Parameters: `tableName`, `name`, `plcName`?, `folderPath`?, `projectPath`?, `tiaVersion`?

#### `preview_create_hmi_screen`

Preview creating an EMPTY screen on a WinCC Unified panel and return a short-lived safetyToken. The screen is created without any items; item population is not available via Openness. Pass the token to create_hmi_screen after reviewing the preview.

#### `preview_create_hmi_tag`

Preview creating an HMI tag on a WinCC Unified panel and return a short-lived safetyToken. External tag: pass connection (a connection of the panel, see list_hmi_tags), plcTag (the PLC tag name), optional address and acquisitionCycle/acquisitionMode - the HMI data type then follows from the PLC tag and cannot be set on its own. Internal tag: omit connection (or pass '<Internal tag>'), pass dataType, optional scope ('Session'/'System'). Pass the token to create_hmi_tag after reviewing the preview.

#### `preview_delete_hmi_screen`

Preview deleting a screen from a WinCC Unified panel and return a short-lived safetyToken. No usage check is possible via the Openness API: references from other screens (navigation buttons, faceplates, screen chains) are not enumerable - check them in TIA Portal before confirming. Pass the token to delete_hmi_screen.

#### `preview_delete_hmi_tag`

Preview deleting an HMI tag from a WinCC Unified panel and return a short-lived safetyToken. The preview scans the panel's screens for items that bind or animate on the tag (direct bindings only - script-driven use is invisible to this check) and reports where the tag is used. Usage does not block the delete; review it, then confirm. Pass the token to delete_hmi_tag.

#### `preview_duplicate_block`

Preview duplicating a PLC block (a native TIA copy: CreateFrom + rename) and return a short-lived safetyToken. The copy's name must not exist yet - duplicate_block never replaces an existing block. Know-how-protected sources refuse. Pass the token to duplicate_block after reviewing.

#### `preview_update_hmi_tag`

Preview updating an HMI tag on a WinCC Unified panel and return a short-lived safetyToken. Only the attributes you pass change; the preview shows the tag's current state. Setting only what a Unified tag allows: connection first, then access mode and PLC tag (external) or data type and scope (internal); the scope of an external tag and the acquisition of an internal tag cannot be set, and clearing an existing address may be refused by TIA Portal. Pass the token to update_hmi_tag after reviewing the preview.

#### `preview_import_hmi_screen`

Preview importing an HMI screen and return a short-lived safetyToken. The preview shows the diff between the current screen (if it exists) and the new XML content. Pass the token to import_hmi_screen after reviewing the preview.

Parameters: `deviceName`, `screenName`, `xmlContent`, `folderPath`?, `projectPath`?, `tiaVersion`?

#### `preview_open_project`

Preview opening a TIA Portal project and return a short-lived safetyToken. Pass the token to open_project after reviewing the preview.

Parameters: `projectPath`, `forceRebind`?

#### `preview_save_project`

Preview saving the active TIA Portal project and return a short-lived safetyToken. Pass the token to save_project after reviewing the preview.

Parameters: `projectPath`?, `tiaVersion`?

#### `preview_save_project_as`

Preview saving the active TIA Portal project to a copy and return a short-lived safetyToken. Pass the token to save_project_as after reviewing the preview.

Parameters: `targetDirectory`, `targetName`, `projectPath`?, `rebind`?, `tiaVersion`?

#### `preview_update_block_logic`

Preview a PLC block update and return a short-lived safetyToken. Pass the token to update_block_logic after reviewing the diff.

Parameters: `blockPath`, `yamlContent`, `projectPath`?, `tiaVersion`?

#### `preview_update_tag`

Preview updating a PLC tag and return a short-lived safetyToken. Pass the token to update_tag after reviewing the preview.

Parameters: `tableName`, `name`, `plcName`?, `folderPath`?, `newName`?, `dataType`?, `logicalAddress`?, `externalAccessible`?, `externalVisible`?, `externalWritable`?, `isSafety`?, `projectPath`?, `tiaVersion`?

#### `preview_update_user_constant`

Preview updating a PLC user constant and return a short-lived safetyToken. Pass the token to update_user_constant after reviewing the preview.

Parameters: `tableName`, `name`, `plcName`?, `folderPath`?, `dataType`?, `value`?, `projectPath`?, `tiaVersion`?

#### `preview_write_batch`

Preview up to 10 write operations in ONE call and return ONE batch-level safetyToken bound to the exact ordered operation list and the combined current state of everything it touches. The token is single-use and expires after 10 minutes; pass it to apply_write_batch with the IDENTICAL operations list. Each item's preview reuses the operation's own dry-run path (tag ops: the current tag tables; block groups: the worker dry run). All operations must target the same project. Valid operations (parentheses list required fields): create_tag (tableName, name, dataType), update_tag (tableName, name), delete_tag (tableName, name), create_tag_table (tableName), delete_tag_table (tableName), create_user_constant (tableName, name, dataType, value), update_user_constant (tableName, name), delete_user_constant (tableName, name), create_block_group (groupPath), delete_block_group (groupPath). NOT batchable (use their own tools with their own previews/tokens): update_block_logic, update_type_content, create_subnet, update_subnet, delete_subnet, start_plc, stop_plc.

Parameters: `operations`

### PLCs: download, start and stop (the agent asks first) (3)

Every tool here changes the project, a PLC or the configuration: the agent asks before it calls one.

#### `download_plcs`

Download (push) the PLC program to one, several, or ALL PLCs of a project — the batch replacement for per-PLC manual downloads (a 14-24 PLC carousel project updates in ONE call). confirm=false (default) = READ-ONLY readiness preview per PLC: download provider, connection config, uncompiled blocks (named), PG/PC routes. confirm=true = downloads sequentially, one result per PLC, continues past failures, summary at the end. Options mirror the TIA download dialog (defaults: keep actual values, stop before, start after, consistent blocks only; active tests are NOT cancelled unless abortActiveTests=true). Only PLCs — HMI panels cannot be downloaded via Openness (use TIA's UI 'Download all devices' for panels).

Parameters: `plcNames`?, `tiaVersion`?, `confirm`?, `keepActualValues`?, `startAfterDownload`?, `stopBeforeDownload`?, `consistentBlocksOnly`?, `abortActiveTests`?, `password`?, `pgPcInterface`?, `autoCompile`?, `downloadScope`?, `valueProtect`?

#### `start_plc`

Start the PLC: transition the target CPU to RUN (runtime-mutating — changes the physical CPU state, not the project). First call WITHOUT confirm returns a DRY RUN: the PLC's current operating state and what would happen. Call again with confirm=true to execute the start. The PLC must be reachable/online (configured target) or the call fails.

Parameters: `plcName`?, `confirm`?, `projectPath`?, `tiaVersion`?

#### `stop_plc`

Stop the PLC: transition the target CPU to STOP (runtime-mutating — changes the physical CPU state, not the project). First call WITHOUT confirm returns a DRY RUN: the PLC's current operating state and what would happen. Call again with confirm=true to execute the stop. The PLC must be reachable/online (configured target) or the call fails.

Parameters: `plcName`?, `confirm`?, `projectPath`?, `tiaVersion`?

### Analysis of what was extracted (7)

#### `call_graph`

Callers and callees of ONE PLC block, from TIA's COMPILED cross-reference (pierces know-how protection). Returns the blocks that call/are-called-by the target, with reference type and location. More authoritative than search_code for call structure. The project is compiled automatically if needed.

Parameters: `block`, `plcName`?, `projectPath`?, `tiaVersion`?

#### `coverage_gap`

Commissioning gap analysis between a cached PLC extraction and a cached HMI extraction. Pass the plc_cache_key (from extract_plc_blocks) and the hmi_cache_key (from extract_hmi_screens). Reports tags bound in both, PLC tags with NO HMI binding (signals the operator can't see or control), and HMI-referenced tags absent from the PLC (possible stale/orphan references). Use it during commissioning to find missing HMI bindings or dead tag references.

Parameters: `plcCacheKey`, `hmiCacheKey`

#### `hmi_tag_trace`

Trace HMI screen elements → PLC tags → block code in one call. For each screen element bound to a PLC tag (direct tag binding or animation), resolves the block/line references to that tag. Answers 'which button writes which tag, and where is that tag used in the PLC code'. Requires the HMI elements to have tag bindings (buttons driven by scripts return none). Pass plcName to scope the block search to one PLC for speed.

Parameters: `deviceName`?, `screenName`?, `plcName`?, `projectPath`?, `tiaVersion`?

#### `query_hmi_screens`

Query a CACHED HMI extraction for instant follow-ups — no re-parse. After extract_hmi_screens returns a cache_key, pass it here with detail='summary' (stats), 'navigation' (screen -> target map), 'screens' (all screens with element counts), 'orphans' (screens with no inbound navigation), 'screen' + screen name (elements, tag bindings hmi -> plc, events, navigation), 'tag' + tag name (which screens use the PLC tag + connection/data type) or 'mermaid' + optional root screen (navigation graph as a Mermaid flowchart). Use this instead of re-running extract_hmi_screens for any question about an already-extracted HMI.

Parameters: `cacheKey`, `detail`, `name`?

#### `query_plc_blocks`

Query a CACHED PLC extraction for instant follow-ups — no XML re-parse. After extract_plc_blocks returns a cache_key, pass it here with detail='summary' (stats), 'call_tree' (caller -> callees map), 'dead_code' (FB/FC blocks with zero callers), 'block' + name (full reconstructed code + interface + calls), 'calls' / 'callers' + block name, 'tag' + tag name (every block that uses the tag), 'search' + term (free-text grep across all reconstructed block code), 'path' + block name (call chain from an entry OB down to the block), 'mermaid' + optional root block (call graph as a Mermaid flowchart) or 'cycles' (mutually-recursive block groups). Use this instead of re-running extract_plc_blocks for any question about an already-extracted PLC.

Parameters: `cacheKey`, `detail`, `name`?

#### `search_code`

Full-text search across PLC block SOURCE CODE (like grep for the PLC program). Answers 'where is X used', 'find the stop logic', 'who writes this address' in ONE call instead of reading blocks one by one. Returns matches with block, line number, the line, and surrounding context. Know-how-protected blocks cannot be searched (reported as skipped). Scope to one PLC with plcName for speed on large projects.

Parameters: `query`, `plcName`?, `ignoreCase`?, `contextLines`?, `projectPath`?, `tiaVersion`?

#### `trace_tag`

Trace a single tag across BOTH a cached PLC extraction and a cached HMI extraction — connect the HMI UI to the PLC logic. Pass the plc_cache_key (from extract_plc_blocks), the hmi_cache_key (from extract_hmi_screens) and the tag name. Returns where the tag is used in PLC blocks (address, data type) AND displayed/controlled on HMI screens (connection). Use this to answer 'which HMI element drives this PLC tag' or 'where is this button's tag used in the code'.

Parameters: `plcCacheKey`, `hmiCacheKey`, `tag`

### The roll-out (TiaMerge) (17)

#### `merge_action`

One step of the roll-out window, with arguments as a JSON object (for example {"plc": "PLF-01A-PLC"}). action is one of the steps that change no project: the PLC window: win.search, win.select_project, win.status, win.set_copy_kind, win.tick_family, win.read_everything, win.pick, win.next, win.back, win.toggle_target, win.toggle_object, win.set_value_checked, win.always_keep, win.switch_source, win.always_leave_out, win.copy_again_from_now_on, win.copy_confirmation, win.new_copy, win.undo_last_confirmation, win.show_undo, win.select_record, win.toggle_undo_plc, win.undo_confirmation, win.history, win.show_grid, win.grid_also_same, win.grid_square, win.grid_column, win.open_settings, win.move_plc, win.rename_group, win.new_group, win.remove_group, win.toggle_protected, win.save_groups, win.save_own_values, win.skip_own_values, win.save_settings, win.reload_settings; the HMI window: hmi.search, hmi.select_project, hmi.status, hmi.set_copy_kind, hmi.pick, hmi.next, hmi.back, hmi.toggle_target, hmi.toggle_tag, hmi.copy_confirmation, hmi.new_copy, hmi.undo_last_confirmation, hmi.show_undo, hmi.select_record, hmi.toggle_undo_hmi, hmi.undo_confirmation, hmi.history; the readings that take long: win.read, win.read_again, win.check_saved, hmi.read, hmi.read_again, hmi.check_saved (they return a job: poll merge_job_status). The copies and undos (win.copy, win.undo, win.undo_last, hmi.copy, hmi.undo, hmi.undo_last) are refused here: use merge_copy, merge_undo, merge_hmi_copy, merge_hmi_undo, merge_job_stop. The roll-out engine never saves the project in TIA Portal and never downloads to a PLC. The project must be saved in TIA Portal before a copy: close it without saving to undo everything.

Parameters: `action`, `arguments`?, `tiaVersion`?

#### `merge_copy`

The window's 'Copy to N PLCs': carries out what the review shows (win.next, the ticks through merge_action) after the user approved. Backs up, copies, compiles and checks every PLC; job.stop (merge_job_stop) stops after the current PLC. Needs yes = true. The roll-out engine never saves the project in TIA Portal and never downloads to a PLC. The project must be saved in TIA Portal before a copy: close it without saving to undo everything.

Parameters: `yes`?, `tiaVersion`?, `waitSeconds`?

#### `merge_diff`

The roll-out's diff: without source every PLC against the majority of its group; with source that PLC against targets. STL by network and statement id, SCL by line, DB and UDT start values, tags and constants by name; protected objects are shown, never counted. Writes reports (Markdown and JSON) under the project's state folder; code 1 means differences were found. Reads only. The roll-out engine never saves the project in TIA Portal and never downloads to a PLC. The project must be saved in TIA Portal before a copy: close it without saving to undo everything.

Parameters: `source`?, `targets`?, `family`?, `snapshot`?, `out`?, `projectPath`?, `tiaVersion`?, `waitSeconds`?

#### `merge_earlier`

The earlier copies in the open project (plans, backups, which PLCs can still be undone, interrupted ones), as JSON. Reads the state folder only. The roll-out engine never saves the project in TIA Portal and never downloads to a PLC. The project must be saved in TIA Portal before a copy: close it without saving to undo everything.

Parameters: `kind`?, `tiaVersion`?

#### `merge_grid`

'All PLCs next to each other': every object of one PLC group against every PLC of the group, from the last reading (a column per PLC, a row per object, a square per PLC with its kind Common, Other, Newest, Missing, Unreadable). Needs a reading (win.read through merge_action); nothing is written. The roll-out engine never saves the project in TIA Portal and never downloads to a PLC. The project must be saved in TIA Portal before a copy: close it without saving to undo everything.

Parameters: `family`?, `tiaVersion`?

#### `merge_hmi_copy`

The HMI window's copy: copies the tags of the panel with the change to the ticked panels (hmi.next, the ticks through merge_action) after the user approved. Re-checks every panel, journals, writes, reads back; a panel that fails is put back; merge_job_stop stops after the current panel. Connections are never changed and no tag is deleted. Needs yes = true. The roll-out engine never saves the project in TIA Portal and never downloads to a PLC. The project must be saved in TIA Portal before a copy: close it without saving to undo everything.

Parameters: `yes`?, `tiaVersion`?, `waitSeconds`?

#### `merge_hmi_undo`

Undoes a copy of HMI tags: without planId the copy just made; with planId an earlier copy on the given panels (or all that can still be undone). Needs yes = true after the user approved. The roll-out engine never saves the project in TIA Portal and never downloads to a PLC. The project must be saved in TIA Portal before a copy: close it without saving to undo everything.

Parameters: `yes`?, `planId`?, `hmi`?, `tiaVersion`?, `waitSeconds`?

#### `merge_init`

Sets the open project up for the roll-out (its init command): writes its settings from the PLC groups (--family name=pattern on the PLC software name) and the objects that are never written (--protect family:object). The settings go to the project's own folder under %LOCALAPPDATA%\SuperTia\rollout; the project itself is not changed. Nothing is proposed for --protect: look at the grid (merge_grid) for the objects with each PLC's own values. Returns a job; merge_job_status gives the lines (which PLC came in which group). The roll-out engine never saves the project in TIA Portal and never downloads to a PLC. The project must be saved in TIA Portal before a copy: close it without saving to undo everything.

Parameters: `families`?, `protect`?, `force`?, `projectPath`?, `tiaVersion`?, `waitSeconds`?

#### `merge_job_status`

The progress and the result of a roll-out job (merge_list, merge_init, merge_snapshot, merge_diff, merge_plan, merge_sync, merge_rollback, merge_copy, merge_undo, merge_hmi_copy, merge_hmi_undo, and the reading actions through merge_action): the lines after the cursor, state running | done | failed | stopped, and when it ended the result (the screen, or the command's output and code; a refusal says its reason). Call with after = cursor of the last answer until the state is no longer running.

Parameters: `id`, `after`?, `tiaVersion`?

#### `merge_job_stop`

Stops a running copy after the PLC or panel it is working on (the 'Stop after this PLC' of the roll-out); the rest is not touched and the result names it. A job that did not start yet is cancelled. Never stops in the middle of a PLC.

Parameters: `id`, `tiaVersion`?

#### `merge_list`

The open TIA Portal project and every PLC with its group, object counts and whether the project has unsaved changes (the roll-out's list command; reads only). Returns a job; merge_job_status gives the lines and code. The roll-out engine never saves the project in TIA Portal and never downloads to a PLC. The project must be saved in TIA Portal before a copy: close it without saving to undo everything.

Parameters: `projectPath`?, `tiaVersion`?, `waitSeconds`?

#### `merge_plan`

The roll-out's plan: writes the plan file for the other PLCs of the source's group with every operation, warning and problem (reads only). code 2 means the plan has problems; warnings marked 'needs your acceptance' need acceptOverwriteWarnings on sync. The plan's id is in the result (planFile). The roll-out engine never saves the project in TIA Portal and never downloads to a PLC. The project must be saved in TIA Portal before a copy: close it without saving to undo everything.

Parameters: `source`, `targets`?, `only`?, `family`?, `snapshot`?, `out`?, `skipSame`?, `projectPath`?, `tiaVersion`?, `waitSeconds`?

#### `merge_rollback`

Restores PLCs from the backups of a sync (the roll-out's rollback): PLCs changed after the sync are left alone and named unless force is set. Needs yes = true after the user approved. The roll-out engine never saves the project in TIA Portal and never downloads to a PLC. The project must be saved in TIA Portal before a copy: close it without saving to undo everything.

Parameters: `planFile`, `plc`?, `all`?, `yes`?, `force`?, `projectPath`?, `tiaVersion`?, `waitSeconds`?

#### `merge_snapshot`

Reads every object of every PLC of the groups into the project's state folder (the roll-out's snapshot), so that merge_diff and merge_plan can compare without reading again (about 3 minutes per PLC group; a re-read takes over what an earlier reading has). Nothing is changed in the project. Returns a job; merge_job_status gives its lines, the first of which names the folder of the reading (Snapshot: ...). The roll-out engine never saves the project in TIA Portal and never downloads to a PLC. The project must be saved in TIA Portal before a copy: close it without saving to undo everything.

Parameters: `family`?, `plc`?, `full`?, `out`?, `projectPath`?, `tiaVersion`?, `waitSeconds`?

#### `merge_status`

The current screen of the roll-out window (PLCs) for the open project, as JSON: state (Start, Reading, Pick, Review, Copying, Result, Undo, Grid, Settings), the project, the settings, the messages, and what the screen shows (candidates, objects to copy with ticks, target PLCs, the result). Start here. The roll-out engine never saves the project in TIA Portal and never downloads to a PLC. The project must be saved in TIA Portal before a copy: close it without saving to undo everything.

Parameters: `projectPath`?, `tiaVersion`?

#### `merge_sync`

Carries out a plan file (the roll-out's sync): checks nothing changed since the plan, backs up every object it replaces, copies the way TIA Portal copies, compiles and checks every PLC; a PLC that gets compile errors is restored at once. Needs yes = true after the user approved the plan. The roll-out engine never saves the project in TIA Portal and never downloads to a PLC. The project must be saved in TIA Portal before a copy: close it without saving to undo everything.

Parameters: `planFile`, `yes`?, `acceptOverwriteWarnings`?, `allowUnsaved`?, `noCompile`?, `projectPath`?, `tiaVersion`?, `waitSeconds`?

#### `merge_undo`

Undoes a copy of PLCs: without planId the copy that was just made (every PLC it updated); with planId an earlier copy on the given PLCs (or all that can still be undone). Needs yes = true after the user approved. The roll-out engine never saves the project in TIA Portal and never downloads to a PLC. The project must be saved in TIA Portal before a copy: close it without saving to undo everything.

Parameters: `yes`?, `planId`?, `plc`?, `tiaVersion`?, `waitSeconds`?

## The agents

| Agent | What it does |
|---|---|
| `build` (the default) | Does the work: reads and writes the project through the tools, and asks before every write. |
| `guide` | Read-only TIA Portal instructor: explores the open project and gives step-by-step instructions to apply by hand. Writes nothing. |
| `review` | Codes and reviews: does the work of `build` and appends an IEC 61131-3 review to every response that shows code. |

## The commands

In the chat, with `/`:

| Command | What it does |
|---|---|
| `/tia-scan` | Looks for the projects TIA Portal has open and binds the session to one of them. |
| `/tia-guide` | Switches to the Guide agent for this session. |
| `/tia-review` | Switches to the Review agent for this session. |
| `/tia-build` | Switches back to the build agent. |
| `/tia-rollout` | Starts the roll-out: puts the software of one PLC on the other PLCs of its group. |
| `/tia-download` | Starts the batch download to the PLCs. |

## The skills

Playbooks the agent loads when a request calls for them (bundled, listed with the `skills` tool):

| Skill | For |
|---|---|
| `navigation` | Any request to explore or find things in a project: the discovery workflow. |
| `guide-mode` | Guide mode: step-by-step instructions with read-only tools. |
| `code-explain` | Understanding, interpreting or reviewing PLC code the user did not write. |
| `code-review-mode` | Review mode: every block answer against IEC 61131-3. |
| `call-graph` | Call trees, block dependencies, tag usage graphs as Mermaid diagrams. |
| `batch-operations` | A change across many blocks or PLCs: preview before apply, with progress. |
| `documentation` | Documenting code: block headers, tag comments, functional descriptions. |
| `hmi-design` | HMI screens, faceplates, alarms, trends for WinCC Unified and Comfort. |
| `troubleshoot` | A fault, an alarm or anything broken in the project. |
