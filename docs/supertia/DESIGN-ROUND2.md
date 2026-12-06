# Super Tia — design round 2 (design lead fork, 2026-12-06)

STATUS (design lead updates this section):
- D1 undo-state honesty (gui-plugins rollout): LANDED + REVIEWED (worker B, 2026-12-06) — rollout.tsx:
  recover() re-reads win.status after a failed write; on double failure `unknown` masks canUndoLast/
  canUndo and an honest alert shows (rollout.stateUnknown); manual refresh button added; i18n keys in
  en.ts. gui-plugins 2157 tests green, lint:changed clean, typecheck green.
- D2 headless CLI run cluster: LANDED + REVIEWED (worker A, 2026-12-06) — run.ts prints `session <id>`
  / `continuing <id> — <title>` (default format); renderTool replaces "Unknown"/JSON-dump titles with
  tool name + ≤120-char output snippet (CLI-local, packages/tui untouched); `--auto` takes an optional
  comma-separated pattern list (exact or prefix*) per-action approvals with dim approval/rejection
  lines; rejection counter prints a neutral summary on error/cancel paths (exit code unchanged);
  finalize() safety net re-projects from storage and prints the last assistant text if the live path
  + reconcile missed it (dedup-safe). bun run check green repo-wide, CLI run tests 30 pass.
- D3 search_docs.top_k tolerance: DONE (design lead, 2026-12-06) — packages/core/src/plugin/supertia/docs.ts:
  top_k + max_distance now accept quoted numbers (coerceNumber helper, same tolerance as tiaVersion);
  non-numeric strings get an honest message; core typecheck green, 23/23 supertia plugin tests pass.
  Deferred: live verify needs a 4096 restart after the swarm.
- D4 elapsed-time progress on pending tool rows: LANDED + REVIEWED (worker C + design lead, 2026-12-06) —
  basic-tool.tsx: ticking counter on pending rows (1 s interval, onCleanup-cleared, i18n duration keys,
  aria-hidden, tabular-nums css); the design lead threaded the real timestamp (ToolProps.started in
  tool-renderer.tsx, GenericTool pass-through, assistant-content.tsx passes time.ran ?? time.created), so
  the counter measures the CALL, not the row's time on screen. session-ui 459 tests green in touched
  scopes (the 33 `bun test` failures are Playwright-spec/dual-runner noise, pre-existing); session-ui +
  app typecheck green. Final combined gate after all four changes: `bun run check` 39/39 repo-wide,
  `bun run lint:changed` 0 problems.
- D5+ deferred until the swarm digest arrives (per-action approval UX in the app dock, screen
  copy in the roll-out tab, --continue ambiguity guard beyond the printed continue-line)
- B1 review: DONE — direction approved with four binding conditions (see the phase-3 B1 section);
  the IMPLEMENTATION of B1/B2 stays with the main session (worker-side policy + doctor).
- D5 per-action approval dock UX: LANDED + REVIEWED (design-worker-dock, 2026-12-06) —
  session-permission-dock.tsx renders structured tia context rows (project/PLC/objects/operation;
  safetyToken/password never shown); third decision "Allow for this session": pure
  session-scope-machine.ts (+10 tests) + session-scope.ts driver that reuses the auto-approve reply
  lifecycle, grants are client memory per session view (dispose clears), `hidden()` keeps matching
  requests out of the dock, manual-reply guard prevents double answers, `metadata.required === true`
  never auto-answered, tree rescan covers asks missed while disconnected. model.ts decide() gains
  "session" (grant + toast + reply once). Investigation result: MCP tools already carry
  `save: ["*"]`, so server-side "always" exists; session scope fills the narrow gap. App typecheck
  clean, 115 tests (10 new), lint 0.
- D6 truncation/no-data markers + D7 long-read hint: LANDED + REVIEWED (design-worker-badges,
  2026-12-06) — ToolDisplay computes `truncated` (metadata flag) and no-data (only on
  McpTool/GenericTool answer rows, so diff/image rows never false-positive) and threads
  `markers` + `pendingHint` through every Dynamic call site; BasicTool reveals the i18n hint after
  60 s pending for tia-portal_* rows only, reusing D4's ticker. session-ui typecheck + 458 tests
  green. New en.ts keys in packages/ui/i18n; the `ui.promptInput.placeholder.normal` copy change in
  the same file is PRE-EXISTING from an earlier round tonight (worker did not touch it; left as is).
- Phase-3 combined gate after all changes: `bun run check` 39/39 repo-wide, `bun run lint:changed`
  0 problems in 492 changed files (the 6 session-scope lint problems one worker saw mid-flight are
  resolved).
- Pre-existing failure (recorded, not fixed): packages/app/src/runtime/i18n/language.test.ts fails
  standalone with a solid-js jsxDEV module-resolution error; no local diff to the file.

## D1 — Roll-out tab undo-state honesty (triage #8, U4)
**Problem:** The Result screen advertises "Undo it" (`rollout.result.undo`) whenever the engine
payload `canUndoLast` is true. After a FAILED copy/undo RPC the GUI keeps the stale screen, so the
user is offered an undo that has nothing to restore.
**Design:** The write path (`write()` in rollout.tsx) must treat a failed `merge_*` RPC as a state
change: on failure, re-read the engine status via the same read RPC that produced `canUndoLast`/
`canUndo` in the first place and replace the current screen with the fresh payload; if that refresh
also fails, clear both flags locally, disable the buttons, and render a "state unknown — open TIA
Portal to check" hint. The disabled state must persist until a successful refresh. The Undo screen
(`rollout.undo.confirm`) and the Result screen's Undo button share the engine payload, so one
refresh helper covers both.
**Files:** packages/gui-plugins/src/tia/rollout.tsx (write(), Result, Undo), packages/gui-plugins/src/tia/api.ts (if the refresh needs a new helper).
**Acceptance:** After a failed undo, the Result screen does NOT advertise "Undo it"; after a failed
copy, the screen refreshes to the engine's real state; `bun run check` + `bun run lint:changed`
green; existing gui-plugins tests pass.

## D2 — Headless CLI run output cluster (triage #9 + #32)
**Problem:** Headless `run` output: (a) never prints the session id, so `--session`/`--continue`
reuse is guesswork; (b) Super Tia tool results render as "Unknown" or raw JSON dumps; (c) a
permission-question cancellation or auto-rejected permission can end the run with a bare red
error that looks like a crash; (d) the FINAL assistant message can be dropped from output
(triage #32) — the answer vanishes even though the session storage has it.
**Design:**
(a) After target resolution in `execute()`, print a dim line `session ses_…` in default format.
(b) In `renderTool` (run.ts), when the inline fallback title is "Unknown" or starts with `{"`,
    render `toolname` + dim first ~120 chars of the tool's output text instead of the JSON dump.
    CLI-local fix in renderTool; do NOT touch packages/tui (shared package).
(c) Noninteractive tracks auto-rejected permissions; if the run ends failed/aborted and at least
    one permission was auto-rejected, print a neutral line "N action(s) rejected (non-interactive);
    rerun with --auto or approve in the app" instead of only the bare error; exit code unchanged.
(d) Final-message drop: instrument and fix the drop path in run.ts/noninteractive.ts — the last
    assistant text must reach stdout even when it only arrives during settling. Reproduce with a
    long GLM chat if needed; add a reconcile fallback that prints the final text part of the last
    assistant message if it was never printed live.
(d-alt) `--auto` per-action: `--auto` stays all-approve; `--auto "pattern1,pattern2"` approves
    only actions matching the comma-separated patterns (exact or `prefix*`), rejects others with
    the neutral feedback. PermissionParams.auto becomes an optional-value flag; run handler maps
    boolean|string → boolean|string[]; replyPermission matches request.action against patterns.
    Also print the matched/total permission decisions as dim lines.
**Files:** packages/cli/src/commands/commands.ts (PermissionParams), packages/cli/src/commands/handlers/run.ts, packages/cli/src/run/run.ts, packages/cli/src/run/noninteractive.ts.
**Acceptance:** Headless run prints the session id; Super Tia tool results render tool name +
output snippet (no "Unknown"/JSON dump); a permission rejection ends with the neutral summary +
exit 1; `--auto "tia-portal_*"` approves reads and rejects a write with neutral feedback; final
message always printed; `bun run check` green; scoped CLI tests pass.
**Note:** (d-alt) and (d) are separate commits-in-spirit but one worker; if time-boxed, (d) beats
(d-alt).

## D3 — search_docs.top_k string tolerance (triage #31)
**Problem:** GLM passes `top_k` as a JSON string ("5"); the schema rejects it exactly like the
tiaVersion string bug that broke 7 users.
**Where:** packages/core/src/plugin/supertia/tools.ts (search_docs tool schema; the tiaVersion
tolerance lives at tools.ts:74).
**Design:** Coerce string → number once at the boundary (Schema compose), same pattern as the
fixed tiaVersion union; reject only non-numeric strings. Optional param.
**Files:** packages/core/src/plugin/supertia/tools.ts.
**Acceptance:** `top_k: "5"` parses; "abc" still rejected; `cd packages/core && bun test` green
(23 plugin tests baseline) and `bun run check` green. Live verify needs a 4096 restart — mark
"deferred: needs 4096 restart after the swarm".

## D4 — Elapsed-time progress on pending tool rows (triage #13 partial)
**Problem:** Long tool calls (tia-portal_extract_plc_blocks minutes; HMI reads ~5 min) leave the
session view silent — a shimmer with no sense of time; users think the app is dead.
**Design:** While a tool part is pending (`streaming`|`running`), append a dim elapsed counter
(`· 1m 12s`, updates every second, ticks from the part's time.created) to the tool row trigger.
Keep the existing shimmer; the counter disappears on completion. TextShimmer is already imported
in basic-tool.tsx.
**Files:** packages/session-ui/src/components/basic-tool.tsx (+ basic-tool.css token-only styling), possibly message-part.tsx to pass time.created if the row lacks it.
**Use theme tokens by role (feedback/action states), no raw hue values.**
**Acceptance:** With a pending tool call in the dev app (server 4096 already running; start Vite
yourself with `bun run dev` in packages/app, port 3000), the row ticks every second while pending
and stops on completion; `bun run check` + `bun run lint:changed` green.

## Deferred (recorded, not this round)
- Per-action approval UX in the app's permission dock for tia writes (needs swarm evidence).
- Screen copy inside the roll-out tab (worker-side HMI screen roll-out; GUI tab has no
  switch_source/override control — noted in memory).
- --continue ambiguity guard beyond the printed continue-line (needs swarm evidence).
- Preview-diff quality for update_block_logic (worker C# side — belongs to the main session's
  fix round with triage #16/#18, not this GUI track).
- Read side-effect disclosure (#28) is worker C# + prompt text, not GUI.

---

# Round 2, phase 3 (swarm digest landed 2026-12-06) — scope: C queue + B1 review

## B1 review (design lead, no objection, four binding conditions)
The trusted-root / headless approval policy (PRIORITY.md B1) is APPROVED as a direction with
binding conditions that preserve the write-safety model:
1. The token chain stays mandatory: a write token may only be minted after an explicit consent
   event — interactive approval, or a run-scoped write scope DECLARED AT RUN START (CLI flag /
   config); never negotiated mid-run, never inferred from cwd.
2. Trusted roots are explicit configuration, never derived from the current directory.
3. Apply must reject a token whose action falls outside the scope that minted it (scope travels
   with the token).
4. Undo and the unsaved-project gate stay ungated-by-scope (always available, never auto-skipped).
Reads/opens on approved roots ungated: fine. compile_check and confirm=false previews ungated:
fine. The interactive-only gating is the blocker 36 personas hit; removing it under these
conditions keeps preview -> token -> apply intact.

## D5 — Per-action approval UX in the app permission dock (C1, pairs with B1)
**Problem:** Tia write permissions arrive as a raw action name + `key: value` code dump; no
structured context (which project/PLC/object), no way to pre-approve a narrow action class for the
session — headless has `--auto` patterns (D2) but the app has nothing between once and always.
**Design:** In SessionPermissionDock, for Super Tia tool actions (action name starts `tia` or
`merge_`): render structured rows parsed from request.metadata.input (project / PLC / objects /
operation labels instead of raw JSON lines; raw list stays the fallback for unknown shapes). Add a
third decision "allow for this session": replies "once" to this request and stores the action's
pattern (the exact action name; pattern matching mirrors D2's exact-or-prefix* rule) in a
client-side per-session set; subsequent matching permission requests for that session are answered
"once" automatically without showing the dock. Model it as a small state machine per the app's
State Machines rules (pure transition, driver at the edge — see auto-approve-machine.ts
precedent). If request.save already carries patterns for MCP tools, prefer surfacing that
(server-side always) and keep session-scope for the gap. New i18n keys, English source strings
only. The dock is outside the timeline scroll path — no strobe benchmark needed.
**Files:** packages/app/src/session/requests/session-permission-dock.tsx (+ a session-scope store/machine beside it), packages/app/src/session/composer/session-composer-region.tsx (decide wiring), i18n en.ts.
**Acceptance:** A tia write permission shows structured context rows; "allow for this session"
answers the current request and silently auto-answers matching later requests in that session
(a dim toast or the timeline tool row is the visible trace); reject/once unchanged; check +
lint:changed green.

## D6 — Truncation and no-data markers in tool answers (C2)
**Problem:** Oversized tool answers truncate (triage #21) and empty answers render as nothing —
the model and user can't tell "bounded" from "broken".
**Design:** In the tool row (ToolDisplay), when the completed part's metadata carries
`truncated: true` (the MCP metadata flag the worker already sends), show a small "truncated" badge;
when the output text is empty/whitespace, show a dim "no data returned" note. Tolerant to A10's
future payload-top truncated markers (worker-side) — render whatever flag is present.
**Files:** packages/session-ui/src/timeline-next/tools/tool-display.tsx (+ basic-tool action slot or subtitle), i18n keys.
**Acceptance:** A truncated tia answer shows the badge; an empty completion shows the note; check +
lint green.

## D7 — Long-read reassurance hint on tia tool rows (C1 extraction progress pairing)
**Problem:** tia-portal_* reads legitimately run minutes (extract_plc_blocks, HMI reads); the
elapsed counter (D4) shows time but users still read long silence as dead.
**Design:** For tia-portal_* tool rows pending >60 s, extend the elapsed counter area with a dim
i18n hint (e.g. "TIA Portal reads can take minutes on loaded projects"). BasicTool gains an
optional `pendingHint?: string` prop; ToolDisplay computes it (i18n) for tia tools; BasicTool
reveals it once its internal elapsed exceeds 60 s. Reuses D4's ticker; no second timer.
**Files:** packages/session-ui/src/components/basic-tool.tsx, packages/session-ui/src/timeline-next/tools/tool-display.tsx, i18n keys.
**Acceptance:** A pending tia row past 60 s shows the hint; non-tia rows unchanged; check + lint green.
