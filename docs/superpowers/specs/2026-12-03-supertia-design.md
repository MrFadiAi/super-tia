# Super Tia - design

**Date:** 2026-12-03
**Status:** built without a question round (the user asked for non-stop building). Every decision marked **[my call]** can be changed later; the task ledger is in `docs/supertia/PLAN.md`.
**Project folder:** `D:\Tools\SUPER TIA`

## 1. What the user asked for

> "I have 2 projects, D:\Tools\tia-agent and D:\Tools\TIaMerge. tia agent is running on really slow agentic software, and tia merge also. So I want them both to be 1 project, which will live on https://github.com/anomalyco/opencode. Terminal or the app of opencode. So also want to rebrand the name of opencode to Super Tia and use it as coding agent for TIA Portal that can do the same stuff. And I want to have all features of D:\Tools\tia-agent except the compare feature because it does not work there. And I want it to have all features of D:\Tools\TIaMerge because it works there very well. Make the plan and specs and docs so every task will be there noted. Non stop just keep building it till it work 100%. It should run and work on TIA Portal v16 and v18 and v21. Don't forget any feature of D:\Tools\tia-agent or D:\Tools\TIaMerge. They just work but separate. Make them both one project. And don't forget the MCPs they used. Ship the Super Tia for me."

In one sentence: **Super Tia = OpenCode (terminal + desktop app), renamed, with the TIA Portal agent of tia-agent and the roll-out tool TiaMerge built in as one product, on TIA Portal V16, V18 and V21.**

Why (as far as the user said it): the two existing tools work, but each is slow and they are separate; one fast product is wanted.

## 2. Goals, non-goals, anti-goals

Goals

1. **One product, named Super Tia.** Everything the user sees says Super Tia: the command, the terminal UI, the desktop app, the installer, the data folders, the prompts.
2. **Everything tia-agent could do, except Compare** (the PLC block compare screen and its `compare_plc_blocks` tool).
3. **Everything TiaMerge could do**: read, diff, plan, copy, undo, the window with all its screens and rules, HMI tags, the grid.
4. **TIA Portal V16, V18 and V21** for all of it. (TiaMerge today is V18 only.)
5. **The MCP servers that were used** stay available: the TIA Portal worker is built in, the others are one click away.
6. **Fast.** No Python host any more; the agent loop is OpenCode's own.
7. **TIA Portal's trust question answered once**, not after every update.

Non-goals

- Renaming OpenCode's internal package names (`@opencode/*`) and environment plumbing. See D1.
- TIA Portal tools on macOS or Linux. Openness is Windows-only; the app runs there, the TIA tools do not.
- The OAPHUB account, usage, coupon and marketplace screens (third-party service of the Dive vendor; see D12).
- Line-by-line merging of two versions of one block (TiaMerge never did this; the unit is a whole object).
- Copying HMI screens between panels. TiaMerge's research showed it crashes TIA Portal V18; not retried.

Anti-goals (a failure even if it technically works)

- Super Tia updating itself into upstream OpenCode, or sending session content, crash reports or usage to opencode.ai.
- A roll-out that is less safe than TiaMerge's: anything that saves the project, downloads, deletes an object, writes a protected object, or writes before the backup exists.
- Losing a tool, a screen or a rule that is listed in the feature matrix (section 7) without it being written there as excluded, with the reason.

## 3. What exists today (verified 2026-12-03)

Full details with file:line citations are in the three inventories under `docs/supertia/inventory/`.

| | tia-agent 0.14.2 | tia-portal-mcp (worker) | TIaMerge 0.5.0 |
|---|---|---|---|
| What | Electron + React app, a fork of OpenAgentPlatform "Dive" | C# MCP server: a .NET 8 host and .NET Framework 4.8 workers | .NET command line + WPF window |
| Brain | Python 3.12 host (FastAPI + LangGraph): 31 built-in tools, skills, RAG, compaction | 81 MCP tools (30 that write), preview + safety token | 605 unit tests, live tests on a project copy |
| TIA versions | V16 / V18 / V21 through the worker | V16, V17-V20, V21+ workers; only the V21 worker is packaged | V18 only |
| Slow because | Python host start-up, a 1.5 GB chat database, a second Openness connection from the Electron side | n/a | full re-reading (made incremental on 2026-11-26) |

Facts the design relies on:

- The Openness API of **all three versions is .NET Framework 4.8**: V16 and V18 ship one `Siemens.Engineering.dll`, V21 ships split DLLs under `PublicAPI\V21\net48`. So every worker is a .NET Framework process, and one assembly cannot serve two versions.
- **TIA Portal approves one exact exe file** (path, modification date, SHA-256 of the content). A rebuilt worker asks again. The allow list is `HKLM\SOFTWARE\Siemens\Automation\Openness\<version>\Whitelist\<exe>\<Entry>` with `Path`, `DateModified`, `FileHash`.
- TiaMerge already solves this with **starters that stay the same file** while the DLLs change (`TiaMerge.exe`, `TiaMergeGui.exe`: no debug data, fixed version, no git stamp).
- OpenCode is `anomalyco/opencode` dev branch, v2.4.4 (commit `f3c155a85d`). Its own name appears about 150,000 times in the source, 68,000 of them in the website. The code base is TypeScript on Bun with Effect, the terminal UI is OpenTUI, the desktop app is Electron with a built-in GUI-plugin system.
- OpenCode's extension points, all used here: internal server plugins (tools, agents, skills, MCP config, system prompt hooks) and built-in GUI plugins (panels, settings pages, commands, dialogs) for the app.
- Test projects for live tests: `D:\Test\Test-projects` (one each for V16, V18, V21). The user opens them in TIA Portal on request.

## 4. Approaches considered

**A. Keep both programs and only give them a new shell.** Super Tia starts TiaMerge and tia-agent as they are and links to them.
Cheapest, but two agents stay, the Python host stays (slow), and nothing is "one project". Rejected.

**B. Rebuild everything in TypeScript inside OpenCode.**
One language and one process, but the TIA Portal work cannot move: Openness exists only as .NET Framework assemblies. TiaMerge's engine (21,500 lines of C#, 605 tests, proven on real projects) would have to be rewritten. Rejected.

**C. (chosen) OpenCode becomes Super Tia, and one C# worker inside the product holds everything that must touch TIA Portal.**
The agent, the UI and the documentation search are native Super Tia code (fast, no Python). One worker program contains the 80 TIA Portal tools of tia-agent, the analysis layer of the Python host, and TiaMerge's engine and window logic. The desktop app gets a "TIA" plugin for the TIA Portal panel, the roll-out, the batch download and the documentation settings.

Trade-off of C: there are two things to build (TypeScript and C#), and the worker must be packaged and trusted. Both are solved below.

## 5. Architecture

```
            Super Tia
  terminal: `supertia`            desktop app: "Super Tia"
  (command line + terminal UI)    (Electron; the same server)
                 \                  /
                  Super Tia server  (TypeScript on Bun = OpenCode core)
                   |- agent loop, sessions, tools, permissions, MCP client
                   |- Super Tia plugin        (packages/supertia)
                   |    brand, prompts, agents, 9 skills, commands,
                   |    MCP wiring, documentation search, migration
                   |- TIA GUI plugin          (packages/gui-plugins/src/tia)
                   |    TIA Portal panel, Roll-out, Batch Download,
                        Docs settings, TIA settings
                            |
                            | MCP over stdio, started automatically
                            v
   worker/  (C#)  SuperTia.McpServer  (.NET 8)
                   |- 80 TIA Portal tools (everything but Compare)
                   |- analysis tools (query_plc_blocks, query_hmi_screens, ...)
                   |- roll-out tools (TiaMerge engine + window logic)
                   |
                   v  one process per TIA version, started on demand
        SuperTia.Worker.exe   (stable starter, .NET Framework 4.8; TIA Portal approves this one file)
                   |- v16\SuperTia.Openness.dll  -> Siemens.Engineering V16
                   |- v18\SuperTia.Openness.dll  -> Siemens.Engineering V18
                   |- v21\SuperTia.Openness.dll  -> Siemens.Engineering.*  V21
                            |
                            v
                     TIA Portal V16 / V18 / V21 (Openness)
```

Repository layout (the OpenCode monorepo stays in place):

| Path | Content |
|---|---|
| `packages/*` | OpenCode packages, rebranded where the user looks |
| `packages/supertia/` | **new**: the Super Tia server plugin, brand constants, documentation search |
| `packages/gui-plugins/src/tia/` | **new**: the built-in TIA GUI plugin of the app |
| `worker/` | **new**: `SuperTia.Worker.sln` - MCP host, Openness (3 versions), stable starter, roll-out engine, tests |
| `docs/supertia/` | **new**: spec, plan/ledger, architecture, testing, inventories, user docs |
| `specs/`, `services/`, `sdks/` | OpenCode's own, untouched |

## 6. Decisions

Each is **[my call]** unless the user asked for it.

**D1. Rebrand depth: everything the user sees; internal names stay. [my call]**
Changed: product name, command (`supertia`), terminal UI, app, installer, window titles, icons, data and config folders (`~/.local/share/supertia`, `~/.config/supertia`, `supertia.json`), project folder `.supertia`, the agent's name in every prompt, all translated strings (about 25 languages). `SUPERTIA_*` environment variables are accepted as aliases of the `OPENCODE_*` ones.
Unchanged: package names (`@opencode/*`), the event/API identifiers, the source-internal names. A full rename touches about 150,000 places and makes every later merge from upstream OpenCode a conflict.

**D2. The Python host is not carried over; its features are rebuilt natively. [my call]**
Its 31 tools map as follows: 7 file tools, `bash`, `fetch` are OpenCode built-ins (`read`, `write`, `edit`, `ls`, `glob`, `grep`, `bash`, `webfetch`); 7 analysis tools move into the worker (D3); 2 documentation tools become Super Tia tools (D10); 7 skill tools become OpenCode's `skill` tool plus one Super Tia `skills` tool; `request_confirmation` is OpenCode's `question` tool; the 4 MCP-management tools are OpenCode's MCP management plus the Super Tia presets.

**D3. The analysis layer lives in the worker, in C#. [my call]**
`extract_plc_blocks`, `query_plc_blocks`, `extract_hmi_screens`, `query_hmi_screens`, `list_extraction_cache`, `trace_tag`, `coverage_gap` are ported from Python to C# in the MCP host. Alternative: port to TypeScript and ship all block XML to the agent process. C# is closer to the data, the worker already parses the same XML, and the xlsx of the HMI tags is easy to read there. Improvement over the old tool: `extract_plc_blocks` can read a PLC **live from TIA Portal** (new: `plcName`) and no longer needs a manual export to a folder first; the folder way stays.

**D4. One stable starter exe for all TIA versions. [my call]**
`SuperTia.Worker.exe` contains no logic: it reads the TIA version from its arguments, points an assembly resolver at that version's Openness folder, and loads `v16\`, `v18\` or `v21\SuperTia.Openness.dll`. It is built without debug data, with a fixed version and no git stamp, so it stays byte-identical between Super Tia updates. The user answers TIA Portal's question once with "Yes to all". (tia-agent needed three approvals, and again after every rebuild.) The installer never overwrites an existing starter that is already approved. "Approve in TIA Portal" (the old "Approve Always" button) is kept as an action that writes the allow list with administrator rights.

**D5. TiaMerge's engine is taken over unchanged; its WPF window becomes the app's Roll-out screens.**
`TiaMerge.Core` (pure logic: diff, plan, sync order, backups, rollback, window rules, HMI tags) is kept as it is. `TiaMerge.Openness` (the calls into TIA Portal) is compiled once per TIA version instead of for V18 only. The window logic that is already free of WPF (`WindowFlow`, `HmiFlow`, `PlcGrid`) is driven through new MCP tools, so the app shows the same screens with the same rules, and the agent can walk the same steps in a conversation.

**D6. Roll-out tools are gated twice.** The engine keeps its own gates (`--yes`, saved project, stale plan, backup first). On top, every roll-out tool that writes asks the user through Super Tia's permission prompt. Read-only roll-out tools (list, read, diff, plan, grid) do not ask.

**D7. Nothing talks to opencode.ai unless the user asks for it. [my call]**
Off by default: auto-update (the terminal command and the desktop updater), session sharing, crash reporting (Sentry). The "OpenCode Console / Go" model gateway is hidden. OpenCode's website links are replaced by the Super Tia docs. Still on: downloading the public model catalogue (models.dev) and the providers the user configures.

**D8. One MCP connection to TIA Portal per Super Tia location; writes are serialized machine-wide.**
OpenCode starts one MCP server per working directory. The worker therefore exists once per location and TIA version, and a machine-wide lock makes sure two sessions never write, compile or download at the same time.

**D9. The compare feature is removed.** `compare_plc_blocks`, its worker methods `extract_plc_types` and the compare-only part of `extract_plc_blocks`, `PlcBlockCompare`, `TagTableCanonicalText`, their tests, and the Compare screen. The bulk block extraction itself is kept and becomes a tool (D3). What the compare tried to do is covered by TiaMerge's "All PLCs next to each other" grid and its diff.

**D10. Documentation search without Python. [my call]**
Old: local neural embeddings with sentence-transformers (Python, torch, a 4-billion-parameter model by default) and sqlite-vec. New: embeddings from any OpenAI-compatible endpoint (Ollama on the same PC included), and when nothing is configured a built-in offline lexical embedding, so the feature works on a clean PC. Files: PDF, TXT, MD, RST, HTML (as before). Same rules: 500 tokens per chunk, 100 overlap, re-index by content hash, source filter, distance limit, embedding cache.

**D11. TiaMerge on V16 and V21.**
The same source, compiled against each version's DLLs, with version switches where the API differs. The window and the engine do not change. What V16 and V21 cannot do is reported by the tool instead of failing silently (the V16 list is known: no compiled cross-references, no equipment catalog, no network device tools).

**D12. Not carried over, with the reason**

| Not carried over | Why | Replacement |
|---|---|---|
| Compare screen and `compare_plc_blocks` | the user said it does not work | Roll-out grid and diff |
| OAPHUB account, plan, usage, coupons, MCP marketplace, login by deep link | a third-party service of the Dive vendor; the login is broken in tia-agent; the machine's `oap_config.json` has `auth_key: null` (never used) | The three MCP servers actually used are presets (D13) |
| The Rust `dive-mcp` file server and the core-js elicitation bridge | empty or dead code in tia-agent | OpenCode built-ins |
| `toolsInPrompt`, `disableDiveSystemPrompt`, `enableLocalTools`, `command_alias.json` | plumbing of the Dive host with no meaning in the new engine | n/a |
| Tauri tree, Docker build files, OAPHUB release scripts | dead | n/a |
| Combined Guide + Code Review in one chat | OpenCode has one mode per session | the `guide` and the `review` mode; `review` also instructs |
| Token popup donut of prompt parts (user / prompt / system / MCP tool descriptions) | the figures do not exist in the new engine | OpenCode's token and context display |

Everything else is in the matrix (section 7).

**D13. The MCP servers that were used.**

| Server | Before | In Super Tia |
|---|---|---|
| `tia-portal` (the C# worker) | configured by hand in `mcp_config.json`, path `D:\Tools\tia-portal-mcp\...` | built in and started automatically; no configuration |
| OAPHUB `Search_MCP`, `Fetch_MCP` (streamable HTTP, with an access token) | in `mcp_config.json` | presets in Settings > MCP: paste the token once |
| OAPHUB `File Uploader` (`npx @oaphub/file-uploader-mcp`) | hidden entry | preset |
| z.ai `web-search-prime`, `web-reader`, `zread`, `@z_ai/mcp-server` | configured in Claude Code on this PC | presets (paste the z.ai key) |
| `jheilingbrunner` TIA MCP (VS Code extension) | configured in Claude Code on this PC | not needed: Super Tia's worker covers its tools; can still be added |
| any other stdio / HTTP / SSE server | Tools > Add custom | OpenCode's MCP settings and `supertia mcp add` |
| old settings | in `D:\Tools\tia-agent\.config` | **Import from TIA Agent** (Settings > TIA Portal): model, API key, MCP servers with their tokens, custom rules, TIA default version |

## 7. Feature matrix

Status legend: `todo` / `doing` / `done` / `excluded`. The live status is kept in `docs/supertia/PLAN.md`; this is the complete list.

### 7.1 TIA Portal tools (from the worker; `docs/supertia/inventory/tia-portal-mcp.md` §4)

All 80 tools come over unchanged in behaviour, under the MCP server name `tia-portal`: `list_plcs`, `list_blocks`, `browse_project_tree`, `scan_open_projects`, `get_tia_version`, `get_block_content`, `read_block_interface`, `search_code`, `preview_update_block_logic`, `update_block_logic`, `preview_delete_block`, `delete_block`, `create_block_group`, `delete_block_group`, `list_tag_tables`, `find_tags`, `tag_usage`, `export_tag_table_xml`, `export_tag_table_json`, `preview_create_tag_table`, `create_tag_table`, `preview_delete_tag_table`, `delete_tag_table`, `preview_create_tag`, `create_tag`, `preview_update_tag`, `update_tag`, `preview_delete_tag`, `delete_tag`, `preview_create_user_constant`, `create_user_constant`, `preview_update_user_constant`, `update_user_constant`, `preview_delete_user_constant`, `delete_user_constant`, `list_plc_types`, `get_type_content`, `export_plc_type`, `update_type_content`, `read_cross_references`, `tag_xref`, `call_graph`, `hmi_tag_trace`, `read_hardware_config`, `list_connections`, `search_equipment_catalog`, `preview_add_network_device`, `add_network_device`, `preview_configure_network_device`, `configure_network_device`, `create_subnet`, `update_subnet`, `delete_subnet`, `browse_hmi_screens`, `export_hmi_screen`, `preview_import_hmi_screen`, `import_hmi_screen`, `get_project_status`, `preview_open_project`, `open_project`, `preview_create_project`, `create_project`, `preview_save_project`, `save_project`, `preview_save_project_as`, `save_project_as`, `preview_archive_project`, `archive_project`, `preview_close_project`, `close_project`, `download_plcs`, `start_plc`, `stop_plc`, `compile_check`, `worker_status`, `doctor`, `knowhow_unlock`, `read_batch`, `preview_write_batch`, `apply_write_batch`.

Kept behaviour: preview + safety token + `confirm` for the 20 write tools; audit log; 30 s structural cache; code index; auto-compile of a stale block on read with the `[auto-compiled]` note; named `skippedBlocks`; download readiness preview, value protect, changed-only scope, prompt receipts.
Changed on purpose: `compare_plc_blocks` removed (D9); all three version workers are built and shipped (before: only V21 was packaged); the bulk block extraction is a tool (D3).

### 7.2 Agent side (from the Python host; `docs/supertia/inventory/mcp-host.md`)

| # | Feature | In Super Tia |
|---|---|---|
| A1 | Guide mode: read-only, step-by-step instructions, cycle-by-cycle diagnosis, grounding rules | agent `guide` (like OpenCode's `plan`), write tools denied |
| A2 | SCL / STL language preference shown in guide mode | setting "Preferred languages" + guide instructions |
| A3 | Code review mode (IEC 61131-3 review table with score) | agent `review` |
| A4 | Grounding rules in the always-on prompt (`<Grounding_No_Fabrication>`) | Super Tia system prompt |
| A5 | TIA tool guidance in the prompt (`<TIA_Portal_Tools>`: exact PLC names, `tiaVersion`, scoped search, STL mnemonics, self-heal, named blind spots, cheap block reads) | Super Tia system prompt, re-worded for the new tool names |
| A6 | Custom rules (global), always first and last in the prompt | rules file in Settings; injected first and last |
| A7 | Per-chat instructions | session instructions through the app (per session) |
| A8 | TIA context rules generated per project binding (version, project, device scope) | injected `<tia_context>` from the session's TIA binding |
| A9 | 9 skills: guide-mode, code-review-mode, batch-operations, call-graph, code-explain, documentation, hmi-design, navigation, troubleshoot | bundled skills (verbatim), listed in the prompt |
| A10 | `dive_skill` | OpenCode `skill` tool |
| A11 | list / search / info / create / install / uninstall skills | Super Tia `skills` tool |
| A12 | `extract_plc_blocks` | worker tool; folder of exports **or** a live PLC |
| A13 | `query_plc_blocks` (summary, call_tree, dead_code, block, calls, callers, tag, search, path, mermaid, cycles) | worker tool, same details and output texts |
| A14 | `extract_hmi_screens`, `query_hmi_screens` (summary, navigation, screens, screen, tag, orphans, mermaid) | worker tool |
| A15 | `list_extraction_cache` | worker tool |
| A16 | `trace_tag` (PLC to HMI) | worker tool |
| A17 | `coverage_gap` (PLC to HMI) | worker tool |
| A18 | `search_docs`, `list_indexed_docs` | Super Tia tools (D10) |
| A19 | file tools, `bash`, `fetch` | OpenCode built-ins |
| A20 | `request_confirmation` | OpenCode `question` tool |
| A21 | MCP management by the agent (`get_mcp_config`, `add_mcp_server`, `reload_mcp_server`) | `supertia mcp` command line + config file + Super Tia presets |
| A22 | extended thinking, reasoning trace | OpenCode (reasoning variants and blocks) |
| A23 | auto-compaction at 80 % of the context | OpenCode auto-compaction |
| A24 | non-multimodal models, `[1m]` context marker | OpenCode model definitions |
| A25 | models: Anthropic-style endpoint (z.ai GLM), OpenAI, Ollama, OpenAI-compatible, Bedrock, Mistral, Google, Azure, ... | OpenCode providers + z.ai GLM preset + import |
| A26 | 128k output tokens and thinking for GLM by default | OpenCode model options (set in the z.ai preset) |
| A27 | context usage indicator | OpenCode token and context display |

### 7.3 Desktop app (from tia-agent; `docs/supertia/inventory/tia-agent-app.md`)

| # | Feature | In Super Tia |
|---|---|---|
| U1 | Project picker: scan, project card (version, PLCs, counts), device picker, start chat | TIA plugin: project picker |
| U2 | Project bar in a chat: status, version, project, device scope chips, connect / disconnect, change devices | TIA plugin: session bar |
| U3 | TIA panel: tabs Project / Blocks / Tags / Hardware / HMI, tree, multi-select blocks, "Send to chat" | TIA plugin: TIA Portal panel |
| U4 | Action chips on tree items (Show code, Call graph, Callers, Callees, Cycles, Trace tag, Describe screen) that send a message | TIA plugin: panel actions |
| U5 | Batch Download screen: PLC checklist, options, password, readiness check, download, stop, per-PLC status, prompt receipts | TIA plugin: Batch Download |
| U6 | Tools settings: MCP servers on/off, add custom (stdio / SSE / streamable), add JSON, reload, OAuth, delete, per-tool on/off | OpenCode MCP settings + Super Tia presets + per-tool on/off |
| U7 | Model settings: providers, keys, custom model IDs, verify, advanced options | OpenCode providers settings + z.ai preset |
| U8 | Docs (documentation search): status, embedding model, index folder, upload, progress, document table, delete, search tester | TIA plugin: Docs settings |
| U9 | History: list, star, rename, delete, full-text search, jump to message, multi-select delete | OpenCode sessions (search, rename, pin, archive, delete) |
| U10 | Chat: streaming, tool calls, abort, retry, edit, copy | OpenCode |
| U11 | Reasoning trace, collapsible | OpenCode |
| U12 | Mermaid diagrams inline, code preview | OpenCode (mermaid is rendered) |
| U13 | Draft autosave, message history with arrow keys | OpenCode |
| U14 | Multi-language UI | OpenCode (about 25 languages); Super Tia's own strings in English first |
| U15 | "Approve Always" for TIA Portal | TIA settings: "Approve in TIA Portal" |
| U16 | Deep link `tia-agent://...mcp.install` | `supertia://` (OpenCode's link handling) |
| U17 | Theme, language, delete all sessions | OpenCode settings |
| U18 | Start with the system, close to tray | OpenCode desktop settings where they exist |
| U19 | Auto-update | off (D7) |

### 7.4 Roll-out (from TiaMerge; the specs under `D:\Tools\TIaMerge\docs\superpowers\specs`)

| # | Feature | In Super Tia |
|---|---|---|
| R1 | `list`: open project and its PLCs with their group | tool `merge_list`, command `supertia merge list` |
| R2 | `init`: write the settings file from name patterns, `--protect`, `--force` | tool `merge_init` + settings wizard |
| R3 | `snapshot`: read every object of every PLC; incremental reading; `--family`, `--plc`, `--full` | tool `merge_snapshot` |
| R4 | `diff`: every PLC against the majority, or a source against targets; STL by network and statement id, SCL by line, DB and UDT start values, tags and constants by name; protected objects shown, never counted | tool `merge_diff` |
| R5 | `plan`: ordered operations, warnings (`unique-target-variant`, `target-newer`, `value-change`, `relocated`, `instance-db-affected`, `inconsistent-target`, `dependency-not-in-plan`), problems (`inconsistent-source`, `number-in-use`, `address-in-use`, `target-not-exportable`, `protected-structure`), `--targets`, `--only`, `--skip-same` | tool `merge_plan` |
| R6 | `sync`: stale check, saved-project check, backup before the first write, copy the way TIA Portal copies (master copies) with import as fallback, compile, verify, automatic rollback of a PLC that gets errors | tool `merge_sync` |
| R7 | `rollback`: per PLC or all, refuses changed PLCs unless forced, resumable journal | tool `merge_rollback` |
| R8 | Safety rules 1-9 of the design (never save, never download, never delete, never write protected, backup first, stale refused, auto restore, undoable, `--yes`) | unchanged in the engine |
| R9 | Reports (Markdown and JSON), exit codes 0-4, log per run | tool results + `supertia merge` command line |
| R10 | Window S1 start: finds the open project by itself, settings summary, Read / Search again / Undo an earlier copy, first-time hint, several instances, "no project" / "no TIA Portal" texts | Roll-out screens in the app |
| R11 | Window S2 reading: progress per PLC and object, "nothing is changed", waiting hint after 15 s, refused connection | Roll-out screens |
| R12 | Window S3 pick: PLCs that differ with counts and last change, newest selected, objects that differ, other groups, "all the same", "not compiled" | Roll-out screens |
| R13 | Window S4 review: objects to copy with ticks and what changes, PLCs as ticks, PLCs with their own version not ticked, never-touched objects, unsaved-project bar and "I saved it, check again", "I checked the values", "Always keep this object per PLC", later-version bar with Switch, problems bar, dependency that keeps Copy off, copy-again notes | Roll-out screens |
| R14 | Rules per object: "Always leave this out from PLC" and "Copy it again from now on", kept per project | Roll-out screens |
| R15 | Window S5 copying: a line per PLC, Done / To do / Put back, "Stop after this PLC", warning when closing, interrupted copy offered for undo at the next start | Roll-out screens |
| R16 | Window S6 result: updated, not changed, put back with the compile error, project **not saved**, Details, Undo this copy, New copy, backups folder | Roll-out screens |
| R17 | Window S7 undo an earlier copy: list of copies, PLCs to undo, "no longer in the project" | Roll-out screens |
| R18 | Settings wizard: proposed groups from PLC names (rename, move, new, remove), proposed objects with own values, per-project settings file and state folder, change later | Roll-out: "Set up this project" |
| R19 | "Read these groups" tick boxes, remembered per project; "Read everything (slower)"; old readings pruned | Roll-out screens |
| R20 | "All PLCs next to each other": a column per PLC, a row per object, versions as squares, details on click, column click sets the source | Roll-out: grid |
| R21 | HMI tags: switch PLCs / HMI tags, read panels, pick the panel, review (made / changed, `old -> new`, connections), copy with re-check, journal, read back, put back, stop after this panel, undo, earlier copies | Roll-out: HMI tags |
| R22 | Copy only what V18 can set; connections matched, never copied; no tag deleted | unchanged |
| R23 | One writer at a time (lock file), one-time approval of the starter | unchanged + D4 |
| R24 | Incremental reading: same identity and modified date, unexportable objects always re-read, `AutoNumber` / `MemoryLayout` completion, only from the same program version | unchanged |
| R25 | V18 only | **V16, V18, V21** (D11) |

### 7.5 OpenCode itself
Everything OpenCode does today stays: agents, sessions, tools, LSP, git worktrees, terminal in the app, review, browser pane, SSH, WSL, automations, and so on. Super Tia only adds the TIA parts and changes the name.

## 8. Trust and safety

1. **TIA Portal writes** (block, tag, constant, type, HMI, network, project lifecycle, download, start, stop, know-how): the worker's preview + token flow as before; Super Tia asks the user before every write tool. Read-only tools do not ask.
2. **Roll-out writes** (`merge_sync`, `merge_rollback`, HMI copy and undo): D6.
3. **The project is never saved and nothing is downloaded by a roll-out.** Unchanged.
4. **Know-how passwords** stay where they were (`%AppData%\SuperTia\knowhow.json`); they are never logged. [changed: the folder is Super Tia's own]
5. **No call-home** (D7).
6. **Documentation index** stays on the PC (data folder).

## 9. Verification

1. C# unit tests: the 423 worker tests and the 605 TiaMerge tests come along, minus the compare tests, plus tests for everything new. `dotnet test worker/tests`.
2. TypeScript: `bun test` in `packages/supertia` and the GUI plugin; `bun run check` from the repository root for lint and types.
3. Builds: the `supertia` executable, the web app, the desktop installer.
4. Screenshots of every new screen and of the rebranded terminal and app.
5. Live, with the user's test projects in `D:\Test\Test-projects`, one per version, opened by the user on request: `scan_open_projects`, `list_plcs`, read a block, the analysis tools, `merge_list`, `merge_snapshot`, `merge_diff`, `merge_plan` on V16, V18 and V21. Writes (`merge_sync`, rollback, `update_block_logic`, download) only on a **copy** of a test project, never on a working project.

## 10. Delivery order

The order is chosen so that a usable Super Tia exists early and the rest is added around it.

| Phase | Content | Usable result |
|---|---|---|
| 0 | Inventories, this spec, the task ledger | docs |
| 1 | Name, folders, prompts, terminal UI, app, installer config, call-home off | OpenCode that says Super Tia |
| 2 | Worker: the three version workers and the stable starter, the 80 tools, tests | the worker runs for V16 / V18 / V21 |
| 3 | Super Tia server plugin: worker wired, prompts, agents, skills, MCP presets, import, documentation search | **Super Tia that does everything tia-agent did** |
| 4 | Analysis tools in the worker | `query_plc_blocks` and friends |
| 5 | TiaMerge engine in the worker, roll-out tools, V16 and V21 | roll-out from the chat |
| 6 | TIA plugin of the app: panel, Roll-out screens, grid, HMI tags, Batch Download, Docs, settings | the window, inside Super Tia |
| 7 | Packaging, documentation, live verification on the three versions | shipped |

## 11. Left to the builder

- The Super Tia logo and icon set (drawn here; the user can replace the files).
- Exact wording of the new screens in languages other than English.
- The names of the roll-out tools (chosen: `merge_*`) and the MCP server name (`tia-portal`).
- How much of OpenCode's website and documentation folder to keep: kept as is, not linked from the product.
