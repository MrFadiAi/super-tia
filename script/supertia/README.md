# Helper scripts

What the documentation of Super Tia refers to; none of them is part of the product.

| Script | For |
|---|---|
| `mcp-call.ts` | Calls one read-only tool of the worker over stdio and times it: `bun script/supertia/mcp-call.ts list_plcs '{"tiaVersion":18}'`. `SUPERTIA_WORKER=<exe>` picks another worker; `tree` as the last word prints a project tree as lines |
| `gen-tools.py` | Writes `docs/supertia/TOOLS.md` from what the worker lists: `python script/supertia/gen-tools.py` |
| `i18n-check.py` | Lists the translation keys of the TIA plugin of the app that are missing or unused: `python script/supertia/i18n-check.py` (`--prune` removes the unused ones) |
| `tables-check.py` | Checks that every row of a table in the docs of Super Tia has as many cells as its header: `python script/supertia/tables-check.py [files...]` |
| `start-installed.ps1` | Smoke test of the installed app: starts it with empty data folders, prints what the server logged about the worker's stable copy (`state=new`, `kept` or `carried`) and the starter's date, and stops the app and its service again: `powershell -NoProfile -ExecutionPolicy Bypass -File script\supertia\start-installed.ps1 [-Keep]` |
| `read-allowlist.ps1` | What TIA Portal trusts on this computer, read-only: every entry of the Openness allow list whose file still has the entry's hash, and a count; `[-Only <regex>]` lists every entry of the matching programs, also the ones that no longer match. TIA Portal writes the file's write time in UTC: an entry that holds the local time is not its |
| `live-matrix.ts` | The read set of the worker on the projects that are open, one TIA Portal version after the other (scan, status, PLCs, blocks, tag tables, types, hardware, tree, HMI screens, connections, the readiness check of a download): `SUPERTIA_WORKER=<host exe> bun script/supertia/live-matrix.ts 16,18,21`. Reads only; the worker must be approved |
| `attach.mjs` | Attaches to a running packaged app that has a debugging port (a `dev` or `beta` build started with `OPENCODE_DESKTOP_REMOTE_DEBUGGING_PORT`) and runs a step file with its page: `bun script/supertia/attach.mjs script/supertia/steps/look.mjs`. The steps in `steps/` look at the app, open Settings > TIA Portal and run its two commands, and open the project picker |
