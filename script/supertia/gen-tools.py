"""Writes docs/supertia/TOOLS.md from what the worker's MCP server lists over stdio (nothing touches TIA Portal).

    python script/supertia/gen-tools.py
"""
import json
import pathlib
import re
import subprocess

root = pathlib.Path(__file__).resolve().parents[2]
server = root / "worker" / "bin" / "Release" / "SuperTia.McpServer.exe"
proc = subprocess.Popen([str(server)], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True, encoding="utf-8")


def call(identifier, method, params=None):
    message = {"jsonrpc": "2.0", "id": identifier, "method": method}
    if params is not None:
        message["params"] = params
    proc.stdin.write(json.dumps(message) + "\n")
    proc.stdin.flush()
    while True:
        line = proc.stdout.readline()
        if not line:
            raise SystemExit("the worker ended before it answered")
        reply = json.loads(line)
        if reply.get("id") == identifier:
            return reply


call(1, "initialize", {"protocolVersion": "2024-11-05", "capabilities": {}, "clientInfo": {"name": "supertia-docs", "version": "1"}})
proc.stdin.write(json.dumps({"jsonrpc": "2.0", "method": "notifications/initialized"}) + "\n")
proc.stdin.flush()
tools = call(2, "tools/list")["result"]["tools"]
proc.kill()

# Super Tia's own tools: their descriptions as the plugin defines them (packages/core/src/plugin/supertia/tools.ts).
OWN = [
    ("tia_status", "Show whether Super Tia's TIA Portal worker is installed and connected, which TIA Portal project this session is bound to, and how to fix a missing worker. Read-only; call it first when a TIA Portal tool fails or is missing."),
    ("tia_bind", "Bind this session to a TIA Portal project: every tool of the worker that names no version then gets its `tiaVersion`, and the model is told which project and devices to work on. Call it after `scan_open_projects` when the user wants to work on a project, optionally with a device scope."),
    ("tia_unbind", "Remove this session's binding to a TIA Portal project."),
    ("skills", "Manage Super Tia's skills (SKILL.md playbooks the agent loads): list them, search them, read one, create one, install or uninstall one."),
    ("tia_presets", "The MCP presets and the secrets they can need."),
    ("tia_add_preset", "Add an MCP server with one token or key instead of a form (the user is asked first)."),
    ("tia_import", "Show what an import from TIA Agent would take over, told without keys."),
    ("tia_import_apply", "Take over the model with its key, the MCP servers with their tokens, the rules, the default version and the languages of TIA Agent (the user is asked first)."),
    ("index_docs", "Index files or folders (PDF, TXT, MD, RST, HTML) for the documentation search; without paths, the sources of the last run. Long: it goes on in the background and `list_indexed_docs` shows how far it is."),
    ("search_docs", "Search the indexed documentation for excerpts with their source and page. `index_docs` first."),
    ("list_indexed_docs", "What the documentation index holds and how far an indexing run is."),
]

GROUPS = [
    ("Super Tia and this computer", {"doctor", "worker_status", "get_tia_version", "scan_open_projects"}),
    ("Read the project", None),
    ("Write to the project (the agent asks first)", {"add_network_device", "apply_write_batch", "archive_project", "close_project", "compile_check", "configure_network_device", "create_block_group", "create_project", "create_subnet", "create_tag", "create_tag_table", "create_user_constant", "delete_block", "delete_block_group", "delete_subnet", "delete_tag", "delete_tag_table", "delete_user_constant", "import_hmi_screen", "knowhow_unlock", "open_project", "save_project", "save_project_as", "update_block_logic", "update_subnet", "update_tag", "update_type_content", "update_user_constant"}),
    ("Previews of writes", {"preview_*"}),
    ("PLCs: download, start and stop (the agent asks first)", {"download_plcs", "start_plc", "stop_plc"}),
    ("Analysis of what was extracted", {"call_graph", "coverage_gap", "hmi_tag_trace", "query_hmi_screens", "query_plc_blocks", "search_code", "trace_tag"}),
    ("The roll-out (TiaMerge)", {"merge_*"}),
]
WRITE_GROUPS = {"Write to the project (the agent asks first)", "PLCs: download, start and stop (the agent asks first)"}


def group(name):
    for title, members in GROUPS:
        if members is None:
            continue
        if name in members or any(member.endswith("*") and name.startswith(member[:-1]) for member in members):
            return title
    return "Read the project"


groups = {title: [] for title, _ in GROUPS}
for tool in tools:
    groups[group(tool["name"])].append(tool)

out = [
    "# The tools of Super Tia",
    "",
    "Super Tia gives its agents the tools of its TIA Portal worker, one MCP server named `tia-portal`, and a few of its own. The names here are what the agent calls; in the list of MCP tools of the app they carry the server's name in front (`tia-portal_list_blocks`). The tools of the worker were read from the worker itself (`tools/list`), so their descriptions are the ones the agent reads.",
    "",
    "## Super Tia's own tools",
    "",
    "| Tool | What it does |",
    "|---|---|",
] + [f"| `{name}` | {text} |" for name, text in OWN]
out += [
    "",
    f"## The tools of the worker ({len(tools)})",
    "",
    "How a call behaves:",
    "",
    "- A tool that reads answers at once with JSON; a tool that fails answers `Error: ...` with the reason.",
    "- A tool that writes to the project, a PLC or a panel asks the user first: the `build` agent asks before every write, the `guide` agent never writes. Compiling is the exception: `build` compiles without asking, `guide` never compiles.",
    "- `tiaVersion` (16, 18 or 21) is needed only when the session is bound to no project; Super Tia fills it in from the binding of the session.",
    "- A TIA Portal that does not trust Super Tia yet answers every tool with what to do (see [TIA trust](TIA-TRUST.md)); nothing waits for a question in the window of TIA Portal.",
    "",
]
for title, _ in GROUPS:
    items = sorted(groups[title], key=lambda item: item["name"])
    out += [f"### {title} ({len(items)})", ""]
    if title in WRITE_GROUPS:
        out += ["Every tool here changes the project, a PLC or the configuration: the agent asks before it calls one.", ""]
    for tool in items:
        schema = tool.get("inputSchema") or {}
        properties = schema.get("properties") or {}
        required = set(schema.get("required") or [])
        params = ", ".join(f"`{name}`{'' if name in required else '?'}" for name in properties) or "none"
        description = " ".join((tool.get("description") or "").split())
        out += [f"#### `{tool['name']}`", "", description, "", f"Parameters: {params}", ""]
out += [
    "## The agents",
    "",
    "| Agent | What it does |",
    "|---|---|",
    "| `build` (the default) | Does the work: reads and writes the project through the tools, and asks before every write. |",
    "| `guide` | Read-only TIA Portal instructor: explores the open project and gives step-by-step instructions to apply by hand. Writes nothing. |",
    "| `review` | Codes and reviews: does the work of `build` and appends an IEC 61131-3 review to every response that shows code. |",
    "",
    "## The commands",
    "",
    "In the chat, with `/`:",
    "",
    "| Command | What it does |",
    "|---|---|",
    "| `/tia-scan` | Looks for the projects TIA Portal has open and binds the session to one of them. |",
    "| `/tia-guide` | Switches to the Guide agent for this session. |",
    "| `/tia-review` | Switches to the Review agent for this session. |",
    "| `/tia-build` | Switches back to the build agent. |",
    "| `/tia-rollout` | Starts the roll-out: puts the software of one PLC on the other PLCs of its group. |",
    "| `/tia-download` | Starts the batch download to the PLCs. |",
    "",
    "## The skills",
    "",
    "Playbooks the agent loads when a request calls for them (bundled, listed with the `skills` tool):",
    "",
    "| Skill | For |",
    "|---|---|",
    "| `navigation` | Any request to explore or find things in a project: the discovery workflow. |",
    "| `guide-mode` | Guide mode: step-by-step instructions with read-only tools. |",
    "| `code-explain` | Understanding, interpreting or reviewing PLC code the user did not write. |",
    "| `code-review-mode` | Review mode: every block answer against IEC 61131-3. |",
    "| `call-graph` | Call trees, block dependencies, tag usage graphs as Mermaid diagrams. |",
    "| `batch-operations` | A change across many blocks or PLCs: preview before apply, with progress. |",
    "| `documentation` | Documenting code: block headers, tag comments, functional descriptions. |",
    "| `hmi-design` | HMI screens, faceplates, alarms, trends for WinCC Unified and Comfort. |",
    "| `troubleshoot` | A fault, an alarm or anything broken in the project. |",
    "",
]
path = root / "docs" / "supertia" / "TOOLS.md"
path.write_text("\n".join(out), encoding="utf-8", newline="\n")
print(len(tools), "tools;", {title: len(groups[title]) for title, _ in GROUPS})
