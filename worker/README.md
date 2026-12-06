# Super Tia worker (C#)

The worker gives the Super Tia agent everything that must touch TIA Portal: an MCP server (host) with the TIA
Portal tools, the analysis tools and the roll-out engine of TiaMerge, which drives one Openness worker process per
TIA Portal version. The TIA Portal tools are ported from the MIT-licensed `tia-portal-mcp` (see
`LICENSE-tia-portal-mcp`), with the Compare feature removed; the roll-out engine is `TiaMerge.Core` taken over as it
is; the analysis layer is ported from the Python host of tia-agent.

TIA Portal V16, V18 and V21 are supported: the same Openness source is compiled three times, once against each
version's `Siemens.Engineering*.dll`.

## Layout

```
worker/
  SuperTia.Worker.sln
  Directory.Build.props         Deterministic, PathMap, TiaPortalV16Dir / V18Dir / V21Dir defaults
  src/
    SuperTia.Contracts/         netstandard2.0  request/response + DTOs shared by host and worker
    SuperTia.Openness/          ONE source folder, THREE projects:
      SuperTia.Openness.V16.csproj   net48, Siemens.Engineering.dll (V16), LEGACY_TIA;LEGACY_TIA_V16
      SuperTia.Openness.V18.csproj   net48, Siemens.Engineering.dll (V18), LEGACY_TIA
      SuperTia.Openness.V21.csproj   net48, Siemens.Engineering.Base.dll + .Step7.dll (V21)
      -> all three build SuperTia.Openness.dll into bin\<Configuration>\v16|v18|v21\
      Openness/   the TIA Portal tools (blocks, tags, hardware, HMI, download, project lifecycle)
      Merge/      TIA Portal calls of the roll-out (snapshot, sync, rollback, HMI tags) and MergeService
    SuperTia.Worker/            net48 console exe: the STABLE STARTER SuperTia.Worker.exe
    SuperTia.Merge.Core/        netstandard2.0, no dependencies: TiaMerge's engine (diff, plan, sync order,
                                backups, rollback, window logic, HMI tags) and the win.* / hmi.* / cli.* actions
    SuperTia.McpServer/         net8.0 MCP host: tools, worker client, write safety, audit, analysis, doctor,
                                approve
  tests/SuperTia.Tests/         net8.0 xunit: the ported worker tests, the analysis tests, the doctor, approve
  tests/SuperTia.Merge.Tests/   TiaMerge's 605 tests plus the tests of the engine API
  scripts/                      build-and-approve
```

## Build and test

```
dotnet build worker\SuperTia.Worker.sln -c Release
dotnet test  worker\tests\SuperTia.Tests       -c Release
dotnet test  worker\tests\SuperTia.Merge.Tests -c Release
```

Close Super Tia before a build: a running host locks `SuperTia.McpServer.exe` in the output folder.

The build needs TIA Portal V16, V18 and V21 installed (the real Openness DLLs are the compile references; they
are never copied into the output). Override the folders with the environment variables `TiaPortalV16Dir`,
`TiaPortalV18Dir`, `TiaPortalV21Dir` (or `/p:` on the command line).

The build produces ONE ready-to-run folder, `worker\bin\<Configuration>\`:

```
SuperTia.McpServer.exe (+ .dll, .deps.json, .runtimeconfig.json, Microsoft.Extensions.*, ModelContextProtocol.*)
SuperTia.Contracts.dll
SuperTia.Merge.Core.dll
SuperTia.Worker.exe            the stable starter (never changes between releases)
v16\ SuperTia.Openness.dll + SuperTia.Contracts.dll + SuperTia.Merge.Core.dll + System.Text.Json and its dependencies
v18\ ...
v21\ ...
```

Run the host with `SuperTia.McpServer.exe` (MCP over stdio), `SuperTia.McpServer.exe doctor` (self-diagnosis, no
TIA Portal contact), `SuperTia.McpServer.exe approve` (see below) or `SuperTia.McpServer.exe merge <command>` (the
old `tiamerge` commands). Never ship or copy `Siemens.Engineering*.dll` into this folder.

## The stable starter

TIA Portal approves ONE exact program file for Openness access (path + modification date + SHA-256) and asks
again for every changed file. `SuperTia.Worker.exe` therefore contains no TIA code and is built without debug data
and with a fixed version (`1.0.0.0`), so it stays byte-identical between Super Tia releases and one approval holds. It

1. decides the TIA major version: `--tia-version <n>`, else the `TIA_PREFERRED_VERSION` environment variable (set
   by the host), else auto-detect (newest installed version that has an assembly folder next to the starter);
2. registers an `AppDomain.AssemblyResolve` handler that loads `Siemens.Engineering*` from that version's Openness
   folder (`TiaPortalV<nn>Dir` environment variable, registry, default folder);
3. loads `v16\`, `v18\` or `v21\SuperTia.Openness.dll` from its own folder and runs its `Program.Main(string[] args)`
   (the JSON-over-stdin/stdout worker), exiting with its exit code.

Version routing: 16 -> v16, 17..20 -> v18, 21+ -> v21; auto-detect takes the newest installed version.
Do not add references (projects or packages) to `SuperTia.Worker.csproj`: every reference is baked into the starter
and would change its hash. Keep `DebugType=None`, the fixed version and
`IncludeSourceRevisionInInformationalVersion=false`.

## Approve in TIA Portal

TIA Portal keeps its allow list per version under
`HKLM\SOFTWARE\Siemens\Automation\Openness\<version>\Whitelist\<exe name>\<Entry>` with the string values `Path`,
`DateModified` (the file's last write time in **UTC**, `yyyy/MM/dd HH:mm:ss.fff`) and `FileHash` (SHA-256, base64).
It attaches without asking only when all three are the file's.

```
SuperTia.McpServer.exe approve            approve the starter that lies next to the host (asks for administrator rights)
SuperTia.McpServer.exe approve --dry-run  only tell what would change
```

The command puts the starter into the list of every installed TIA Portal version and refreshes an entry of the
same path whose hash or date is another's. The user reaches it as **Approve in TIA Portal** in the settings of the
app and as `supertia tia approve` on the command line. Without administrator rights it asks Windows for them (the
UAC question) and runs itself again elevated.

Since the starter does not change between releases, this is normally needed once per installation path: the
installer never overwrites a starter that is approved (its date would change).

## The roll-out engine

One `merge` request of the host reaches `MergeService` in the version assembly, which routes the action
(`worker/docs/merge-actions.md`): `cli.*` are TiaMerge's commands (list, init, snapshot, diff, plan, sync,
rollback), `win.*` every step of TiaMerge's PLC window and `hmi.*` every step of its HMI window, each returning the
screen as JSON. Long actions are jobs: the answer gives the job id at once and `job.status` gives its lines,
progress and result; `job.stop` stops a copy after the PLC or panel it is working on. A write (`win.copy`,
`win.undo*`, `hmi.copy`, `hmi.undo*`, `cli.sync`, `cli.rollback`) only runs with `yes = true` after the user
approved the question of the matching `*_confirmation` action.

Every project has a folder of its own under `%LOCALAPPDATA%\SuperTia\rollout\<project>-<hash of its path>\` with
`settings.json` (what `tiamerge.json` was) and the state folder it names (snapshots, plans, backups, reports, logs).
