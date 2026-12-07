# Inventory: `D:\Tools\tia-portal-mcp` (TIA Portal Openness MCP server)

> Recon-only inventory produced 2026-12-03 for the Super Tia merge. Source repo was **read-only** throughout (no build/run/modify). Working tree was clean on branch `main` at commit `fb814a9`.
> Every claim cites `file:line` relative to `D:\Tools\tia-portal-mcp\`. Paths are Windows-style.
> Companion doc read (read-only): `D:\Tools\tia-agent\docs\TIA_OPENNESS_FIXES.md` (615 lines; C#-relevant sections are §1–§12, §14, §17 and the learnings table).

---

## 0. Headline numbers

| Item | Value | Evidence |
|---|---|---|
| MCP tools registered (`[McpServerTool(Name=...)]`) | **81** | grep `\[McpServerTool(\(\|\]\|,\)` over `TiaMcpServer/` → 81 lines; `Program.cs:108` `WithToolsFromAssembly()` |
| `[McpServerToolType]` classes | 43 (in 42 files) | grep `\[McpServerToolType` |
| Mutating (write) tools | **30** (+ `compile_check`, which mutates compiled state but is ungated) | §4 |
| Tools with preview → `safetyToken` flow | 20 apply tools, each paired with a `preview_*` (40 tools) | §4 |
| Worker RPC methods (V21 worker switch) | **58** (52 in the V16 build) | `TiaMcpServer.OpennessWorker\Program.cs:76-139` |
| Test files / test methods | 49 files; 381 `[Fact]` + 42 `[Theory]` = 423 methods | §6 |
| README claims | "61 tools" (line 7) and "42 tools" (line 193) — both stale | `README.md` |

---

## 1. Solution layout

### 1.1 Solution

- `TiaMcpServer.sln` — 6 projects (`TiaMcpServer.sln:6-17`), VS 17 format, configs Debug/Release × Any CPU/x64/x86 (x64/x86 map to Any CPU).
- `global.json` — SDK `8.0.400`, `rollForward: latestMajor` (`global.json:2-5`). NOTE: `latestMajor` lets a .NET 9/10 SDK build it; the README says "prefer .NET SDK 8".
- `Directory.Build.props` — sets only two defaults (`Directory.Build.props:3-4`):
  - `TiaPortalV21Dir` = `C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48`
  - `TiaPortalV18Dir` = `C:\Program Files\Siemens\Automation\Portal V18\PublicAPI\V18` (defined but **never referenced by any csproj** — the Legacy csproj hardcodes its HintPath instead).
- Repo-root AI-instruction files: `AGENTS.md`, `CLAUDE.md`, `GEMINI.md` (identical: a "graphify" knowledge-graph workflow, `graphify-out/`). Not product code.

### 1.2 Projects

| Project | csproj | TFM | Output | AssemblyName | Notes |
|---|---|---|---|---|---|
| **Host** | `TiaMcpServer\TiaMcpServer.csproj` | net8.0 | Exe (`PackAsTool`, `ToolCommandName=tia-mcp`, `PackageId=TiaMcpServer`) | `TiaMcpServer` | `ModelContextProtocol 1.2.0`, `Microsoft.Extensions.Hosting 8.0.0`; refs Contracts. Custom MSBuild targets `BuildOpennessWorker` (BeforeBuild), `CopyOpennessWorker` (AfterBuild → `$(OutputPath)openness-worker\`), `CopyOpennessWorkerToPublish`, `PackOpennessWorker` — **all four build/copy only the V21 `TiaMcpServer.OpennessWorker` project** (`TiaMcpServer.csproj:26-60`). Excludes `Siemens.Engineering*.dll` from the copy. |
| **Contracts** | `TiaMcpServer.Contracts\TiaMcpServer.Contracts.csproj` | netstandard2.0 | Library | default | `LangVersion=latest`; no package refs. Shared by host + all 3 workers. Contains `WorkerRequest.cs` (179 lines, 70+ fields), `WorkerResponse.cs`, all `*Info.cs` DTOs, pure helpers (`BlockAddress`, `CatalogTypeIdentifier`, `CrossReferenceFilterNames`, `ArchiveModeNames`, `ProjectSessionBinding`, `IoTagIndex`, `IoLogicalAddressFormatter`, …). |
| **V21 worker** | `TiaMcpServer.OpennessWorker\TiaMcpServer.OpennessWorker.csproj` | net48 | Exe | `TiaMcpServer.OpennessWorker` | `System.Text.Json 10.0.4`. Siemens refs via `HintPath=$(TiaOpennessReferenceDir)\Siemens.Engineering.Base.dll` and `…Step7.dll`, `Private=False`, `ExcludeAssets=runtime` (`:21-31`). `TiaOpennessReferenceDir` = `ref\` stubs **unless** `$(TiaPortalV21Dir)\Siemens.Engineering.Base.dll` AND `…Step7.dll` both exist (`:8-12`). `ValidateTiaOpennessReferences` target prints the chosen dir and errors if missing (`:33-38`). |
| **Legacy worker (V17–V20)** | `TiaMcpServer.OpennessWorker.Legacy\…Legacy.csproj` | net48 | Exe | `TiaMcpServer.OpennessWorker.Legacy` | `RootNamespace=TiaMcpServer.OpennessWorker`; `DefineConstants=LEGACY_TIA` (`:8-10`). **Hardcoded** `HintPath=C:\Program Files\Siemens\Automation\Portal V18\PublicAPI\V18\Siemens.Engineering.dll` (single DLL, `:20-24`) — no stub fallback, no property override. Link-compiles **all** `..\TiaMcpServer.OpennessWorker\**\*.cs` (`:29`). |
| **V16 worker** | `TiaMcpServer.OpennessWorker.V16\…V16.csproj` | net48 | Exe | `TiaMcpServer.OpennessWorker.V16` | `DefineConstants=LEGACY_TIA;LEGACY_TIA_V16` (`:10`). **Hardcoded** `HintPath=…\Portal V16\PublicAPI\V16\Siemens.Engineering.dll` (`:21`). Link-compiles the worker sources **excluding** `Openness\CrossReferenceReader.cs`, `Openness\EquipmentCatalogSearcher.cs`, `Openness\NetworkDeviceManager.cs` (`:29-33`). `NetworkDeviceManager.cs` **does not exist** (dangling exclude); `NetworkDeviceCreator.cs`/`NetworkDeviceConfigurator.cs` **are** compiled into V16 even though their Program.cs handlers are `#if !LEGACY_TIA_V16`. |
| **Tests** | `TiaMcpServer.Tests\TiaMcpServer.Tests.csproj` | net8.0 | Library (`IsPackable=false`) | — | `Microsoft.NET.Test.Sdk 17.10.0`, `ModelContextProtocol 1.2.0`, `xunit 2.9.0`, `xunit.runner.visualstudio 2.8.2`, `coverlet.collector 6.0.2`. Refs Contracts; link-compiles ~40 Siemens-free source files from host/worker (see §6). |

### 1.3 How Siemens Openness DLLs are referenced

- **Compile time (V21 worker):** `HintPath` to either the real install (`TiaPortalV21Dir`, property or env var) or compile-time stubs in `ref\Siemens.Engineering.Base.dll` + `ref\Siemens.Engineering.Step7.dll` (2 files, fallback-only). Force stubs: `/p:UseTiaPortalReferenceStubs=true` (`README.md:77-81`).
- **Compile time (Legacy/V16):** hardcoded HintPath to the V18 / V16 `Siemens.Engineering.dll`. Building the full `.sln` on a machine without **both** V16 and V18 installed will fail for those two projects (no stub fallback).
- **Runtime (worker):** `AssemblyResolver.Register()` in the worker's static ctor (`TiaMcpServer.OpennessWorker\Program.cs:19-22`) hooks `AppDomain.AssemblyResolve` for `Siemens.Engineering*` and loads from `TiaVersionDetector.DetectedInstalledVersion(preferred).DllDirectory` — split DLLs by name for V21+ (`AssemblyResolver.cs:60-70`), single cached `Siemens.Engineering.dll` for V16–V19 (`:72-113`). In the Legacy/V16 builds the DLL dir is a **compile-time constant** (`:86-91`), not the detected one.
- **Runtime (host):** `TiaMcpServer\Program.cs:13-89` also registers an `AssemblyResolve` for `Siemens.Engineering*` probing the registry for V21/19/18/16. The host never references Siemens types, so this is dead/defensive code (probably a leftover from a single-process design).
- **DLL discovery chain** (`TiaVersionDetector.cs:133-181`, per version in `{21,19,18,16}`): env `TiaPortalV{XX}Dir` → registry `HKLM\SOFTWARE\Siemens\Automation\InstalledApps\Totally Integrated Automation Portal V{XX}` `INSTALLPATH` → `HKLM\SOFTWARE\Siemens\Automation\_InstalledSoftware\TIAP\{XX}.0` `Path` (both views, 64 then 32) → hardcoded `C:\Program Files\Siemens\Automation\Portal V{XX}`. Then `PublicAPI\V{XX}\net48` (V21+) or `PublicAPI\V{XX}` (`:240-290`). Also detects running `Siemens.TIA.Portal*` / `Siemens.Simulation*` processes by regex `Portal\s+V(\d+)` on the exe path (`:49-114`).

### 1.4 Build / test / run commands (quoted from README — NOT executed)

```powershell
dotnet restore TiaMcpServer.sln
dotnet build TiaMcpServer.sln -m:1                      # README.md:122-123 (-m:1 avoids duplicate parallel worker builds)
dotnet build TiaMcpServer.sln -m:1 /p:UseTiaPortalReferenceStubs=true     # README.md:80 (CI/no TIA installed)
dotnet build TiaMcpServer.sln -m:1 /p:UseTiaPortalReferenceStubs=false /p:TiaPortalV21Dir="C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48"   # README.md:86
dotnet run --project TiaMcpServer                       # README.md:139
dotnet pack TiaMcpServer\TiaMcpServer.csproj -c Release # README.md:310
dotnet tool install -g TiaMcpServer                     # README.md:98
tia-mcp [--project C:\Projects\Line.ap21]               # README.md:104-110
npx -y @modelcontextprotocol/inspector dotnet .\TiaMcpServer\bin\Debug\net8.0\TiaMcpServer.dll   # README.md:181
dotnet build <proj> -p:UseAppHost=false -p:OutputPath=bin/verify/   # TIA_OPENNESS_FIXES.md:9-10 (type-check while server runs)
```

Test command is **not documented** in README; the test project is standard xunit (`dotnet test TiaMcpServer.Tests` is the implied command — not verified here). `scripts\build-and-approve.ps1` runs `dotnet build TiaMcpServer.sln -c $Config` then the whitelist script (`build-and-approve.ps1:71, 95-97`), aborting if a `TiaMcpServer` process is running (`:61-67`).

### 1.5 CI / packaging (`.github\workflows\publish.yml`)

- On `v*` tag or manual dispatch: `dotnet restore`, `dotnet pack TiaMcpServer/TiaMcpServer.csproj -c Release`, verify the nupkg contains `tools/net8.0/any/openness-worker/TiaMcpServer.OpennessWorker.exe` and **no** `Siemens.Engineering*.dll`, NuGet push (OIDC login), `dotnet publish -r win-x64 --self-contained true /p:PublishSingleFile=true /p:PackAsTool=false`, zip + GitHub release.
- **Only the V21 worker is packaged.** The Legacy and V16 workers are never built, copied, or shipped by CI/the host csproj. The NuGet tool and the release zip therefore support V21 only out of the box; V16/V18 work only from a source checkout (see `LocateWorkerExecutable` fallback, §2.3).

### 1.6 NuGet dependencies (exact versions)

| Package | Version | Used by |
|---|---|---|
| `ModelContextProtocol` | **1.2.0** | Host, Tests |
| `Microsoft.Extensions.Hosting` | 8.0.0 | Host |
| `System.Text.Json` | 10.0.4 | all 3 workers (net48 needs the explicit package) |
| `Microsoft.NET.Test.Sdk` | 17.10.0 | Tests |
| `xunit` / `xunit.runner.visualstudio` | 2.9.0 / 2.8.2 | Tests |
| `coverlet.collector` | 6.0.2 | Tests |

Non-NuGet vendored code: `TiaMcpServer.OpennessWorker\Sharp7.cs` (Sharp7 S7/ISO-on-TCP client, in the worker root, not under `Openness\`) — used by `PlcValueProtector`.

### 1.7 Stray / leftover files in the repo

- `tia_mcp_err.txt`, `tia_mcp_stderr.txt` (repo root) — captured MCP stdio logs from a `get_tia_version` smoke test (Jun 5). Harmless, committed.
- `TiaMcpServer\verify_tmp\`, `TiaMcpServer.Contracts\verify_tmp\`, `TiaMcpServer.Tests\verify_tmp\` — leftover `bin/verify`-style build outputs (`*.deps.json`, `*.runtimeconfig.json`). `WhitelistCheck`/the ps1 explicitly skip `verify` path segments for this reason.
- `graphify-out\` (GRAPH_REPORT.md, graph.json) — knowledge-graph artefact built from commit `a0c470e8` (stale vs HEAD `fb814a9`).
- `ref\` stub DLLs (2 files).

---

## 2. Process architecture

### 2.1 Processes

```
MCP client (tia-agent / Claude / Inspector)
   │  MCP stdio (JSON-RPC)
   ▼
TiaMcpServer.exe  (.NET 8 host; Program.cs:103-109 — Host.CreateApplicationBuilder, AddMcpServer().WithStdioServerTransport().WithToolsFromAssembly())
   │  newline-delimited JSON over the worker's stdin/stdout (NOT named pipes)
   ▼
ONE persistent net48 worker process at a time (OpennessWorkerClient is a singleton)
   ├─ tiaVersion 16          → TiaMcpServer.OpennessWorker.V16.exe   (built against V16 Siemens.Engineering.dll)
   ├─ tiaVersion 17..20      → TiaMcpServer.OpennessWorker.Legacy.exe (built against V18 Siemens.Engineering.dll)
   └─ tiaVersion null/0/21+  → TiaMcpServer.OpennessWorker.exe       (built against V21 split DLLs)
   │  Siemens.Openness API (in-process .NET Framework remoting)
   ▼
Running TIA Portal instance (Siemens.TIA.Portal.exe / StartEx.exe) — attached via TiaPortal.GetProcesses()[i].Attach()
```

Rationale (`README.md:46-53`): Openness assemblies are .NET Framework 4.8 and use remoting APIs that cannot run inside .NET 8, hence the two-process split.

### 2.2 Worker executable resolution and launch (`TiaMcpServer\Worker\OpennessWorkerClient.cs`)

- **Version → identity** (`WorkerIdentityForVersion`, `:2108-2121`): `16` → `("TiaMcpServer.OpennessWorker.V16.exe", "TiaMcpServer.OpennessWorker.V16")`; `17..20` → `("TiaMcpServer.OpennessWorker.Legacy.exe", "TiaMcpServer.OpennessWorker.Legacy")`; otherwise (null / 0 / ≥21) → `("TiaMcpServer.OpennessWorker.exe", "TiaMcpServer.OpennessWorker")`.
- **Path lookup** (`LocateWorkerExecutable`, `:2123-2159`): first `AppContext.BaseDirectory\openness-worker\<exe>`; else walk **up** the directory tree from `AppContext.BaseDirectory` probing `<dir>\<ProjectDir>\bin\Debug\net48\<exe>` then `...\Release\net48\<exe>` for each parent. Throws `FileNotFoundException` with an actionable message if nothing is found.
  - Built exe paths (Debug):
    - Host: `TiaMcpServer\bin\Debug\net8.0\TiaMcpServer.exe` (+ `TiaMcpServer.dll`)
    - V21 worker (packaged copy): `TiaMcpServer\bin\Debug\net8.0\openness-worker\TiaMcpServer.OpennessWorker.exe`
    - V21 worker (source build): `TiaMcpServer.OpennessWorker\bin\Debug\net48\TiaMcpServer.OpennessWorker.exe`
    - Legacy: `TiaMcpServer.OpennessWorker.Legacy\bin\Debug\net48\TiaMcpServer.OpennessWorker.Legacy.exe`
    - V16: `TiaMcpServer.OpennessWorker.V16\bin\Debug\net48\TiaMcpServer.OpennessWorker.V16.exe`
- **Process start** (`StartWorker`, `:1991-2031`): `Process.Start` with `RedirectStandardInput/Output/Error=true`, `UseShellExecute=false`, `CreateNoWindow=true`, `WorkingDirectory` = worker exe's directory, UTF-8 on both streams. **Command-line args: none.** **Environment:** `TIA_PREFERRED_VERSION=<n>` is set **only when `tiaVersion != 0`** (`:2008-2011`); otherwise the worker inherits the host environment (so `TIA_VERSION_FILE`, `TIA_KNOWHOW_PASSWORD`, `Tia_MCP_PROJECT_PATH` pass through). A background task drains worker stderr line-by-line and re-emits it on the host's stderr prefixed `[TIA worker] ` (`:2017-2028`) so the pipe never deadlocks.
- **Worker side** (`TiaMcpServer.OpennessWorker\Program.cs:24-36`): `Main` sets UTF-8 console encodings and loops `Console.In.ReadLine()` → `HandleLine` → one `Console.Out.WriteLine(JSON)` + flush per request. Exits when stdin closes. Static ctor calls `AssemblyResolver.Register()` which reads `TIA_PREFERRED_VERSION` (`AssemblyResolver.cs:19-26`).

### 2.3 Persistent-worker lifecycle (`OpennessWorkerClient.cs:1884-2031`)

- Singleton `OpennessWorkerClient` (registered `Program.cs:107`) holds one `WorkerHandle` (`:1893-1913`) and a `SemaphoreSlim _workerLock(1,1)` (`:1890`) — **all access is serialized** (TIA Openness is not concurrency-safe).
- `GetOrStartWorker(tiaVersion)` (`:1973-1989`): reuse the live handle if `!Dead`, same `TiaVersion`, and process not exited; otherwise dispose (kill) the old one and `StartWorker`. So **switching TIA version kills and respawns the worker**, and `scan_open_projects` (which iterates all versions) respawns once per version.
- `SendAsync` (`:2053-2102`): resolve version → acquire lock → get/start worker → write one JSON line + flush → `ReadLineWithTimeoutAsync` on stdout. On timeout or empty line the worker is marked `Dead`, disposed, `_worker=null`, and an `InvalidOperationException` is thrown ("exited unexpectedly (TIA Portal may have been closed). Please retry." or "did not respond within N s."). On `IOException` (broken pipe) the same dead path is taken. Every public `*Async` method catches `IOException|InvalidOperationException|TimeoutException|JsonException` and returns the string `"Error: <message>"` instead of throwing — **the host's error convention is a `"Error: "`-prefixed string, not an exception**.
- `worker_status` (`GetStatus`, `:1930-1939`; `EvaluateStatus`, `:1922-1926`) reads only the cached handle; no TIA contact.

### 2.4 IPC message shape

- Request = `WorkerRequest` (`TiaMcpServer.Contracts\WorkerRequest.cs`), camelCase, case-insensitive; serialized by `System.Text.Json` on both sides (host options `:10-14`, worker options `Program.cs:12-17` with `WhenWritingNull`). Key fields: `method`, `projectPath`, `tiaVersion`, `plcName`, `blockPath`, `yamlContent` (used for YAML **and** XML bodies), `confirm`, `allowTiaConfirmations`, `forceRefresh`, `raw`, `password`, download options (`keepActualValues`, `startAfterDownload`, `stopBeforeDownload`, `consistentBlocksOnly`, `abortActiveTests`, `pgPcInterface`, `autoCompile`, `downloadScope`, `valueProtect`), paging (`maxNodes`, `skip`, `depth`, `startPath`, `cursor`), subnet fields, IO flags (`includeIoDetails`, `includeTagMatches`), lifecycle fields, etc.
- Response = `WorkerResponse` (`TiaMcpServer.Contracts\WorkerResponse.cs`): `{ "success": bool, "payload": string|null, "error": string|null, "cached": bool }`. **`payload` is a string** — usually JSON text, sometimes plain text (block source, XML, Markdown-ish notes). The host forwards `payload` verbatim as the MCP tool result.
- Success example (`README.md:156`): `{"success":true,"payload":"[...]"}`; error example (`:162`).

### 2.5 Timeouts

| Scope | Value | Where |
|---|---|---|
| Default per worker call | **5 min** | `OpennessWorkerClient.cs:16` `WorkerTimeout` |
| `extract_plc_blocks` (compare) | **10 min** (bulk pre-compile can outlast 5) | `:402-411` |
| `scan_project` (per version) | **180 s** | `ScanOpenProjectsTool.cs:16`, `DownloadPlcsTool.cs:49` |
| `ReadLineWithTimeoutAsync` | `Task.WhenAny(read, delay(token))` — on timeout the orphaned read task is left running (documented benign) | `:2039-2051`; FIXES §12 |
| Safety-token lifetime | 10 min, single-use | `WriteSafetyService.cs:23` |
| Read-line timeout on the worker's own TIA calls | none — a hung TIA modal blocks until the host timeout kills the worker | — |

### 2.6 Version resolution (host) — `ResolveTiaVersion`, `OpennessWorkerClient.cs:1941-1971`

1. Explicit tool argument `tiaVersion` wins (`:1943-1947`).
2. Else env `TIA_VERSION_FILE` — if set and the file exists, its trimmed content is parsed as `int` (`:1949-1960`).
3. Else `0` = auto-detect (`:1970`). `SendAsync` rewrites `request.TiaVersion = null` when 0 (`:2056`).
4. Default = **auto-detect** → the V21 worker, whose `AssemblyResolver` then picks the first installed version found by `TiaVersionDetector.DetectInstalledVersion(null)` (probe order `{21,19,18,16}` → effectively "newest installed", `TiaVersionDetector.cs:13, 116-131`). Every `[TIA-VERSION]` decision is logged to stderr.

### 2.7 Caching (all in-worker, static, process-wide)

| Cache | Key | TTL | Invalidation | Where |
|---|---|---|---|---|
| `WorkerCache` — structural reads | `method|projectPath|tiaVersion|plcName` | **30 s** | any method in `MutatingMethods` (26 names) clears it before running | `Openness\WorkerCache.cs:18-47`; `Program.cs:48-74, 141-144` |
| Cacheable methods | `browse_project_tree` (unpaged only — paged requests bypass the cache), `list_plcs`, `list_blocks`, `list_plc_types` | | | `WorkerCache.cs:21-27`; `Program.cs:60-66` |
| `CodeIndexCache` — built block-source index for `search_code`/`tag_usage`/`hmi_tag_trace` | `projectPath|plcName` (live object, not JSON) | **30 s** | same mutation hook (`Program.cs:49-53`) | `Openness\CodeIndexCache.cs:17, 27-63` |
| `ShownBlocksCache` — content hash of last `get_block_content` per blockPath | `blockPath` | **none** (session-scoped) | hash change = edited block re-shown | `Openness\ShownBlocksCache.cs` |
| `ConsistencyAutoHeal.LastAutoCompile` — (blockPath → CodeModifiedDate) memo | blockPath | none | — | `Openness\ConsistencyAutoHeal.cs:30` |
| `AssemblyResolver._singleDllCache` | — | process lifetime | — | `AssemblyResolver.cs:12` |
| `DownloadMarker._cache` | — | process lifetime | — | `Openness\DownloadMarker.cs:28` |

Cache hits are flagged `cached: true` on the `WorkerResponse` (`Program.cs:72`). Note the README (`:40`) describes the 30 s cache; it does **not** mention the code-index cache or the re-read skip note.

### 2.8 Block re-read skip note + `forceRefresh` (`Program.cs:1177-1201`; `BlockRereadResponse.cs`; `WorkerRequest.ForceRefresh` doc `:42-46`)

- On `get_block_content`, after export+reconstruction the worker computes `ShownBlocksCache.ContentHash(yaml)`; if the same hash was already returned for that path this session, it returns a short `"[unchanged] Block '…' is identical to its previous read — the full source is already in the conversation above. Re-display skipped to conserve context…"` note instead of the source. Rationale: 8× repeat reads of one block were observed bloating context.
- `forceRefresh=true` bypasses the note and does **not** flip the cache. It is **not exposed as a tool parameter** — only the write-tool previews/validations (`preview_update_block_logic`, `update_block_logic`, `preview_delete_block`, `delete_block`) and `CompilePostcondition` use it, because the safety `currentStateHash` must hash the real block, not the note.
- `raw=true` (exposed on `get_block_content` as a DIAGNOSTIC flag) returns the un-reconstructed Openness XML and bypasses both caches.
- `read_batch`'s `get_block_content` items ride the normal path (skip-note applies inside batches).

### 2.9 Session binding (`TiaMcpServer.Contracts\ProjectSessionBinding.cs`)

- Startup binding from `--project <path>` / `--project=<path>` / env `TIA_MCP_PROJECT_PATH` (`Program.cs:112-130`).
- `TryResolve` (`:33-67`): no bound path → auto-bind **only if** the requested path looks like a project file (`LooksLikeProjectFile`: extension `.ap<digit>…`, `:21-31` — so a PLC name passed by mistake is not persisted). Different path than bound → error "This MCP session is already bound to project '…'". `open_project(forceRebind=true)` / `create_project` / `save_project_as(rebind)` re-bind; `close_project` clears.
- Worker side, `TiaPortalSession.OpenProject` (`Openness\TiaPortalSession.cs:79-105`) **reuses an already-open project** (`ProjectReopenPolicy.Decide`) because Openness allows one project per instance; it only calls `Projects.Open(...)` when none is open.

### 2.10 Audit log — two coexisting JSONL trails under `%LOCALAPPDATA%\TiaMcpServer\audit\`

| Trail | File | Written by | Record |
|---|---|---|---|
| Per-op hash audit | `yyyy-MM-dd.jsonl` | `WriteSafetyService.AppendAudit` (`TiaMcpServer\Safety\WriteSafetyService.cs:130-168`) — called by every safetyToken-gated apply tool (block update/delete, 8 tag/constant ops, HMI import, network add/config, 6 lifecycle ops) | `{timestampUtc, actor (session id injected by the app plugin; "(unknown)" when absent — client-asserted, not verified), toolName, projectPath, target, requestedInputHash, currentStateHash, resultHash, resultPreview(≤2000 chars)}` |
| Grouped/batch audit | `audit-yyyyMMdd.jsonl` | `AuditLogger.Append` (`TiaMcpServer\Audit\AuditLogger.cs:50-91`) — `create_block_group`/`delete_block_group` (confirmed only, `BlockGroupTools.cs:65-70`) and every `apply_write_batch` item (`WriteBatchTools.cs:248-249`) | `{timestamp, tool, operation, target, outcome: applied|failed|skipped, batchId?}` |

Both are best-effort (swallow errors). **Not audited:** `update_type_content`, `create/update/delete_subnet`, `download_plcs`, `start_plc`/`stop_plc`, `knowhow_unlock`, `compile_check`.

### 2.11 Write-safety model (`TiaMcpServer\Safety\`)

Three tiers exist:

1. **preview + `safetyToken` + `confirm=true`** (20 apply tools). `WriteSafetyTooling.CreatePreview` (`WriteSafetyTooling.cs:49-71`) → `WriteSafetyService.CreatePreview` (`WriteSafetyService.cs:38-75`) mints a 32-byte random base64url token bound to `(toolName, normalized projectPath, stable-JSON target, SHA-256 requestedInput, SHA-256 currentState)`; returns `{toolName, target, summary, currentStateHash, requestedInputHash, expiresAtUtc, safetyToken, diff}`. `ValidateAndConsume` (`:77-128`) removes the token (single-use) and rejects on expiry / tool mismatch / project mismatch / target mismatch / input-hash mismatch / state-hash mismatch. Apply tools re-read current state **before** validating (`ValidateForApplyAsync`, `WriteSafetyTooling.cs:14-47`).
2. **`confirm` boolean = dry-run vs apply, no token** (9 tools): `create_block_group`, `delete_block_group`, `create_subnet`, `update_subnet`, `delete_subnet` (+`force`), `download_plcs`, `start_plc`, `stop_plc`, `update_type_content`. The worker performs the preview when `confirm=false`.
3. **No gate**: `knowhow_unlock` (permanent removal of protection), `compile_check` (mutates compiled state).

MCP SDK annotations are set on only two tools: `preview_write_batch` `ReadOnly=true`, `apply_write_batch` `Destructive=true` (`WriteBatchTools.cs:32, 106`). No other tool carries `ReadOnly`/`Destructive`.

`allowTiaConfirmations` (`WorkerRequest.cs:20`) makes the worker's `TiaPortal.Confirmation` handler auto-answer `Yes` instead of `No` (`TiaPortalSession.cs:122-127`); the host sets it `true` for every write request and for `start/stop/download` when `confirm=true`.

### 2.12 ALL worker methods (58) — `TiaMcpServer.OpennessWorker\Program.cs:76-139`

Legend: V16 ✗ = compiled out by `#if !LEGACY_TIA_V16`; cache C = in `WorkerCache.CacheableMethods`; mut M = in `WorkerCache.MutatingMethods`; confirm-gate W = worker refuses without `confirm=true`.

| # | `method` | Line | Purpose | Flags |
|---|---|---|---|---|
| 1 | `browse_project_tree` | 159 | Walk devices → PLC software → block groups/units, tag tables, types; 3 shapes: whole tree, legacy `maxNodes/skip` page, bounded `depth/startPath/cursor` page (`BoundedBrowse` :234) | C |
| 2 | `list_plcs` | 297 | `PlcInventoryReader.ReadAll` — device/software names + block/table/type counts | C |
| 3 | `list_blocks` | 335 | `BlockListReader.Read` — name, type, number, language, path, `isConsistent`, `isKnowHowProtected`, `isStale` | C |
| 4 | `list_plc_types` | 373 | `PlcTypeListReader.Read` — UDT name + path | C |
| 5 | `extract_plc_types` | 415 | **Compare-only**: roster + reconstructed source for every UDT | — |
| 6 | `find_tags` | 486 | `TagSearchReader.Search` — case-insensitive name substring | — |
| 7 | `search_code` | 581 | `CodeSearcher.Search` over the code index | — |
| 8 | `tag_usage` | 625 | `CodeSearcher.TagUsage` — name + absolute-address (EN/DE) refs, heuristic r/w | — |
| 9 | `knowhow_unlock` | 668 | Resolve password (arg → `%AppData%\tia-mcp\knowhow.json` → env) → `KnowHowUnlocker.Unlock`; returns `passwordRequired` if none | M |
| 10 | `read_hardware_config` | 762 | `HardwareConfigReader.Read` (+ optional `IoReadState` for I/O details / tag matches) | — |
| 11 | `search_equipment_catalog` | 835 | `EquipmentCatalogSearcher.Search` (incl. GSD/HSP) | V16 ✗ |
| 12 | `add_network_device` | 883 | `NetworkDeviceCreator.Create` from a `typeIdentifier` (prefix must be `OrderNumber:`/`GSD:`/`System:`) | V16 ✗, M, W |
| 13 | `configure_network_device` | 946 | `NetworkDeviceConfigurator.Configure` (IP, mask, PN name, subnet, IO system) | V16 ✗, M, W |
| 14 | `read_cross_references` | 1007 | `CrossReferenceReader.Read` (compiled xref via `CrossReferenceService`) | V16 ✗ |
| 15 | `tag_xref` | 1060 | `XrefWalker.BuildTagXref` over an `ObjectsWithReferences` xref read | V16 ✗ |
| 16 | `call_graph` | 1102 | `XrefWalker.BuildCallGraph` over the same | V16 ✗ |
| 17 | `extract_plc_blocks` | 1303 | **Compare-only**: roster + source for every block; `autoHeal:false`; per-block degradation | — |
| 18 | `get_block_content` | 1144 | `BlockExporter.Export(autoHeal:true)` → skip-note / know-how interface fallback / UDT hint; `raw` bypass | — |
| 19 | `update_block_logic` | 1406 | `BlockImporter.Import` + `CompilePostcondition.VerifyBlock` | M |
| 20 | `delete_block` | 529 | `BlockDeleter.Delete` | M, W |
| 21 | `list_tag_tables` | 1459 | `TagTableReader.ReadAll` | — |
| 22 | `compile_check` | 1502 | `CompileChecker.Compile(project, plcName, blockPath)` | — |
| 23 | `create_tag_table` | 1545 | `TagMutationService.CreateTagTable` | M, W |
| 24 | `delete_tag_table` | 1551 | `…DeleteTagTable` | M, W |
| 25 | `create_tag` | 1557 | `…CreateTag` | M, W |
| 26 | `update_tag` | 1570 | `…UpdateTag` | M, W |
| 27 | `delete_tag` | 1588 | `…DeleteTag` | M, W |
| 28 | `create_user_constant` | 1599 | `…CreateUserConstant` | M, W |
| 29 | `update_user_constant` | 1612 | `…UpdateUserConstant` | M, W |
| 30 | `delete_user_constant` | 1625 | `…DeleteUserConstant` | M, W |
| 31 | `get_project_status` | 1684 | `ProjectLifecycleService.GetStatus` | — |
| 32 | `open_project` | 1698 | `…OpenProject` | M, W |
| 33 | `create_project` | 1711 | `…CreateProject` | M, W |
| 34 | `save_project` | 1724 | `…SaveProject` | M, W |
| 35 | `save_project_as` | 1732 | `…SaveProjectAs` | M, W |
| 36 | `archive_project` | 1745 | `…ArchiveProject` (default mode `Compressed` if null) | M, W |
| 37 | `close_project` | 1759 | `…CloseProject` | M, W |
| 38 | `read_block_interface` | 1805 | `BlockInterfaceReader.Read(autoHeal:true)` (XML `.s7dcl`/export parse) | — |
| 39 | `export_plc_type` | 1866 | `PlcTypeExporter.Export` → raw XML | — |
| 40 | `export_tag_table_xml` | 1908 | `TagTableExporter.Export` | — |
| 41 | `export_tag_table_json` | 1947 | `TagTableReader.ReadAll` + `TagTableFilter.ByFolder/ByName` | — |
| 42 | `list_connections` | 1991 | `ConnectionReader.Read` | — |
| 43 | `browse_hmi_screens` | 2034 | `HmiScreenReader.Read`; detail mode additionally exports + `HmiScreenXmlParser.Parse` per screen; writes raw XML to `%TEMP%\hmi_screen_<dev>_<screen>.xml` when the parser finds nothing (:2080-2084) | — |
| 44 | `hmi_tag_trace` | 723 | `HmiTagTracer.Trace` | — |
| 45 | `export_hmi_screen` | 2121 | `HmiScreenExporter.Export` | — |
| 46 | `import_hmi_screen` | 2174 | `HmiScreenImporter.Import` | M |
| 47 | `start_plc` | 2290 | `PlcOnlineService.Start` (dry run without confirm) | — |
| 48 | `stop_plc` | 2293 | `PlcOnlineService.Stop` | — |
| 49 | `download_plc` | 2237 | `PlcDownloadService.Download` (preview without confirm) | — |
| 50 | `create_block_group` | 2341 | `BlockGroupService.Create` (dry run without confirm) | M |
| 51 | `delete_block_group` | 2345 | `BlockGroupService.Delete` | M |
| 52 | `get_type_content` | 2486 | `PlcTypeExporter.Export` → `BlockSourceReconstructor.Reconstruct(xml, null)`; falls back to raw XML with a note | — |
| 53 | `update_type_content` | 2548 | `PlcTypeUpdater.Update` + `CompilePostcondition.VerifySoftware` | M, W |
| 54 | `create_subnet` | 2400 | `SubnetLifecycleValidator.ValidateCreate` then `SubnetLifecycleService.Create` | M |
| 55 | `update_subnet` | 2414 | `…ValidateUpdate` / `…Update` | M |
| 56 | `delete_subnet` | 2428 | `…ValidateDelete` / `…Delete(confirm, force)` | M |
| 57 | `get_tia_version` | 2643 | `TiaVersionDetector.DetectInstalledVersions` + active `AssemblyResolver.DetectedVersion` → `{summary, activeVersion, activeDisplayName, installedVersions[{majorVersion, displayName, usesSplitDlls}]}` | — |
| 58 | `scan_project` | 2612 | `ProjectScanReader.Read` — names + device↔software pairing + block/tag-table counts, no per-item attribute reads | — |

Unknown method → `Failure("Unsupported worker method '…'.")` (`:138`). Every handler wraps `EngineeringException` ("TIA Portal operation failed: …"), `NonRecoverableException` ("TIA Portal was closed unexpectedly …"), `InvalidOperationException`, `IOException`.

---

## 3. TIA Portal trust / approval mechanics as implemented

### 3.1 Which process image TIA Portal approves

TIA Portal's "Business access" (Openness) trust is keyed on **the exe that calls `Attach()`** — i.e. the **worker exe**, never the host `TiaMcpServer.exe` (the host loads no Siemens assemblies). The whitelist scripts nevertheless whitelist the host exe too (harmless over-coverage).

| Version | Process image that attaches | Built path (Debug) |
|---|---|---|
| V21+ / auto-detect | `TiaMcpServer.OpennessWorker.exe` | `TiaMcpServer.OpennessWorker\bin\Debug\net48\TiaMcpServer.OpennessWorker.exe` **and** the copied `TiaMcpServer\bin\Debug\net8.0\openness-worker\TiaMcpServer.OpennessWorker.exe` (two distinct files, each needs its own Entry — different paths) |
| V17–V20 | `TiaMcpServer.OpennessWorker.Legacy.exe` | `TiaMcpServer.OpennessWorker.Legacy\bin\Debug\net48\TiaMcpServer.OpennessWorker.Legacy.exe` |
| V16 | `TiaMcpServer.OpennessWorker.V16.exe` | `TiaMcpServer.OpennessWorker.V16\bin\Debug\net48\TiaMcpServer.OpennessWorker.V16.exe` |
| (host, over-covered) | `TiaMcpServer.exe` | `TiaMcpServer\bin\Debug\net8.0\TiaMcpServer.exe` |

Exe-name regex used by both the ps1 and `WhitelistCheck`: `^TiaMcpServer(\.OpennessWorker(\.(Legacy|V16))?)?\.exe$` (`scripts\tia-openness-whitelist.ps1:53`, `TiaMcpServer\Diagnostics\Checks\WhitelistCheck.cs:18-20`).

### 3.2 Registry format written by `scripts\tia-openness-whitelist.ps1`

```
HKLM\SOFTWARE\Siemens\Automation\Openness\<VERSION>\Whitelist\<EXE-FILENAME>\<Entry | Entry (1) | Entry (2) …>
    Path         (REG_SZ) = full exe path
    DateModified (REG_SZ) = exe LastWriteTime as "yyyy/MM/dd HH:mm:ss.fff"
    FileHash     (REG_SZ) = Base64( SHA-256( exe bytes ) )      <-- TIA verifies this at attach time
```

- `<VERSION>` = every subkey under `Openness` matching `^\d+\.\d+$` (e.g. `16.0`, `18.0`, `21.0`) — the script writes **every exe under every installed version** ("over-whitelisting across versions is harmless", `:68-79`).
- Entry matching: an existing `Entry*` subkey whose `Path` equals the exe path is refreshed (`Path`, `FileHash`, `DateModified`) when the hash differs (`:103-126`); otherwise a new `Entry`/`Entry (N)` is created (`:127-151`). `-DryRun` previews. `#Requires -RunAsAdministrator` (`:1`).
- Exe discovery: recursive `*.exe` under `-RepoRoot` (default = repo root = parent of `scripts\`) matching the regex, **excluding any path containing `\obj\` or `\verify\`** (`:49-55`).
- sha256 → `Get-ExeHash` (`:39-47`) reads all bytes and Base64-encodes the SHA-256.
- Replaces an older broken approach that wrote `Path_N` values instead of `Entry` subkeys and never computed a hash (`:20-21`; FIXES §7).

Launchers: `scripts\whitelist-tia-openness.bat` (self-elevates via `Start-Process -Verb RunAs`, runs the ps1 with `-ExecutionPolicy Bypass`); `scripts\build-and-approve.ps1` (self-elevates; pre-flight aborts if a `TiaMcpServer` process is running because its DLLs lock the build — `:58-67`; builds the sln, verifies `TiaMcpServer\bin\$Config\net8.0\openness-worker\TiaMcpServer.OpennessWorker.exe` exists, prints its new hash, runs the whitelist ps1 — `:69-102`). In tia-agent this is wired to Settings → System → **"Approve Always"** (`tia:whitelistOpenness` IPC → the `.bat`; FIXES §7, §`tia-agent` files list lines 525-526).

### 3.3 What the docs say about SHA-256 `FileHash`

- FIXES §7 (`TIA_OPENNESS_FIXES.md:86-110`): "TIA skips the prompt when an `Entry`'s `Path` matches the connecting exe AND its `FileHash` matches the exe's **current** SHA-256. It's plain data — no signature/UAC token on the entry." "⚠️ Re-run after every worker rebuild … Order: **rebuild → Approve Always → connect**." The V21 worker was initially never whitelisted (`...\Openness\21.0` had no `Whitelist` key).
- FIXES §8 (`:121`): the persistent worker means the prompt "fires **once** (on first attach) instead of every call".
- Learnings table row 7 (`:465`) and row 13 (`:471`): keyed by exe **filename + hash, not path**; pre-seed by computing the hash; `build-and-approve.ps1` after every code change.
- Row 15 (`:473`): "Each TIA major version needs a worker compiled against THAT version's Siemens DLLs; a mismatch crashes the worker."
- `WhitelistCheck.cs` (doctor `whitelist` check) encodes the same rule: Ok = an Entry for this path with a matching current hash; **Fail** = entries exist for this path but all hashes differ ("rebuilt exe not re-approved"); Warn = no entry / only other paths (`:107-136`). It probes the packaged `openness-worker\` folder beside the host **and** the repo root (`:159-173`).
- Other trust preconditions checked by `doctor`: user in local group **`Siemens TIA Openness`** (`OpennessGroupCheck.cs:7`; membership only applies to new logins, `:37`); .NET Framework 4.8 present (`DotNetFrameworkCheck`); a TIA Portal process running (`TiaPortalProcessCheck`); the three worker binaries present and not >10 min older than the host (`WorkerBinariesCheck.cs:15-20, 67`); host/worker major versions agree (`HostWorkerVersionCheck.cs`).
- Additional install-evidence registry probes (`TiaPortalInstallationCheck.cs:72-99`): `HKLM\SOFTWARE\Siemens\Automation\InstalledApps\Totally Integrated Automation Portal V{n}` `INSTALLPATH`; `…\_InstalledSoftware\TIAP\{n}.0` `Path`; `…\Portal\V{n}` `INSTALLPATH`; `…\_InstalledSW\Global\Bundles\*` names containing `TIA Portal` and `V{n}`; the Openness version key itself.

---

## 4. COMPLETE MCP tool catalog (81 tools)

**Grep run:** `grep -rn --include=*.cs -E "\[McpServerTool(\(|\]|,)" TiaMcpServer --exclude-dir=bin --exclude-dir=obj --exclude-dir=verify_tmp` → **81** lines, all with an explicit `Name =`. Cross-check: `grep -rn "\[McpServerTool"` → 125 = 81 tools + 43 `[McpServerToolType]` + 1 match on the `McpServerToolType` line prefix; there are **no** tool methods outside `TiaMcpServer\Tools\`, none commented out, none in `Program.cs`. Registration is purely reflective (`WithToolsFromAssembly`, `Program.cs:108`).

Conventions: every tool (except `doctor`, `worker_status`, `scan_open_projects`, `preview_open_project`, `preview_create_project`) accepts `projectPath` (string?, default null = open/bound project) and `tiaVersion` (int?, default null = auto-detect). "R" = read-only, "W" = mutating. "Token" = preview+safetyToken+confirm flow; "confirm" = `confirm` dry-run flag only.

### A. Project discovery / inventory (5)

| Tool | File:line | R/W | Params (type, required, default) | Worker method(s) | Notes |
|---|---|---|---|---|---|
| `list_plcs` | `Tools\ListPlcsTool.cs:10` | R | `plcName`? no —; `projectPath` str? ; `tiaVersion` int? | `list_plcs` | 30 s cached. Device name vs PLC-software name often differ; both accepted everywhere as `plcName`. |
| `list_blocks` | `Tools\ListBlocksTool.cs:10` | R | `plcName` str?; `projectPath`; `tiaVersion` | `list_blocks` | Cached. Returns `isConsistent`/`isKnowHowProtected`/`isStale` per block. |
| `browse_project_tree` | `Tools\BrowseProjectTreeTool.cs:10` | R | `projectPath`, `plcName` str?, `tiaVersion`, `maxNodes` int?, `skip` int?, `depth` int?, `startPath` str?, `cursor` str? | `browse_project_tree` | Cached only when unpaged. Three response shapes: whole tree; `{nodes,totalCount,nextSkip}`; bounded `{nodes,nodeCount,truncated,nextCursor}` capped at 2000 nodes (`TreeCursorPaging.DefaultMaxNodes`). Cursor bound to depth+startPath. |
| `scan_open_projects` | `Tools\ScanOpenProjectsTool.cs:18` | R | **none** | `get_tia_version` then `scan_project` per installed version (sequential, 180 s each) | Spawns a different worker per version (kills/respawns). Returns `{projects:[ScannedProject|{error,version,displayName}]}`. Parallel scans were tried and caused COM contention (`:61-65`). |
| `get_tia_version` | `Tools\ProjectLifecycleTools.cs:12` | R | none | `get_tia_version` | **Strips `installedVersions`** from the AI-facing result (`:18-20`) to avoid model confusion; `scan_open_projects` reads the raw worker payload instead. |

### B. Blocks & code (9)

| Tool | File:line | R/W | Params | Worker method(s) | Notes |
|---|---|---|---|---|---|
| `get_block_content` | `Tools\GetBlockContentTool.cs:10` | R | `blockPath` str **req**; `projectPath`; `tiaVersion`; `raw` bool=false | `get_block_content` | Auto-heals stale/UDT-inconsistent block by compiling **just that block** (disclosed as a leading `// [auto-compiled]` line). Re-read skip note. Know-how → returns interface JSON with a header; UDT-inconsistent → error hint pointing at `compile_check`. `raw` = diagnostic un-reconstructed XML. No `forceRefresh` param exposed. |
| `read_block_interface` | `Tools\ReadBlockInterfaceTool.cs:11` | R | `blockPath` **req**; `plcName` str?; `projectPath`; `tiaVersion` | `read_block_interface` | autoHeal too; handles XML (V16–V19) and `.s7dcl` (V21+) exports. |
| `search_code` | `Tools\SearchCodeTool.cs:10` | R | `query` **req**; `plcName` str?; `ignoreCase` bool=true; `contextLines` int=2 (max 10); `projectPath`; `tiaVersion` | `search_code` | Code-index cached 30 s. Keeps comment matches. Cap 2000 blocks. |
| `preview_update_block_logic` | `Tools\UpdateBlockLogicTool.cs:11` | R | `blockPath` **req**; `yamlContent` **req**; `projectPath`; `tiaVersion` | `get_block_content(forceRefresh=true)` | Line diff current vs requested. |
| `update_block_logic` | `Tools\UpdateBlockLogicTool.cs:37` | **W** (Token) | same + `confirm` bool=false **req true**; `safetyToken` str? | `get_block_content(force)` → `update_block_logic` → `compile_check(blockPath)` | Worker import + `CompilePostcondition.VerifyBlock`; host appends a verification `compile_check`. Audit. |
| `preview_delete_block` | `Tools\DeleteBlockTool.cs:11` | R | `blockPath` **req**; `projectPath`; `tiaVersion` | `get_block_content(force)` | Shows content that will be removed. |
| `delete_block` | `Tools\DeleteBlockTool.cs:38` | **W** (Token) | `blockPath`; `confirm`; `safetyToken`; `projectPath`; `tiaVersion` | `get_block_content(force)` → `delete_block` | Audit. |
| `create_block_group` | `Tools\BlockGroupTools.cs:17` | **W** (confirm) | `groupPath` **req** (full deterministic path ending in the new group); `confirm` bool=false; `projectPath`; `tiaVersion` | `create_block_group` | Dry run checks parent exists + name free. Audit (applied/failed) only when confirm. |
| `delete_block_group` | `Tools\BlockGroupTools.cs:40` | **W** (confirm, destructive — deletes contents) | `groupPath` **req**; `confirm`; `projectPath`; `tiaVersion` | `delete_block_group` | Dry run reports blast radius. Only user-created groups. Audit. |

### C. Tags / constants / tag tables (21)

| Tool | File:line | R/W | Params | Worker method(s) |
|---|---|---|---|---|
| `list_tag_tables` | `Tools\ListTagTablesTool.cs:10` | R | `plcName` str?; `projectPath`; `tiaVersion` | `list_tag_tables` |
| `find_tags` | `Tools\FindTagsTool.cs:10` | R | `query` **req**; `plcName`; `projectPath`; `tiaVersion` | `find_tags` |
| `tag_usage` | `Tools\TagUsageTool.cs:10` | R | `tag` **req**; `plcName`; `projectPath`; `tiaVersion` | `tag_usage` (searches name + `%I301.0`/`I301.0`/`I 301.0`/`E301.0`/`E 301.0` address forms; skips `//` lines; reports `skippedProtectedCount` + named `skippedBlocks`) |
| `export_tag_table_xml` | `Tools\ExportTagTableXmlTool.cs:11` | R | `tableName` str?; `plcName`; `folderPath` str?; `projectPath`; `tiaVersion` | `export_tag_table_xml` |
| `export_tag_table_json` | `Tools\ExportTagTableJsonTool.cs:11` | R | same as above | `export_tag_table_json` |
| `preview_create_tag_table` / `create_tag_table` | `Tools\TagOperationsTools.cs:11` / `:33` | R / **W** (Token) | `tableName` **req**; `plcName`; `folderPath` ("`/`" or "`/Group/Subgroup`"); apply adds `confirm`, `safetyToken`; + `projectPath`, `tiaVersion` | preview: `list_tag_tables`; apply: `list_tag_tables` → `create_tag_table` → `compile_check(plcName)` |
| `preview_delete_tag_table` / `delete_tag_table` | `:79` / `:101` | R / **W** (Token) | same shape | `list_tag_tables` → `delete_tag_table` → `compile_check`. Default tag table cannot be deleted. |
| `preview_create_tag` / `create_tag` | `:151` / `:176` | R / **W** (Token) | `tableName` **req**, `name` **req**, `dataType` **req**; `plcName`, `folderPath`, `logicalAddress` (e.g. `%I0.0`); apply adds `confirm`, `safetyToken` | `list_tag_tables` → `create_tag` → `compile_check` |
| `preview_update_tag` / `update_tag` | `:228` / `:258` | R / **W** (Token) | `tableName`, `name` **req**; `plcName`, `folderPath`, `newName`, `dataType`, `logicalAddress`, `externalAccessible` bool?, `externalVisible` bool?, `externalWritable` bool?, `isSafety` bool?; apply adds `confirm`, `safetyToken` | `list_tag_tables` → `update_tag` → `compile_check` |
| `preview_delete_tag` / `delete_tag` | `:320` / `:343` | R / **W** (Token) | `tableName`, `name` **req**; `plcName`, `folderPath` | `list_tag_tables` → `delete_tag` → `compile_check` |
| `preview_create_user_constant` / `create_user_constant` | `:395` / `:420` | R / **W** (Token) | `tableName`, `name`, `dataType`, `value` **req**; `plcName`, `folderPath` | `list_tag_tables` → `create_user_constant` → `compile_check` |
| `preview_update_user_constant` / `update_user_constant` | `:472` / `:497` | R / **W** (Token) | `tableName`, `name` **req**; `plcName`, `folderPath`, `dataType`, `value` | `list_tag_tables` → `update_user_constant` → `compile_check` |
| `preview_delete_user_constant` / `delete_user_constant` | `:549` / `:572` | R / **W** (Token) | `tableName`, `name` **req**; `plcName`, `folderPath` | `list_tag_tables` → `delete_user_constant` → `compile_check` |

All 16 tag-family mutation tools: preview state = full `list_tag_tables` payload for the PLC; every successful apply triggers a whole-PLC `compile_check` whose result is embedded as `verification`; audit via `WriteSafetyService.AppendAudit`.

### D. PLC types / UDTs (4)

| Tool | File:line | R/W | Params | Worker method(s) | Notes |
|---|---|---|---|---|---|
| `list_plc_types` | `Tools\ListPlcTypesTool.cs:10` | R | `plcName`; `projectPath`; `tiaVersion` | `list_plc_types` | Cached. |
| `get_type_content` | `Tools\PlcTypeTools.cs:15` | R | `typeName` **req**; `plcName`; `folderPath`; `projectPath`; `tiaVersion` | `get_type_content` | Readable STRUCT listing via `BlockSourceReconstructor` (DB branch). |
| `export_plc_type` | `Tools\ExportPlcTypeTool.cs:11` | R | `typeName` **req**; `plcName`; `folderPath`; `projectPath`; `tiaVersion` | `export_plc_type` | Raw XML. |
| `update_type_content` | `Tools\PlcTypeTools.cs:32` | **W** (confirm only, no token) | `typeName` **req**; `xmlContent` **req**; `confirm` bool=false; `plcName`; `folderPath`; `projectPath`; `tiaVersion` | `update_type_content` | Update-only: type must exist AND declared `<Name>` must match (`PlcTypeUpdater.cs:21-38`). Worker runs `CompilePostcondition.VerifySoftware`. **Not audited.** |

### E. Cross-reference / analysis (4)

| Tool | File:line | R/W | Params | Worker method(s) | Version |
|---|---|---|---|---|---|
| `read_cross_references` | `Tools\ReadCrossReferencesTool.cs:10` | R | `projectPath`; `plcName`; `filter` str? ∈ {`AllObjects`,`ObjectsWithReferences`(default),`ObjectsWithoutReferences`,`UnusedObjects`}; `tiaVersion` | `read_cross_references` | **V16 ✗** (tool description does not say so) |
| `tag_xref` | `Tools\TagXrefTool.cs:10` | R | `tag` **req**; `plcName`; `projectPath`; `tiaVersion` | `tag_xref` (internal `read_cross_references` w/ `ObjectsWithReferences`) | **V16 ✗**; "compiled automatically if needed" |
| `call_graph` | `Tools\CallGraphTool.cs:10` | R | `block` **req**; `plcName`; `projectPath`; `tiaVersion` | `call_graph` | **V16 ✗** |
| `hmi_tag_trace` | `Tools\HmiTagTraceTool.cs:10` | R | `deviceName` str?; `screenName` str?; `plcName`; `projectPath`; `tiaVersion` | `hmi_tag_trace` | Uses code index. |

### F. Hardware / network (10)

| Tool | File:line | R/W | Params | Worker method(s) | Notes |
|---|---|---|---|---|---|
| `read_hardware_config` | `Tools\ReadHardwareConfigTool.cs:10` | R | `projectPath`; `tiaVersion`; `includeIoDetails` bool=false; `includeTagMatches` bool=false (implies IoDetails); `plcName` str? (required for tag matches with >1 PLC) | `read_hardware_config` | Extended payload capped (`ioDetailsTruncated`, `IoDetailBudget`). |
| `list_connections` | `Tools\ListConnectionsTool.cs:11` | R | `projectPath`; `tiaVersion` | `list_connections` | |
| `search_equipment_catalog` | `Tools\SearchEquipmentCatalogTool.cs:10` | R | `query` **req**; `projectPath`; `tiaVersion` | `search_equipment_catalog` | **V16 ✗**. Returns `typeIdentifier`s for `add_network_device`. |
| `preview_add_network_device` / `add_network_device` | `Tools\AddNetworkDeviceTool.cs:11` / `:37` | R / **W** (Token) | `typeIdentifier` **req**; `deviceName` **req**; `deviceItemName` str? (defaults to deviceName); apply adds `confirm`, `safetyToken` | preview: `read_hardware_config`; apply: `read_hardware_config` → `add_network_device` → `read_hardware_config` (verification) | **V16 ✗** (handler compiled out). Audit. |
| `preview_configure_network_device` / `configure_network_device` | `Tools\ConfigureNetworkDeviceTool.cs:11` / `:37` | R / **W** (Token) | `deviceName` **req**; `ipAddress`, `subnetMask`, `pnDeviceName`, `subnetName`, `ioSystemName` all str?; apply adds `confirm`, `safetyToken` | same pattern with `configure_network_device` | **V16 ✗**. Audit. |
| `create_subnet` | `Tools\SubnetTools.cs:16` | **W** (confirm) | `name` **req**; `networkType` **req** (`Ethernet`/`Profibus`); `highestAddress` int? 0–126 (PROFIBUS only); `transmissionSpeed` str? (`Baud9600`…`Baud12000000`); `confirm` bool=false; `projectPath`; `tiaVersion` | `create_subnet` | Validation runs before any TIA session. **Not audited.** |
| `update_subnet` | `Tools\SubnetTools.cs:36` | **W** (confirm) | `name` **req**; `newName`; `highestAddress`; `transmissionSpeed`; `confirm` | `update_subnet` | At least one change required; network type fixed. Not audited. |
| `delete_subnet` | `Tools\SubnetTools.cs:57` | **W** (confirm + `force`) | `name` **req**; `force` bool=false; `confirm` bool=false | `delete_subnet` | Refuses non-empty subnet without `force`. Not audited. |

### G. HMI (4)

| Tool | File:line | R/W | Params | Worker method(s) | Notes |
|---|---|---|---|---|---|
| `browse_hmi_screens` | `Tools\BrowseHmiScreensTool.cs:11` | R | `mode` str? (`list` default / `detail`); `screenName` str?; `deviceName` str?; `projectPath`; `tiaVersion` | `browse_hmi_screens` | Detail mode = API read + XML export + parse for all versions (API "fails entirely on V16", `Program.cs:2054-2057`). |
| `export_hmi_screen` | `Tools\ExportHmiScreenTool.cs:11` | R | `deviceName` **req**; `screenName` **req**; `projectPath`; `tiaVersion` | `export_hmi_screen` | |
| `preview_import_hmi_screen` | `Tools\ImportHmiScreenTool.cs:13` | R | `deviceName` **req**; `screenName` **req**; `xmlContent` **req**; `folderPath` str?; `projectPath`; `tiaVersion` | `export_hmi_screen` | Diff vs current screen (if any). |
| `import_hmi_screen` | `Tools\ImportHmiScreenTool.cs:38` | **W** (Token) | same + `confirm`, `safetyToken` | `export_hmi_screen` → `import_hmi_screen` | Replaces an existing screen of the same name. Audit. |

### H. Project lifecycle (13) — `Tools\ProjectLifecycleTools.cs`

| Tool | Line | R/W | Params (beyond `tiaVersion`) | Worker method(s) |
|---|---|---|---|---|
| `get_project_status` | 44 | R | `projectPath` | `get_project_status` |
| `preview_open_project` | 54 | R (**no worker**) | `projectPath` **req**; `forceRebind` bool=false | — (host-side `DescribePathState`) |
| `open_project` | 71 | **W** (Token) | `projectPath` **req**; `confirm`; `safetyToken`; `forceRebind` | `open_project` → `get_project_status`; binds session |
| `preview_create_project` | 110 | R (**no worker**) | `projectDirectory` **req**; `projectName` **req**; `author`, `comment` str? | — (`DescribeProjectCreationState`) |
| `create_project` | 129 | **W** (Token) | same + `confirm`, `safetyToken` | `create_project` → `get_project_status`; binds |
| `preview_save_project` / `save_project` | 171 / 190 | R / **W** (Token) | `projectPath`; apply adds `confirm`, `safetyToken` | `get_project_status` → `save_project` → `get_project_status` |
| `preview_save_project_as` / `save_project_as` | 228 / 250 | R / **W** (Token) | `targetDirectory` **req**; `targetName` **req**; `projectPath`; `rebind` bool=true; apply adds `confirm`, `safetyToken` | `get_project_status` → `save_project_as` → status; rebinds when `rebind` |
| `preview_archive_project` / `archive_project` | 292 / 315 | R / **W** (Token) | `archiveDirectory` **req**; `archiveName` **req**; `mode` ∈ {`None`,`DiscardRestorableData`,`Compressed`,`DiscardRestorableDataAndCompressed`} (null → normalized by `ArchiveModeNames`, worker defaults `Compressed`); `saveBeforeArchive` bool=true; apply adds `confirm`, `safetyToken` | `get_project_status` → `archive_project` → status |
| `preview_close_project` / `close_project` | 363 / 383 | R / **W** (Token) | `projectPath`; `saveBeforeClose` bool=true; apply adds `confirm`, `safetyToken` | `get_project_status` → `close_project`; clears binding |

### I. Download / online (3)

| Tool | File:line | R/W | Params | Worker method(s) | Notes |
|---|---|---|---|---|---|
| `download_plcs` | `Tools\DownloadPlcsTool.cs:12` | **W** (confirm) | **no `projectPath`** (always the open project); `plcNames` str? (comma/space/semicolon list; empty = ALL PLCs via `scan_project`); `tiaVersion`; `confirm` bool=false (readiness preview); `keepActualValues` bool?=true; `startAfterDownload` bool?=true; `stopBeforeDownload` bool?=true; `consistentBlocksOnly` bool?=true; `abortActiveTests` bool?=false; `password` str?; `pgPcInterface` str? (substring); `autoCompile` bool=true; `downloadScope` str=`"changed"` (`"consistent"` / `"changed"` documented; **`"shield"` also accepted by the worker but undocumented**); `valueProtect` bool=true | `scan_project` (if no names) then `download_plc` per PLC sequentially | Continues past failures; summary `{mode,total,ok,failed,seconds,results}`. 5-min host timeout per PLC. PLCs only (HMI cannot be downloaded via Openness). **Not audited.** |
| `start_plc` | `Tools\PlcOnlineTools.cs:15` | **W** (confirm, runtime) | `plcName` str?; `confirm` bool=false (dry run reads operating state); `projectPath`; `tiaVersion` | `start_plc` | `OnlineProvider.Start()` via reflection. |
| `stop_plc` | `Tools\PlcOnlineTools.cs:31` | **W** (confirm, runtime) | same | `stop_plc` | |

### J. Compile (1)

| Tool | File:line | R/W | Params | Worker method(s) | Notes |
|---|---|---|---|---|---|
| `compile_check` | `Tools\CompileCheckTool.cs:10` | R/W (mutates compiled state; ungated) | `blockPath` str? (single block) ; `plcName` str?; `projectPath`; `tiaVersion` | `compile_check` | Whole PLC software when no blockPath; all PLCs when no plcName. |

### K. Status / admin / know-how (3)

| Tool | File:line | R/W | Params | Worker method(s) | Notes |
|---|---|---|---|---|---|
| `worker_status` | `Tools\WorkerStatusTool.cs:10` | R | none | none | Plain text: alive / stopped / not started, version, everStarted. |
| `doctor` | `Tools\DoctorTool.cs:10` | R | `format` str? (`json` for machine-readable) | none | 9 host-side checks (`DoctorFactory.cs:15-26`): os, dotnet-runtime, dotnet-framework, tia-installations, openness-group, whitelist, worker-binaries, tia-processes, host-worker-version. Also a CLI: `TiaMcpServer doctor` / `--doctor` exits 0/1 (`Program.cs:95-101`). |
| `knowhow_unlock` | `Tools\KnowHowUnlockTool.cs:10` | **W** (permanent; **no gate**) | `password` str?; `plcName` str?; `projectPath`; `tiaVersion` | `knowhow_unlock` | Password resolution: arg → `%AppData%\tia-mcp\knowhow.json` (keyed by normalized project path, **plaintext JSON**) → env `TIA_KNOWHOW_PASSWORD`. Returns `passwordRequired=true` when none. `PlcBlockProtectionProvider.Unprotect(SecureString)` on **every** block (no IsProtected query; failures counted as "already unprotected"). Works on V16/V18/V21 (guard removed — `KnowHowUnlocker.cs:40-46`). |

### L. Batch (3)

| Tool | File:line | R/W | Params | Worker method(s) | Notes |
|---|---|---|---|---|---|
| `read_batch` | `Tools\ReadBatchTool.cs:10` | R | `operations` List<ReadBatchOperation> **req** (1–25) — each `{operationId req, operation req, plcName?, blockPath?, query?, tag?, contextLines?, projectPath?, tiaVersion?}` | dispatches to existing host methods: `get_block_content`, `read_block_interface`, `list_blocks`, `list_tag_tables`, `find_tags`, `search_code`, `tag_usage` | Validation before any call; sequential; per-item isolation; caps 20k/item, 150k/batch with failure-preserving ladder (`ReadBatchBudget.cs:33-39`). |
| `preview_write_batch` | `Tools\WriteBatchTools.cs:32` (`ReadOnly=true`) | R | `operations` List<WriteBatchOperation> (1–10) | per-item dry-run reads: `list_tag_tables` (deduped per plc/project/version) or `create_block_group`/`delete_block_group` with `confirm=false` | Whitelist: `create_tag`,`update_tag`,`delete_tag`,`create_tag_table`,`delete_tag_table`,`create_user_constant`,`update_user_constant`,`delete_user_constant`,`create_block_group`,`delete_block_group` (`WriteBatchCatalog.cs:47-60`). Returns `{tool, operationCount, previews[], safety{…token…}}`. |
| `apply_write_batch` | `Tools\WriteBatchTools.cs:106` (`Destructive=true`) | **W** (Token) | `operations` (must be identical list); `confirm` bool=false; `safetyToken` | re-reads state, validates batch token against a composed fingerprint, then per op → the 10 mutation methods with `confirm=true` → one `compile_check` at the end | Stops on first failure, no rollback, later items `skipped`. Audit per item with `batchId`. |

### M. Compare — **REMOVE in Super Tia** (1 tool + its support code)

| Tool | File:line | R/W | Params | Worker method(s) |
|---|---|---|---|---|
| **`compare_plc_blocks`** | `Tools\ComparePlcBlocksTool.cs:10` | R | `plcNameA` **req**; `projectPathA` str?; `tiaVersionA` int?; `plcNameB` str=`""`; `projectPathB` str?; `tiaVersionB` int? | `extract_plc_blocks` ×2 (10-min timeout each), `list_tag_tables` ×2, `extract_plc_types` ×2 |

**Exists ONLY to support `compare_plc_blocks` (safe to delete together):**

| Piece | File:lines |
|---|---|
| Tool class `ComparePlcBlocksTool` | `TiaMcpServer\Tools\ComparePlcBlocksTool.cs` (whole file) |
| `OpennessWorkerClient.ComparePlcBlocksAsync`, `CompareSectionAsync`, `RenderSection`, `ExtractPlcBlocksAsync`, `ExtractPlcTypesAsync` | `TiaMcpServer\Worker\OpennessWorkerClient.cs:393-564` |
| `BlockInfo`, `ExtractedTypeInfo`, `ChangedBlock`, `CompareResult`, `PlcBlockCompare` | `TiaMcpServer\Worker\PlcBlockCompare.cs` (whole file) |
| `TagTableCanonicalText` | `TiaMcpServer\Worker\TagTableCanonicalText.cs` (whole file) |
| Worker handlers `extract_plc_blocks` + `ExtractedBlockInfo`, `extract_plc_types` + `ExtractedTypeInfo`, and the two switch arms | `TiaMcpServer.OpennessWorker\Program.cs:82, 96, 411-484, 1294-1404` |
| Tests `PlcBlockCompareTests.cs` (6), `TagTableCanonicalTextTests.cs` (6) | `TiaMcpServer.Tests\` |
| Test csproj link lines for `PlcBlockCompare.cs`, `TagTableCanonicalText.cs` | `TiaMcpServer.Tests.csproj:30-31` |

**SHARED pieces used by other tools — MUST be kept:**

| Piece | Also used by |
|---|---|
| `BlockSourceReconstructor` (incl. the DB/STRUCT branch whose comment mentions "PLC Compare") | `BlockExporter.Export` → `get_block_content`, `CompilePostcondition`; `BlockCodeIndexer` → `search_code`/`tag_usage`/`hmi_tag_trace`; `get_type_content` (`Program.cs:2509`) |
| `BlockListReader.Read` | `list_blocks` |
| `PlcTypeListReader.Read` | `list_plc_types` |
| `PlcTypeExporter.Export` | `export_plc_type`, `get_type_content` |
| `TagTableReader.ReadAll` / `ListTagTablesAsync` | `list_tag_tables`, `export_tag_table_json`, all tag previews, `read_batch`, `preview_write_batch` |
| `BlockExporter.Export(autoHeal:false)` | `CompilePostcondition.TryReExport` |
| `ConsistencyText` / `UdtInconsistencyHint` | `list_blocks`, auto-heal, download |

Note: `extract_plc_blocks`/`extract_plc_types` are the **only** worker methods reachable solely from the compare path; everything else they call is shared.

---

## 5. Key algorithms & files worth knowing when porting

### 5.1 `BlockSourceReconstructor` — `TiaMcpServer.OpennessWorker\Openness\BlockSourceReconstructor.cs` (771 lines, Siemens-free, `internal`)
- `Reconstruct(xml, programmingLanguage)` (`:88-165`): dispatch — DB (language `DB`, root `SW.Blocks.GlobalDB`/`InstanceDB`, or any non-STL/SCL block with an `<Interface>`) → `ReconstructDb` STRUCT listing; STL → `ReconstructStl`; SCL → `ReconstructScl`; anything else / parse failure → **returns input unchanged** (never throws). Unparseable DB → stub `DATA_BLOCK\nSTRUCT\nEND_STRUCT\n` (never raw XML, to avoid timestamp leaks).
- `TokenMap` (`:24-63`, mirrors the Python `token_map`): `Assign→=`, `A_BRACK→A(`, `AN_BRACK→AN(`, `O_BRACK→O(`, `ON_BRACK→ON(`, `BRACKET→)`, `NOP_0→NOP 0`, `ADD_R→+R`, `SUB_R→-R`, `MUL_R→*R`, `DIV_R→/R`, comparisons `EQ_I→==I`, `NE_*→<>X`, `GT_*→>X`, `LT_*→<X`, `GE_*→>=X`, `LE_*→<=X` (X∈I/D/R), `Rise→FP`, `Fall→FN`, `OnDelay→SD`, `OffDelay→SF`. Everything else is emitted verbatim. Gotcha (comment `:37-40`): unmapped `EQ_I` made the agent write `EQ_I` back into user code (2026-10-13).
- Layout: 6-space instruction indent; label definitions at column 0 as `NAME: ` on the same line (`:500-516`); comments `      //`; `EMPTY_LINE`/`COMMENT` tokens special-cased; `// Network N` headers per `<CompileUnit>` (matched by `LocalName`, supports `CompileUnit` and `SW.Blocks.CompileUnit`).
- Operand quoting rules (`AppendOperand`/`CollectSymbol`, `:541-697`): `GlobalVariable` → first `Component` quoted `"Tag"`, later components quoted only when `HasQuotes="true"`; `LocalVariable` → `#name` **never quoted**; `LiteralConstant`/`TypedConstant` → `ConstantValue`; `Call` → `"Block"` then one `PARAM := value` line per `<Parameter>` (`=>` for outputs), rendering full SCL expressions inside parameters (`:595-646`); `Label` → bare name. Array indexes via `Component AccessModifier="Array"` or legacy `Token "["…"]"`.
- Multi-document exports: strips `--- FILE: name ---` separators (`:65-68`), splits on `<?xml ?>` (`:72-73`).
- SCL (`:365-459`): flat token stream `Token/NamePart/Blank(Num)/Text/NewLine(Num)/Date/Time/LineComment/BlockComment/Access`; SCL-only scopes (`Address`, `LocalConstant`, `Input/Output/Static/Temp`) are **skipped silently**.
- Tests: `BlockSourceReconstructorTests.cs` (44 methods). Origin: port of `Extract_PLC_Data_GUI/extract_plc_full.py`.

### 5.2 `StlAccessClassifier` — `Openness\StlAccessClassifier.cs` (160 lines, Siemens-free)
- `IsCommentOrHeader` (`:18-26`): trimmed line starts with `//` → not a reference (used by `tag_usage`, **not** by `search_code`).
- `Classify(lines, index, tagName)` (`:41-79`): SCL `:=` with tag on the left → `write`; line starts with a write mnemonic → `write`; raw XML → look back ≤15 lines for `<StlToken Text="X">` → `IsWriteInstruction` ? write : read; XML operand without recoverable token → `"unknown"`; else `read`.
- `StartsWriteMnemonic` (`:87-107`): first char ∈ `= T t S s R r` followed by whitespace/quote/EOL — the whitespace guard keeps `SLD`, `RND`, `SET`, `==I` from matching. `IsWriteInstruction` (`:111-127`): `Assign/Transfer/Set/Reset` and `=/T/S/R`.
- Tests: `StlAccessClassifierTests.cs` (17).

### 5.3 `ProjectTreeWalker` — `Openness\ProjectTreeWalker.cs` (578 lines)
- `Walk(project, plcNameFilter)` (`:19-80`): `project.Devices` → root `Device` nodes (`Details["Path"]=device.Name`) → `WalkPlcSoftware` children. Filter matches **device name OR PLC-software name** (case-insensitive); device-name match keeps all its PLC software, software-name match narrows. Produces `ProjectTreeNode{Name, NodeType, Details, Children}`; block nodes carry a deterministic `Path` (`PLC/Blocks/Folder/Block`, `PLC/Units/U/Blocks/...`). Heavy: one attribute read per item — the reason `ProjectScanReader` exists.

### 5.4 `ProjectScanReader` — `Openness\ProjectScanReader.cs` (119 lines)
- `Read(project)` → `{name (joined device names), plcNames[], deviceNames[], plcDevices[{deviceName, softwareName}], blockCount, tagTableCount}` by **counting compositions only** (no `Name` reads). Rationale (`:11-21`): the old deep scan took ~60 s/device on a cold project (57 devices ≈ 1 h) and was killed by the timeout. Host maps via `ScanResultMapper.Map` (`TiaMcpServer\Worker\ScanResultMapper.cs:19-41`, adds `version`/`displayName`/`deviceCount`). `ScanProjectTreeParser.cs` (+ its 8 tests) is **dead code** — only referenced by `ScanProjectTreeParserTests.cs`.

### 5.5 `PlcBlockCompare` / `TagTableCanonicalText` (host, compare-only) — see §4.M. `Compare` (`PlcBlockCompare.cs:58-116`): name-keyed (lowercase), `NormalizeSource` = trim-end per line + drop trailing blanks; empty source on one side → note "not readable on side X (uncompiled or know-how protected)". `TagTableCanonicalText.Render` (`:41 lines`): `TABLE "name" (/folder)`, optional `DEFAULT`, `  TAG "n" : type := addr  // comment` sorted by name, `  CONSTANT "n" : type := value`.

### 5.6 Code-index cache — `Openness\CodeIndexCache.cs` + `BlockCodeIndexer.cs`
- `BlockCodeIndexer.GetOrBuild(project, projectPath, plcName)` (`:53-57`) → `CodeIndexCache.GetOrBuild(key, build)`; `Build` (`:21-45`) walks `PlcSoftwareFinder.Filter` → `WalkBlockGroup` → `TryIndex` (export → on failure `KnowHowAutoUnlock.TryUnprotect` + retry). `MaxBlocks = 2000` (`:19`). Blocks are stamped with the **device** name, not `PlcSoftware.Name` (stale after device copy, `:35-40`). `IndexBuildResult{Blocks, SkippedProtected, TotalBlocks, SkippedBlocks["NAME (reason)"]}`. Export route V21: `ExportAsDocuments` → fallback `Export(FileInfo, ExportOptions.WithDefaults)` (`:163-176`); legacy: `Export(FileInfo)` only (`:151-155`). Temp dirs `%TEMP%\tia-mcp-code-<guid>`.

### 5.7 `BlockRereadResponse` / `ShownBlocksCache` — see §2.8. Note text at `BlockRereadResponse.cs:27-30`.

### 5.8 `OpennessWorkerClient` — see §2.2–2.6. `SendAsync` is the single funnel; per-op `*Async` methods differ only in the request they build and the empty-payload default (`"{}"`, `"[]"`, `""`, `"Import succeeded"`). `SendBoundProjectRequestAsync` (`:1798-1830`) is the generic bound-project helper used by all tag/lifecycle/subnet/group/online/download calls. `CanBind`/`TryReadProjectPath` (`:1832-1882`) implement `forceRebind` and post-create/save-as rebinding.

### 5.9 Download logic — `Openness\PlcDownloadService.cs` (910 lines), `DownloadPromptPolicy.cs`, `DownloadRouteScoring.cs`, `DownloadMarker.cs`, `PlcDbShield.cs`, `PlcValueProtector.cs`
- Entry `Run` (`:33-345`): resolve unique PLC + owning device (`PlcSoftwareFinder.ResolveUnique`; S7-1200 expose the provider only on device items → `ResolveProvider` walks all `DeviceItems`, `:388-399`); read `Configuration`; collect stale blocks/types; enumerate + rank routes (`/24` subnet proximity, `DownloadRouteScoring.cs:12-21`); `confirm=false` → readiness report incl. planned route and returns; `confirm=true` → if inconsistent and `ConsistentBlocksOnly`: refuse when `autoCompile=false`, else block-scoped compile each stale object (abort on first compile error **before** touching the CPU, `:123-156`).
- **Value protect** (`PlcValueProtector.cs`): `valueProtect=true` (default) snapshots every global DB over S7 (Sharp7, ISO-on-TCP, rack 0 slot 1, 64 KB max buffer, `:43-49`) before the transfer and restores byte-exact in `finally`; DBs whose **online size changed** are skipped and named (`:19-22`). If the snapshot is empty the download runs **unprotected but says so loudly** (`:309-322`).
- **Changed-only / shield** (`PlcDbShield.cs`): scope `"changed"` exports+deletes **unchanged** global DBs offline (unchanged = all timestamps ≤ the per-PLC `DownloadMarker` and `IsConsistent`; no marker = baseline = nothing shielded), forces `ConsistentBlocksOnly=false`, downloads via the `AllBlocksDownload` route, re-imports in `finally`. Scope `"shield"` shields **all** global DBs. Know-how-protected DBs can't be exported → stay in scope and are named. Instance DBs never shielded.
- **Prompt policy** (`DownloadPromptPolicy.cs:60-148`, pure, unit-tested): `StopModules→StopAll/NoAction`, `StartModules→StartModule/NoAction`, `DataBlockReinitializationOrKeepActualValues→KeepActualValues/StopPlcAndReinitialize`, **`DataBlockReinitialization` with keep=true → `AbortRequested`** (an earlier "NoAction" guess wiped live DBs on 2026-10-20, `:76-86`), `ConsistentBlocksDownload` left **unanswered** for delta/shield (answering `ConsistentDownload` forces a whole-program transfer), `AllBlocksDownload→DownloadAllBlocks` for shield, `CheckBeforeDownload→Checked=true`, `UserManagementDownload→KeepOnlineUserManagementData`, `ActiveTest*→AcceptAll` only if `abortActiveTests`, `DifferentTargetConfiguration→AcceptAll`. Unhandled types → TIA default (may refuse).
- `Download(...)` is invoked via **reflection** (`:237-250`: 4-arg method whose 2nd param is `DownloadConfigurationDelegate`) because the delegate types are not on every worker's compile-time reference. CPU password via an `OnlineLegitimation`/password handler attached before `Download` (`:218-221`; git history `1178b90`, `d1d1cee`). Success states: `Success|Information|Warning`. Marker written only on success (`:339-343`) to `%LOCALAPPDATA%\TiaMcpServer\download-markers.json`.
- Attributed in-source to the MIT-licensed `TIA_Portal_Openness_MCP` (bulaofen0036-coder) for route selection and the prompt table (`:19-23`, `DownloadPromptPolicy.cs:55-56`).

### 5.10 Auto-compile of inconsistent blocks on read — `Openness\ConsistencyAutoHeal.cs` + `ConsistencyText.NeedsCompile` + `CompilePostcondition.cs`
- `NeedsCompile(isConsistent, codeModified, interfaceModified, compiled)` = `!isConsistent || codeModified > compiled || interfaceModified > compiled` (`ConsistencyText.cs:31-32`). The timestamp gate exists because a plain GUI code edit keeps `IsConsistent=true` yet exports the **last compiled** source silently (`ConsistencyAutoHeal.cs:10-21`).
- `EnsureConsistent(block, blockPath)` (`:39-76`): compiles the single block via `CompileChecker.CompileObject`, memoized per `(blockPath, CodeModifiedDate)`; throws with the compiler errors if it fails; returns the `[auto-compiled]` note otherwise. Used by `get_block_content`/`read_block_interface` (and `read_batch`); **not** by bulk extraction.
- `CompilePostcondition.VerifyBlock/VerifySoftware` (`CompilePostcondition.cs:19-86`): after `update_block_logic` (block scope + re-export check) and `update_type_content` (whole software scope) — advisory, never throws/reverts.

### 5.11 Know-how handling — `Openness\KnowHowPasswordStore.cs`, `KnowHowUnlocker.cs`, `KnowHowAutoUnlock.cs`
- Store (`KnowHowPasswordStore.cs`): JSON map `normalized project path → password` at `%AppData%\tia-mcp\knowhow.json` (**plaintext**), env override `TIA_KNOWHOW_PASSWORD`, `Resolve(explicit, projectPath)` order arg → file → env (`:57-65`), `ToSecureString` (`:68-81`).
- Explicit unlock (`KnowHowUnlocker.cs:18-69`): no `IsProtected` API → `Unprotect` attempted on every block; success ⇒ was protected + correct password; exception ⇒ already unprotected or wrong. `PasswordLikelyIncorrect = Unprotected==0 && Failed>0`. Guard `#if !LEGACY_TIA` was **removed** after reflecting that V16/V18 expose the same `Protect/Unprotect(SecureString)` (`:40-46`) — contradicts FIXES §4 ("V21-only").
- **Inconsistency:** transparent auto-unlock on read (`KnowHowAutoUnlock.cs:24-42`) **still** returns `false` under `LEGACY_TIA` ("requires the V21+ Openness API"). So on V16/V18 the explicit tool works but `get_block_content`/`search_code` never auto-unlock; the legacy `BlockExporter` path has no auto-unlock call at all (`BlockExporter.cs:50-57`).

### 5.12 HMI screen export fallback chain + `HmiScreenXmlParser`
- `HmiScreenExporter.ExportScreenToXml` (`HmiScreenExporter.cs:180-298`), all via reflection because HMI types differ per version: (1) `ExportAsDocuments(DirectoryInfo, string)` (V21+), (2) `Export(FileInfo, ExportOptions)`, (3) `Export(FileInfo)`, (4) scan the temp dir for a file containing `<Screen `/`Hmi.Screen.Screen`/`HmiScreen`, else the largest file. Error lists every attempt. HMI software detected by type-name substrings `HmiSoftware|HmiTarget|UnifiedHmiSoftware|ScreenProvider` (`:83-90`); screens via `Screens` collection then `ScreenFolder`/`Folders` recursion. `HmiScreenReader.cs` header: V21+ `Siemens.Engineering.WinCCUnified.dll` (`HmiTarget → HmiSoftware → Screens`), V16–V18 `Siemens.Engineering.Hmi` (`HmiSoftware → HmiScreen`).
- `HmiScreenXmlParser.Parse(xml)` (`HmiScreenXmlParser.cs:53+`): matches element names by **suffix** (`Hmi.Screen.IOField` → `IOField`; `HmiButton` ends-with `Button`) against a `ScreenItemTypes` set covering V16 (`Hmi.Screen.*`), V18/Unified (`Hmi*`), and plain/V21 names (`:25-51`). Returns `HmiScreenItemInfo`s (animations, events, fonts, texts, links, colors per `Program.cs:2054-2056`). When it yields nothing, `browse_hmi_screens` detail mode dumps raw XML to `%TEMP%\hmi_screen_<device>_<screen>.xml` and reports the path (`Program.cs:2077-2085`) — this temp file is not cleaned up.

### 5.13 Other worker files (one-liners)
`PlcSoftwareFinder`/`PlcSoftwareLocator`/`PlcNameMatcher` (device-or-software name resolution, tolerant), `BlockTargetResolver` + `BlockAddress` (path forms: `Block`, `PLC/Block`, `PLC/Blocks/F/Block`, `PLC/Units/U/Blocks/F/Block`; `[OB1]`-style suffix stripped; ambiguous bare names error), `BlockGroupPathGuard`, `TagTableFilter` (`ByFolder`/`ByName`), `TagSearchReader`, `TagTableReader`, `TagTableExporter`, `TagMutationService` (atomic per op; `#if LEGACY_TIA` variant at `:94-102`), `BlockImporter` (`#if LEGACY_TIA` import variant `:28-45`), `BlockDeleter`, `BlockGroupService`, `BlockInterfaceReader` (`#if LEGACY_TIA` `:62-92`), `CompileChecker` (compile via `ICompilable` service, reflective message-path read; `CompileMethodFinder`), `ConnectionReader`, `HardwareConfigReader`, `HardwareIoMapReader`, `IoTagIndexResolver`, `IoDetailBudget`, `IoReadState`, `EquipmentCatalogSearcher` (V16 ✗), `NetworkDeviceCreator`/`Configurator`, `SubnetLifecycleService`/`Validator`/`ConnectedNodeGuard`, `ProjectLifecycleService`, `ProjectReopenPolicy`, `HmiTagTracer`, `HmiScreenImporter` (`#if LEGACY_TIA` `:34-75`), `PlcInventoryReader`, `PlcTypeExporter`/`ListReader`/`Updater`/`NamePreflight`, `TreePagination` (legacy `maxNodes/skip`), `TreeCursorPaging` (bounded, `DefaultMaxNodes=2000`, opaque cursor bound to depth+startPath), `UdtInconsistencyHint`, `ConsistencyText`, `Sharp7.cs`.

### 5.14 Other host files
`ReadBatchCatalog` (whitelist + required fields, `MaxBatchSize=25`), `ReadBatchBudget` (`MaxItemChars=20_000`, `MaxBatchChars=150_000`, `FailureDetailRescueChars=2_000`, failure-preserving ladder: drop success payloads → truncate failure detail head-kept → collapse warnings → terminal clamp), `WriteBatchCatalog` (`MaxBatchSize=10`; excludes `update_block_logic`, `update_type_content`, subnet ops, `start/stop_plc` by design), `WriteBatchSnapshot` (inside `WriteBatchCatalog.cs`: state fingerprint + targets), `ScanResultMapper`, `ScanProjectTreeParser` (dead), `Diagnostics\*` (doctor; `SystemInterfaces.cs` has `IRegistryReader`/`IFileSystemProbe`/`IUserIdentity`/`IProcessLister` abstractions for fake-able tests; `DoctorTextRenderer`/`DoctorJsonRenderer`).

---

## 6. Tests

- Project `TiaMcpServer.Tests` (net8.0, xunit 2.9.0, VSTest 17.10.0, coverlet). Command (implied, not run): `dotnet test TiaMcpServer.Tests`.
- **49 test files** in `TiaMcpServer.Tests\*.cs`; **381 `[Fact]` + 42 `[Theory]` = 423 test methods** (Theories expand to more cases).
- **All tests are Siemens-free**: no test file has a `using Siemens…`; the csproj link-compiles selected Siemens-free sources from host and worker (`TiaMcpServer.Tests.csproj:24-65`) — host: `OpennessWorkerClient`, `ScanProjectTreeParser`, `ScanResultMapper`, `PlcBlockCompare`, `TagTableCanonicalText`, `ReadBatchCatalog/Budget`, `WriteBatchCatalog`, `AuditLogger`, `WriteSafetyService/Tooling`, 7 tool classes, `Diagnostics\**`; worker: `DownloadPromptPolicy`, `DownloadRouteScoring`, `UdtInconsistencyHint`, `ConsistencyText`, `CompileMethodFinder`, `BlockSourceReconstructor`, `StlAccessClassifier`, `TagTableFilter`, `TreePagination`, `TreeCursorPaging`, `BlockGroupPathGuard`, `PlcTypeNamePreflight`, `SubnetLifecycleValidator`, `ConnectedNodeGuard`, `PlcNameMatcher`, `IoDetailBudget`, `ProjectReopenPolicy`, `BlockRereadResponse`, `ShownBlocksCache`. Tool classes are exercised with the real `OpennessWorkerClient` against a non-existent worker (so worker-dependent paths return `"Error: …"` quickly) — see `WriteToolSafetyTokenTests`, `TagOperationsToolTests`, etc.
- Largest suites: `BlockSourceReconstructorTests` (44), `DoctorTests` (38), `TreeCursorPagingTests` (23), `ReadBatchTests` (22), `SubnetLifecycleValidatorTests` (18), `StlAccessClassifierTests` (17).
- **Known pre-existing failures**: FIXES §10/§11/§12/§14 repeatedly state "N passed / **5 pre-existing failures**" (158/5, 209/5, 222/5, 227/5). The failing tests are **not named** anywhere in `tia-portal-mcp` (grep for `pre-existing|known fail|fails on baseline` → no test-side hits). Treat the current suite as "expect ~5 red, identity unknown" and re-baseline after porting. Compare-related tests (`PlcBlockCompareTests` 6, `TagTableCanonicalTextTests` 6) and `ScanProjectTreeParserTests` (8, dead code) can be dropped with their subjects.
- Not covered by tests at all: every Siemens-bound worker class (exporters, download service, shield, value protector, know-how, HMI, xref), `PlcDownloadService`, `TiaPortalSession`, `AssemblyResolver`, `TiaVersionDetector`.

---

## 7. V16 / V18 / V21 differences noted in the repo

| Aspect | V16 | V17–V20 ("Legacy") | V21+ | Source |
|---|---|---|---|---|
| Worker exe | `TiaMcpServer.OpennessWorker.V16.exe` | `TiaMcpServer.OpennessWorker.Legacy.exe` | `TiaMcpServer.OpennessWorker.exe` | `OpennessWorkerClient.cs:2108-2121` |
| Defines | `LEGACY_TIA;LEGACY_TIA_V16` | `LEGACY_TIA` | — | csproj `DefineConstants` |
| Compile reference | single `Siemens.Engineering.dll` (hardcoded V16 path) | single `Siemens.Engineering.dll` (hardcoded V18 path) | split `Siemens.Engineering.Base.dll` + `…Step7.dll` (`PublicAPI\V21\net48` or `ref\` stubs) | csproj `Reference` items |
| Runtime DLL dir | compile-time const V16 PublicAPI | compile-time const V18 PublicAPI | detected (`TiaPortalV21Dir` / registry / process) | `AssemblyResolver.cs:86-95` |
| Assembly resolve | only the `Siemens.Engineering` request is redirected; sub-assemblies (`Siemens.Engineering.Contract`) fall through to the GAC | same | split DLLs loaded by name | `AssemblyResolver.cs:72-81` |
| PublicAPI layout | `PublicAPI\V16` | `PublicAPI\V18` (…) | `PublicAPI\V21\net48` (or flat) | `TiaVersionDetector.cs:240-264` |
| Worker methods | **52** (no `search_equipment_catalog`, `add_network_device`, `configure_network_device`, `read_cross_references`, `tag_xref`, `call_graph`) | 58 | 58 | `Program.cs:88-95, 834, 1142` |
| V16 csproj source excludes | `CrossReferenceReader.cs`, `EquipmentCatalogSearcher.cs`, `(NetworkDeviceManager.cs — nonexistent)`; `XrefWalker.cs` is compiled but does not reference `CrossReferenceReader` | none | none | `…V16.csproj:29-33` |
| Block export | `Export(FileInfo, ExportOptions.WithDefaults)` only (no `ExportAsDocuments`, no auto-unlock) | same | `ExportAsDocuments` → `Export(FileInfo)` fallback; DBs forced onto the XML route (`:59-75`); auto-unlock retry | `BlockExporter.cs:50-94`; `BlockCodeIndexer.cs:151-187` |
| Block import / interface read / tag mutation / HMI import | `#if LEGACY_TIA` variants (legacy API shapes) | same | V21 shapes | `BlockImporter.cs:28-45`, `BlockInterfaceReader.cs:62-92`, `TagMutationService.cs:94-102`, `HmiScreenImporter.cs:34-75` |
| Block interface export format | XML | XML | `.s7dcl` (+ XML) | `README.md:18`; `ReadBlockInterfaceTool.cs:12` |
| Know-how explicit unlock | works (guard removed) | works | works | `KnowHowUnlocker.cs:40-46` |
| Know-how **auto**-unlock on read | **disabled** (`#if !LEGACY_TIA`) | **disabled** | enabled | `KnowHowAutoUnlock.cs:24-42` |
| HMI API | `Siemens.Engineering.Hmi` (`HmiSoftware → HmiScreen`); API read "fails entirely on V16" → XML export + parser fallback | same | `Siemens.Engineering.WinCCUnified.dll` (`HmiTarget → HmiSoftware → Screens`); `ExportAsDocuments` available | `HmiScreenReader.cs:11-14`; `Program.cs:2054-2057`; `HmiScreenExporter.cs:197-219` |
| HMI XML element naming | `Hmi.Screen.IOField` (namespaced) | `HmiButton`/Unified names | plain names | `HmiScreenXmlParser.cs:11-24` |
| Download | `DownloadProvider` present (verified on real V16/V18 DLLs); `Download(...)` via reflection | same | same | `PlcDownloadService.cs:14-20` |
| Project file extensions | `.ap16` | `.ap17`–`.ap20` | `.ap21`+ | `ProjectSessionBinding.cs:18-30` (any `.ap<digit>`) |
| `tiaVersion` accepted values in tool descriptions | "16, 18, 21" | routed via 17–20 range (unverified on real TIA — FIXES §12) | 21+ | all tool files; FIXES `:201-203` |
| SupportedVersions probe list | `{21, 19, 18, 16}` (V17/V20 absent — only found via running-process detection) | | | `TiaVersionDetector.cs:13` |
| Registry install probes | same three layouts for all | | | `TiaPortalInstallationCheck.cs:72-77` |
| Packaged / shipped | **no** | **no** | yes (nupkg + zip) | §1.5 |

---

## 8. Open questions / risks (things to know before merging)

**Packaging / deployment**
1. **Only the V21 worker is built by the host csproj and shipped by CI.** V16/V18 support depends on the repo-checkout fallback in `LocateWorkerExecutable` (walk up to find `<ProjectDir>\bin\{Debug|Release}\net48\`). A Super Tia release that copies only `openness-worker\` will silently lose V16/V18 unless Legacy/V16 are also built, copied (e.g. into `openness-worker\`), and whitelisted. The doctor's `worker-binaries` check already expects all three (`WorkerBinariesCheck.cs:15-20`).
2. Legacy/V16 csproj have **hardcoded HintPaths** to `C:\Program Files\...\Portal V18\PublicAPI\V18\Siemens.Engineering.dll` and `...\Portal V16\...` — no property/env override and no stub fallback. `dotnet build TiaMcpServer.sln` fails on machines without both V16 and V18 (CI never builds these two, so it is unnoticed). The `TiaPortalV18Dir` property in `Directory.Build.props` is unused.
3. V16 csproj excludes a **nonexistent** `NetworkDeviceManager.cs` while compiling `NetworkDeviceCreator.cs`/`NetworkDeviceConfigurator.cs` (whose callers are `#if !LEGACY_TIA_V16`). Either dead code in V16 or a latent V16 compile break; unverified (no build run).
4. `Program.cs:13-89` (host) contains a Siemens `AssemblyResolve` handler that the .NET 8 host never needs — remove when porting.
5. `global.json` uses `rollForward: latestMajor` — a .NET 9/10 SDK will happily build it; the README promises ".NET SDK 8".

**Trust / approval**
6. Every rebuild of **any** worker changes its SHA-256 and re-arms TIA's "Business access" prompt until the whitelist is refreshed (`scripts\tia-openness-whitelist.ps1`). Super Tia's rename of the worker exes must keep the ps1/`WhitelistCheck` regex in sync (`^TiaMcpServer(\.OpennessWorker(\.(Legacy|V16))?)?\.exe$` appears in `tia-openness-whitelist.ps1:53` and `WhitelistCheck.cs:18-20`), and the "Approve Always" button lives in **tia-agent** (`src/views/Overlay/System.tsx`, IPC `tia:whitelistOpenness`), not in this repo.
7. Two copies of the V21 worker exist after a build (source `bin\Debug\net48\` and the copied `openness-worker\`); the whitelist script registers **both paths** because each is a distinct `Path` entry.
8. The whitelist writes under **every** installed TIA version key, relying on the claim that over-whitelisting is harmless.

**Security / data on disk**
9. `%AppData%\tia-mcp\knowhow.json` stores know-how passwords in **plaintext** (keyed by project path). Also `TIA_KNOWHOW_PASSWORD` env var. The `knowhow_unlock` tool has **no preview/confirm/audit**.
10. `update_type_content`, `create/update/delete_subnet`, `download_plcs`, `start_plc`/`stop_plc`, `compile_check` are mutating but **not audited** and have only a `confirm` flag (no `safetyToken`). `download_plcs` additionally has no `projectPath` parameter (always the open project).
11. Only two tools carry MCP SDK `ReadOnly`/`Destructive` annotations (`WriteBatchTools.cs:32, 106`); clients cannot otherwise tell read from write tools.
12. Temp artefacts: `%TEMP%\hmi_screen_<dev>_<screen>.xml` (not cleaned), `tia-mcp-shield-<guid>` (DB exports — deleted in `Unshield`? verify), `tia-mcp-type-update-<guid>.xml` (deleted in finally). Passwords for `download_plcs` travel as plain strings in the worker JSON.
13. Host logs `[TIA-VERSION] …` and `[TIA worker] …` to stderr on every call; `worker_status`/`doctor` expose install paths. Fine for MCP stdio, but noise if Super Tia captures stderr.

**Behavioural gotchas to preserve (or consciously change)**
14. Error convention: host methods return the **string** `"Error: …"` rather than throwing; callers string-match `StartsWith("Error:")` (case-insensitive in most tools, ordinal in `SendAsync` consumers like `ReadBatchAsync`/`DownloadPlcsTool`). Porting must keep this or replace it uniformly.
15. `get_block_content` returns a **skip note** on repeat reads of an unchanged block; `forceRefresh` is internal only. Any Super Tia feature that needs the real source (diffs, indexing) must pass `forceRefresh=true` through a new parameter or a separate method.
16. Read paths **mutate**: `get_block_content`/`read_block_interface` auto-compile stale blocks (disclosed in-band); `tag_xref`/`call_graph`/`read_cross_references` compile the project; `read_block_interface` legacy vs V21 export formats differ.
17. `scan_open_projects` and any `tiaVersion` switch **kill and respawn** the worker (one live worker at a time). `TIA_PREFERRED_VERSION` is only set when `tiaVersion != 0`; the V21 worker's auto-detect picks the **newest installed** version, not the one with the open project — if V21 is installed but the project is open in V18, auto-detect attaches to the wrong instance unless `tiaVersion=18`/`TIA_VERSION_FILE` is used.
18. `WorkerCache` keys include `tiaVersion` as sent (`null` for auto) — a 30 s window where a call with `tiaVersion=21` and one with `null` are cached separately.
19. `CodeIndexCache`/`BlockCodeIndexer` cap at **2000 blocks**; `TreeCursorPaging` caps pages at 2000 nodes; `ReadBatchBudget` truncates at 20k/150k chars — all silent-ish (markers only).
20. `downloadScope="shield"` is accepted by the worker (`DownloadPromptOptions.IsShieldScope`) but **undocumented** in the `download_plcs` description.
21. The README is stale: tool count (61/42 vs 81), no mention of `tiaVersion`/V16/V18 workers, `read_batch`/`write_batch`, `download_plcs`, `start/stop_plc`, subnets, block groups, HMI tools, `doctor`, `worker_status`, `compare_plc_blocks`, the code-index cache, or the re-read skip note. "Run Locally" still says "Start TIA Portal V21 first".
22. V17/V19/V20 routing to the Legacy (V18-built) worker is an **unverified assumption** (FIXES §12, `:201-203`); V19 is in `SupportedVersions` but no worker is compiled against it.
23. `ScanProjectTreeParser.cs` (+8 tests) is dead code; `tia_mcp_err.txt`/`tia_mcp_stderr.txt` and `verify_tmp\` folders are committed leftovers; `graphify-out\` is stale (built from `a0c470e8`).
24. `Directory.Build.props` is the only place `TiaPortalV18Dir` is defined and nothing reads it; `TiaPortalV16Dir` does not exist at all.
25. Compare removal checklist (§4.M) must also drop `extract_plc_blocks`/`extract_plc_types` from the worker switch, the `"extract_plc_blocks"` 10-minute timeout comment, and the `PlcBlockCompare`/`TagTableCanonicalText` link lines in the test csproj — while keeping `BlockSourceReconstructor`'s DB branch (it serves `get_block_content` for DBs on every version).

**Licence / attribution**
26. `LICENSE` is MIT (1,095 bytes). `PlcDownloadService`/`DownloadPromptPolicy` credit the MIT-licensed `TIA_Portal_Openness_MCP` (bulaofen0036-coder); `Sharp7.cs` is the Sharp7 S7 client (its own licence header — check before relicensing); `BlockSourceReconstructor` ports the user's own Python parser (`Extract_PLC_Data_GUI/extract_plc_full.py`). README "Check other tools" links to `Czarnak/tia-git-addin` and `Czarnak/totally-integrated-claude`; `CompilePostcondition` cites "upstream Czarnak's BlockImporter discipline" — the fork parent is `D:\Tools\upstream-tia-portal-mcp` (not inspected).
