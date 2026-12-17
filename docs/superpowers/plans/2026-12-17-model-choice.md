# Model choice from the main settings — implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Free models behind a Settings → Providers toggle (default off), GLM stays default, and the GLM key editable from the main provider settings.

**Architecture:** An opt-in-only flag (`open_code_models`) gates the existing OpencodePlugin at registration (env var stays as force-on); the app's catalog filter becomes flag-aware so the picker's Free group renders. The toggle writes `experimental.open_code_models` through the existing `experimental.config.update` patch endpoint (JSONC-preserving, live reload) and offers a service restart over a new desktop IPC, because the keep-running service survives app restarts. Config-defined providers (z.ai GLM) get their key edited through the app's own connect flow — a synthesized integration with an API-key method already exists for them.

**Tech Stack:** Effect Schema (packages/schema), Effect plugins (packages/core), HttpApi + generated client (packages/protocol, packages/client), SolidJS app (packages/app), Electron main + MessagePort RPC (packages/desktop), GUI plugin SDK (packages/gui-plugins).

**Spec:** [2026-12-17-model-choice-design.md](../specs/2026-12-17-model-choice-design.md)

## Global Constraints

- Commit only when the user asks. Never edit the user's real `~/.config/supertia/supertia.json` from a test or a live check — live verification uses a copy in an isolated config dir.
- English source strings only, every user-visible string through an i18n key (`packages/app/src/runtime/i18n/en.ts`, `packages/gui-plugins/src/tia/i18n/en.ts`); never hardcode English.
- State-machine rules of `packages/app/AGENTS.md` apply to the toggle flow: one union, pure `transition`, selectors, driver at the edge, test the pure transition.
- After the protocol/schema change run `bun run generate` from `packages/client`; never edit generated files.
- `bun run check` from the root and `bun run lint:changed` (GUI packages touched) must be clean, including warn-level anti-slop diagnostics.
- Tests per `packages/app/AGENTS.md` Tests section: one contract, one owner, must be able to fail. `bun typecheck` does not cover test files — run `bun test` per touched test file.

## Review Focus

1. **The user's real config mixes quoted and unquoted keys** (invalid strict JSON, tolerated by jsonc). The patch path must round-trip it — test a fixture of that shape; never the real file.
2. **The keep-running service survives app restarts** — "restart the app" copy would never apply the toggle. The restart action is the fix; the toggle copy names what applies when.
3. **Web (non-desktop) runs** have no `platform.restartService` — the restart option hides; copy stays honest.
4. **Mixed paid+free picker** must keep popular-first ordering with the Free group last (`splitFreeModels` already does — verify, don't rework).
5. **Flag off must be byte-identical behavior to today** — default-off is the shipped default; every changed code path must be a no-op when the flag is off and the env var unset.

---

### Task 1: The flag and the patch facet (schema)

**Files:**
- Modify: `packages/schema/src/config/flag.ts` (registry, `optInOnly`, `ui`)
- Modify: `packages/schema/src/config.ts` (`Config.Patch`, near lines 120-131)

**Interfaces:**
- Produces: flag key `open_code_models` readable via `Flag.enabled("open_code_models")`; patch payload
  `{ experimental: { open_code_models: boolean | null } }` accepted by `experimental.config.update`.

- [ ] **Step 1: Add the flag** to `ConfigFlag.registry` with a description that states what it offers and that it
  is off by default in every build; add `"open_code_models"` to `optInOnly` and to `ui`.
- [ ] **Step 2: Add the patch facet** to `Config.Patch` mirroring the existing `agents.title.model` shape:
  `experimental` optional with only `open_code_models: Schema.Boolean.pipe(Schema.NullOr, Schema.optional)`-style
  fields (match the file's idiom exactly; read it first).
- [ ] **Step 3: Test** — extend the existing config patch test (find the `shell` patch test in
  `packages/core/test/config/config.test.ts`): patching `experimental.open_code_models: true` on a temp-dir config
  updates the file, keeps comments, and `experimental.open_code_models` reads back true; `null` removes it.

### Task 2: The plugin gate (core)

**Files:**
- Modify: `packages/core/src/plugin/provider.ts` (include `OpencodePlugin` unconditionally; keep `hostedService` export)
- Modify: `packages/core/src/plugin/provider/opencode.ts` (gate at the top of the effect)

**Interfaces:**
- Consumes: `Flag.enabled("open_code_models")` (Task 1), `hostedService()` (existing).
- Produces: hosted service registers when env-on OR flag-on; registers nothing otherwise.

- [ ] **Step 1:** In `opencode.ts`, before any other effect in the body: resolve `Flag.Service` and early-return
  unless `hostedService() || (yield* flags.enabled("open_code_models"))`. (`Flag.Service` is already in the
  plugin's service list; avoid a circular import by keeping `hostedService` where it is and passing the env check
  through the existing export or a tiny shared module — read the import graph first.)
- [ ] **Step 2:** In `provider.ts`, spread `OpencodePlugin` into `ProviderPlugins` unconditionally; keep the
  `hostedService` export and its doc comment (now describing env force-on + flag opt-in).
- [ ] **Step 3:** Run `bun test packages/core/test/plugin/hosted-service.test.ts` (from packages/core) — it must
  still pass; add a case asserting the flag key is in `optInOnly` and `ui` if a flag test file exists, else add the
  assertion to the hosted-service test.

### Task 3: Client regeneration

- [ ] **Step 1:** `bun run generate` from `packages/client`. Confirm the generated patch type carries the new
  facet (`git diff --stat packages/client packages/sdk` shows only regenerated type surface).

### Task 4: App reads the flag; catalog filter flag-aware

**Files:**
- Modify: `packages/app/src/providers/catalog/providers.ts` (lines 14-15, 49-53)

**Interfaces:**
- Consumes: reported flags (`GET /api/experimental/flag` — reuse the app's existing flag read; find the
  `full_codemode` consumer, e.g. in `packages/app/src/session/timeline/controller.tsx`, and copy that pattern).
- Produces: `useProviders` lists `opencode`/`opencode-go` only when the flag is on.

- [ ] **Step 1:** Read the flag through the existing accessor; while it is loading treat it as off (no flicker of
  OpenCode rows before the answer lands).
- [ ] **Step 2:** Gate both deletions (`listed.all.delete` and the `connected` filter) on the flag being off.
- [ ] **Step 3:** Test — if the catalog has an existing unit test harness, extend it for flag-off (unchanged) and
  flag-on (rows present); otherwise verify live in Task 9 and say so here.

### Task 5: The toggle on the Providers page

**Files:**
- Create: `packages/app/src/settings/providers/free-models-machine.ts`
- Modify: `packages/app/src/settings/providers/providers.tsx` (new section above "Connected")
- Modify: `packages/app/src/runtime/i18n/en.ts` (new keys under `settings.providers.freeModels.*`)

**Interfaces:**
- Consumes: reported flags (read), `sdk.api.experimental.config.update({ experimental: { open_code_models } })`
  (write), `platform.restartService()` (Task 7; undefined on web).
- Produces: `transition(state, event)` pure machine over events `toggled` / `confirm.decided` / `written` /
  `writeFailed` / `restarted` / `restartFailed` / `dismissed`.

- [ ] **Step 1: Write the machine test first** — replay: toggle on → confirm → write → restart → applied; toggle
  with no restart (web) → applied; write failure → back to idle with the error surfaced; stale attempt ignored
  (attempt id in state and events).
- [ ] **Step 2: Implement the machine** (pure `transition`, no I/O), then the driver in `providers.tsx`.
- [ ] **Step 3: UI** — new `settings-section` with a `SettingsRow` + `Switch` (pattern:
  `general.tsx:311-321`); flipping on (or off) opens the confirm dialog offering "Restart now" (desktop only) and
  "Later"; the description says it applies when the Super Tia service restarts and that chats on the free models
  go through opencode.ai.
- [ ] **Step 4: i18n keys** — title, description, confirm title/description, restart, later, toasts for applied
  and failed. English only.

### Task 6: Config-provider rows: honest label + Edit API key

**Files:**
- Modify: `packages/app/src/settings/providers/providers.tsx` (the row fallback around lines 516-531)
- Modify: `packages/app/src/runtime/i18n/en.ts`

**Interfaces:**
- Consumes: `source(item) === "config"`; `connect(item.id)` opens the standard connect dialog, which shows the
  synthesized API-key form for config-defined providers.

- [ ] **Step 1:** Replace the env-hint fallback for config-source rows with a config description
  (`settings.providers.connected.configDescription`) plus an "Edit API key" button that calls `connect(item.id)`.
  Keep the env hint only for true `env` sources.
- [ ] **Step 2:** Verify the connect dialog opens directly at that provider's API-key form (live check in Task 9;
  the dialog needs the integration list, which contains the synthesized entry).

### Task 7: `restartService` platform IPC (desktop)

**Files:**
- Modify: `packages/desktop/src/shared/ipc-rpc/app.ts` (new RPC, following `AppSetSmoothScrollingEnabled`)
- Modify: `packages/desktop/src/main/ipc-handlers/app.ts` (handler)
- Modify: `packages/desktop/src/main/service/background-service.ts` (`Interface` += `restart`)
- Modify: `packages/app/src/runtime/platform/platform.tsx` + desktop/web platform impls (method + doc comment)

**Interfaces:**
- Consumes: `stop()` + the machine's re-ensure path (read `background-service-machine.ts` to pick
  `reconnect` vs `ensure("initial")`).
- Produces: `platform.restartService(): Promise<void>` (desktop) / `undefined` (web).

- [ ] **Step 1:** Extend `BackgroundService.Interface` with `restart` (stop the service, then re-ensure; the
  machine publishes `SidecarChanged` so windows move to the new origin).
- [ ] **Step 2:** Wire the RPC: schema in `ipc-rpc/app.ts`, handler in `ipc-handlers/app.ts`, renderer client in
  the desktop renderer API, platform method with web fallback `undefined`; TSDoc says it applies settings that
  need a service restart.
- [ ] **Step 3: Test** — per `packages/desktop/AGENTS.md`, through the raw message format; cover the handler's
  validation and the restart call path (real inputs, no Electron mocks — follow the existing handler test if one
  exists, else test the `BackgroundService.restart` effect with the machine test layer).

### Task 8: TIA settings GLM hint (gui-plugins)

**Files:**
- Modify: `packages/gui-plugins/src/tia/settings.tsx` (GLM section)
- Modify: `packages/gui-plugins/src/tia/i18n/en.ts`

- [ ] **Step 1:** Add a hint line under the GLM rows: model choice lives in the chat's model chip and
  Settings → Providers; the GLM presets here stay the first-run setup. Plugin i18n key, English only.

### Task 9: Full verification

- [ ] **Step 1: Unit tests** — `bun test` per touched test file in packages/core, packages/app, packages/desktop;
  full C#-free TS suites green for touched packages.
- [ ] **Step 2: Checks** — `bun run check` from root; `bun run lint:changed`; `bun typecheck` per touched package.
- [ ] **Step 3: Live verification (isolated config)** — copy the user's config to a temp dir (long values may
  stay; it never leaves the machine), point a dev server at it, run the dev app in a browser:
  flag off → no OpenCode rows anywhere (today's behavior); toggle on → confirm → patch writes the temp config →
  restart the dev server → Free group in the picker, OpenCode provider in Models page, GLM still the default chip;
  config row shows the honest label and its Edit API key opens the connect dialog at the API-key form.
- [ ] **Step 4: Agents' UI enhancement pass** — three agents over disjoint surfaces (Providers page incl. toggle
  and rows; Models page + picker free group; TIA settings GLM section): clarity, styling, usability; each runs
  lint/typecheck for its package. Then my review of their whole diff.
- [ ] **Step 5: Adversarial review** — the R13/R14 pattern: reviewers + skeptics over the full diff; fix confirmed
  findings; re-run the touched suites.
- [ ] **Step 6: Docs** — PLAN.md P1.9 row updated; PRIORITY.md entry appended.
