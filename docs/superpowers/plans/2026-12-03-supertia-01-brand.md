# Super Tia phase 1: OpenCode that says Super Tia - implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The fork presents itself as Super Tia everywhere the user looks, keeps its data separate from OpenCode, and talks to no OpenCode cloud service by default.

**Architecture:** A new workspace package `packages/supertia` holds the brand constants and (from phase 4 on) the Super Tia server plugin. Names that the code reads in one place (data folder, command name, desktop identity) are changed at that one place; strings that are scattered (terminal UI, app catalogs, prompts) are replaced with a script that only touches string literals and JSX text, followed by type checks. Internal package names, identifiers and `OPENCODE_*` variables stay.

**Tech Stack:** TypeScript on Bun, Effect, OpenTUI (terminal), Solid (app), Electron + electron-builder (desktop).

**Spec:** `docs/superpowers/specs/2026-12-03-supertia-design.md` (D1, D7, D8, section 7.5)

## Global constraints

- Product name "Super Tia"; command `supertia`; app id `ai.supertia.desktop`; data folders under the XDG roots with the app name `supertia`; config files `supertia.json` and `supertia.jsonc`; project folder `.supertia`; link scheme `supertia://`.
- Internal package names (`@opencode/*`), API identifiers and `OPENCODE_*` variables are not renamed.
- Every `OPENCODE_X` variable is also read as `SUPERTIA_X` (`SUPERTIA_` wins).
- No request to `opencode.ai` for updates, sharing or crash reports unless the user turns it on.
- MIT licence and the origin (OpenCode) stay named in `LICENSE` and the README.
- Style rules of `AGENTS.md` (root): no aliased or star imports, no `any`, early returns, Bun APIs.
- `bun run check` from the root; `bun run lint:changed` for GUI packages; tests from the package directory.

## Review focus

These are not exercised by a task's tests unless named; each is pinned where it is owned.

1. A user who has OpenCode installed next to Super Tia: Super Tia must not read or write OpenCode's data (`~/.local/share/opencode`). Pinned in P1.2's test (the paths end in `supertia`).
2. A `supertia.json` that is invalid JSONC: the config error must name `supertia.json(c)`, not `opencode.json`. Pinned in P1.2's test on `ConfigDiscovery.names`.
3. A user sets `SUPERTIA_CONFIG_DIR` only: it must be honoured. Pinned in P1.2's env alias test.
4. A project that already has an `opencode.json` (from OpenCode): still read, `supertia.json` wins when both exist. Pinned in P1.2's test on the order of `names`.
5. A crash in the terminal UI: the report text and the prefilled issue must not go to the OpenCode repository. Pinned in P1.5's string test.

---

### Task P1.1: brand constants

**Files:**
- Create: `packages/supertia/package.json`, `packages/supertia/tsconfig.json`, `packages/supertia/src/brand.ts`, `packages/supertia/src/index.ts`
- Test: `packages/supertia/test/brand.test.ts`
- Modify: root `package.json` (nothing: `packages/*` is already a workspace), `bun.lock` (via `bun install`)

**Interfaces:**
- Produces (from `@opencode/supertia/brand`): `Brand.name = "Super Tia"`, `Brand.cli = "supertia"`, `Brand.id = "supertia"`, `Brand.appId = "ai.supertia.desktop"`, `Brand.userAgent(channel: string, version: string, name: string)` returning `supertia/${channel}/${version}/${name}` (the same shape as `App.useragent` in `packages/core/src/app.ts`).

- [ ] **Step 1: Write the failing test**

```ts
import { describe, expect, test } from "bun:test"
import { Brand } from "../src/brand"

describe("Brand", () => {
  test("names", () => {
    expect(Brand.name).toBe("Super Tia")
    expect(Brand.cli).toBe("supertia")
    expect(Brand.appId).toBe("ai.supertia.desktop")
  })
  test("user agent", () => {
    expect(Brand.userAgent("dev", "1.2.3", "cli")).toBe("supertia/dev/1.2.3/cli")
  })
})
```

- [ ] **Step 2: Run test to verify it fails** - Run: `cd packages/supertia && bun test` - Expected: FAIL (cannot find `../src/brand`)
- [ ] **Step 3: Implement `brand.ts`** with the constants above; `src/index.ts` exports `./brand.js`.
- [ ] **Step 4: Run test to verify it passes** - Run: `cd packages/supertia && bun test` - Expected: PASS
- [ ] **Step 5: Commit**

### Task P1.2: own data and config names

**Files:**
- Modify: `packages/util/src/global.ts:12` (`const app = "opencode"`), `packages/core/src/config/discovery.ts:13,93,154-156` (names and the `.opencode` folder), `packages/core/src/config.ts:539`, `packages/core/src/plugin/plan.ts:26`
- Create: `packages/supertia/src/env.ts` (`aliasEnvironment(env)`)
- Test: `packages/core/test/config-discovery.test.ts` (extend the existing discovery tests), `packages/supertia/test/env.test.ts`

**Interfaces:**
- Produces: `ConfigDiscovery.names = ["supertia.json", "supertia.jsonc", "opencode.json", "opencode.jsonc"]` (new names first); `ConfigDiscovery.folders = [".supertia", ".opencode"]`; `aliasEnvironment(env: NodeJS.ProcessEnv): void` copies `SUPERTIA_X` to `OPENCODE_X` when the latter is unset.

- [ ] **Step 1: Write the failing tests**: `names` starts with the Super Tia names and keeps the OpenCode ones; `folders` lists both; `aliasEnvironment({ SUPERTIA_CONFIG_DIR: "/a" })` sets `OPENCODE_CONFIG_DIR = "/a"`; an existing `OPENCODE_CONFIG_DIR` wins.
- [ ] **Step 2: Run to verify they fail**
- [ ] **Step 3: Implement**: app name `supertia` in `global.ts`; names and folders in `discovery.ts`; replace the three literal `.opencode` checks with `folders.includes(...)`; the default config path in `config.ts`; the plan directory under `global.home, ".supertia", "plan"`; `aliasEnvironment` in `packages/supertia/src/env.ts`, called first thing in `packages/cli/src/index.ts` and in the desktop main entry.
- [ ] **Step 4: Run the tests** - Run: `cd packages/core && bun test test/config-discovery.test.ts`; `cd packages/supertia && bun test`
- [ ] **Step 5: Type-check** - Run: `cd packages/core && bun typecheck`
- [ ] **Step 6: Commit**

### Task P1.3: prompts

**Files:**
- Modify: `packages/core/src/session/runner/prompt/system.txt`, `packages/core/src/plugin/system-prompt/{gpt,gpt-6.2,gpt-astra,trinity,meta}.txt`
- Test: `packages/core/test/session/system-prompt.test.ts` (extend)

- [ ] **Step 1: Write the failing test**: the rendered base prompt starts with "You are an AI agent running in Super Tia"; no prompt file in `packages/core/src/plugin/system-prompt` or the runner prompt contains "running in OpenCode".
- [ ] **Step 2: Run to verify it fails**
- [ ] **Step 3: Implement**: replace "running in OpenCode, a coding agent harness" with "running in Super Tia, a coding agent for Siemens TIA Portal" in the seven prompt files. The TIA guidance itself is added in phase 4 (P4.3).
- [ ] **Step 4: Run the tests** - Run: `cd packages/core && bun test test/session/system-prompt.test.ts`
- [ ] **Step 5: Commit**

### Task P1.4: command line

**Files:**
- Modify: `packages/cli/package.json` (bin map), `packages/cli/bin/opencode.cjs` → `packages/cli/bin/supertia.cjs`, `packages/cli/bin/opencode2.cjs` → `supertia2.cjs`, `packages/cli/script/build.ts:25,160,167-168,208,226` (binary name, `OPENCODE_CLI_NAME`), `packages/cli/src/commands/commands.ts:72-420` (descriptions), `packages/cli/src/commands/handlers/{auth,pair,uninstall,upgrade,machine/common}.ts`, `packages/cli/src/services/updater.ts`, `packages/cli/src/acp/{error,service,translate}.ts`
- Create: `packages/script/brand-strings.ts` (one-off replacement script, see P1.6)

**Interfaces:**
- Consumes: `OPENCODE_CLI_NAME` (existing define).
- Produces: package bin `{ "supertia": "./bin/supertia.cjs", "supertia2": "./bin/supertia2.cjs" }`; compiled binary `supertia[.exe]`; `define OPENCODE_CLI_NAME = "supertia"`.

- [ ] **Step 1: Write the failing test** in `packages/cli/test/commands.test.ts` (existing file to extend): the root spec's name is `supertia` and its description is "Super Tia command line interface".
- [ ] **Step 2: Run to verify it fails**
- [ ] **Step 3: Implement** the bin map and renames; in the bin launcher the command is derived from the file name (`supertia`), `sourceCommand`/`nodeBuild` follow; build script uses `binary = "supertia"`.
- [ ] **Step 4: Run the tests** - Run: `cd packages/cli && bun test test/commands.test.ts`
- [ ] **Step 5: Build** - Run: `cd packages/cli && bun run build --single` - Expected: `dist/cli-windows-x64/bin/supertia.exe` exists and `dist/cli-windows-x64/bin/supertia.exe --version` prints `supertia v...`
- [ ] **Step 6: Commit**

### Task P1.5: terminal UI

**Files:**
- Modify: `packages/tui/src/logo.ts`, `packages/tui/src/app.tsx:663,670,1107`, `packages/tui/src/attention.ts:35`, `packages/tui/src/component/{dialog-update,error-component,terminal-pane}.tsx/ts`, `packages/tui/src/mini/{footer.permission,footer.prompt,runtime.lifecycle}.tsx/ts`, `packages/tui/src/routes/session/permission.tsx:328`, `packages/tui/src/config/index.tsx:256`, `packages/tui/src/feature-plugins/sidebar/footer.tsx:57`, `packages/tui/src/util/tool-display.ts:42`
- Test: `packages/tui/test/brand.test.ts`

- [ ] **Step 1: Write the failing test**: `logo.left` and `logo.right` spell "SUPER" and "TIA" with the same line count (3) as before; no file under `packages/tui/src` (tests excluded, imports excluded) contains the text `OpenCode` inside a string literal or JSX text.
- [ ] **Step 2: Run to verify it fails**
- [ ] **Step 3: Implement** the logo and the string replacements ("Super Tia", command `supertia`); the crash screen no longer prefills an issue on the OpenCode repository (it opens the Super Tia docs page instead); the docs link goes to the Super Tia docs.
- [ ] **Step 4: Run the tests and type-check** - Run: `cd packages/tui && bun test test/brand.test.ts && bun typecheck`
- [ ] **Step 5: Commit**

### Task P1.6: app strings, logo and manifest

**Files:**
- Create: `packages/script/brand-strings.ts` (reads a list of files, replaces the product name inside string literals, template literals and JSX text only; leaves identifiers and imports alone), `packages/app/src/providers/supertia-logo.tsx`
- Modify: `packages/app/src/providers/opencode-logo.tsx` (re-exports the new logo), `packages/app/index.html`, `packages/app/manifest.json`, every `i18n/*.ts` under `packages/app/src/runtime`, `packages/ui/src/i18n`, `packages/session-ui/src`, `packages/gui-plugins/src/*/i18n`, `packages/desktop/src/i18n`, plus feature files with hard-coded "OpenCode"
- Test: `packages/app/src/brand.test.ts`

**Interfaces:**
- Produces: `SuperTiaLogo(props: { class?: string })` (same props as the old logo); `OpenCodeLogo` stays as an alias so no import breaks.

- [ ] **Step 1: Write the failing test**: no file under `packages/app/src`, `packages/ui/src`, `packages/session-ui/src`, `packages/gui-plugins/src`, `packages/desktop/src` (tests excluded) contains `OpenCode` inside a string literal, template literal or JSX text.
- [ ] **Step 2: Run to verify it fails**
- [ ] **Step 3: Implement** the script and run it over the five folders; review the diff for false positives (identifiers named OpenCode are outside strings and untouched by construction).
- [ ] **Step 4: Run the tests and type-check** - Run: `cd packages/app && bun test src/brand.test.ts && bun typecheck`
- [ ] **Step 5: Run the lint for GUI packages** - Run from the root: `bun run lint:changed`
- [ ] **Step 6: Commit**

### Task P1.7: desktop packaging

**Files:**
- Modify: `packages/desktop/src/main/identity.ts`, `packages/desktop/src/main/windows/{appearance,early}.ts`, `packages/desktop/src/renderer/index.html`, `packages/desktop/electron-builder.config.ts` (app ids, product names, artifact name, protocol, publish), `packages/desktop/script/utils.ts` (CLI binary names), `packages/desktop/resources/windows/installer.nsh`

**Interfaces:**
- Consumes: `Brand.appId`.
- Produces: `resolveIdentity()` returns `appName: "Super Tia"` (dev: "Super Tia Dev") and app id `ai.supertia.desktop[.dev]`.

- [ ] **Step 1: Write the failing test** in the existing `packages/desktop/src/main/identity.test.ts`: prod name "Super Tia", prod id `ai.supertia.desktop`; dev name "Super Tia Dev", dev id `ai.supertia.desktop.dev`.
- [ ] **Step 2: Run to verify it fails**
- [ ] **Step 3: Implement** the identity and packaging changes; the publish (update feed) section is removed.
- [ ] **Step 4: Run the tests** - Run: `cd packages/desktop && bun test src/main/identity.test.ts electron-builder.config.test.ts`
- [ ] **Step 5: Commit**

### Task P1.8: icons

**Files:**
- Create: `packages/identity/supertia.svg`, `packages/identity/icon.png` (1024), `packages/script/icons.ts` (writes png sizes and the ico from the svg)
- Modify: `packages/app/public/{favicon,web-app-manifest-*,apple-touch-icon*,social-share*}`, `packages/desktop/resources/icons/icon.ico`, `packages/desktop/resources/icons/*.png`, `packages/desktop/resources/icon.png`

- [ ] **Step 1: Draw the mark** as one SVG (rounded square, gradient, white "S" made of a circuit trace with three nodes).
- [ ] **Step 2: Render sizes** with the script (Playwright's Chromium renders the SVG; PNG sizes 16...1024; `.ico` with 16/32/48/64/128/256).
- [ ] **Step 3: Verify** - Run: the app build and the desktop package succeed; screenshots show the new icon in the tab and the connect screen.
- [ ] **Step 4: Commit**

### Task P1.9: call-home off, Console hidden

**Files:**
- Modify: `packages/core/src/plugin/provider.ts` (do not load the OpenCode provider plugin unless `SUPERTIA_OPENCODE_MODELS=1`), `packages/core/src/plugin/provider/opencode.ts` (already honours `OPENCODE_DISABLE_FREE_MODELS`), `packages/tui/src/component/dialog-go-upsell.tsx` (entry point), `packages/cli/src/services/updater.ts` and `packages/desktop/src/main/updater*` (disabled unless `SUPERTIA_AUTOUPDATE=1`), share handlers, Sentry initialisation, the `packages/app/src/voice/spec.ts` prompt
- Test: `packages/core/test/plugin/brand.test.ts`

- [ ] **Step 1: Write the failing test**: with default environment the provider list does not contain `opencode` or `opencode-go`; with `SUPERTIA_OPENCODE_MODELS=1` it does.
- [ ] **Step 2: Run to verify it fails**
- [ ] **Step 3: Implement** the switches; Sentry is not initialised without a DSN from `SUPERTIA_SENTRY_DSN`.
- [ ] **Step 4: Run the tests and type-check**
- [ ] **Step 5: Commit**

### Task P1.10: verification of phase 1

- [ ] **Step 1:** from the root `bun run check`; from the GUI packages `bun run lint:changed`.
- [ ] **Step 2:** `cd packages/cli && bun run build --single`; run the built `supertia.exe --help`, `--version`, `supertia run "say hi" --format json` with a throw-away model.
- [ ] **Step 3:** `cd packages/app && bun run build`; screenshot the connect screen and the home screen.
- [ ] **Step 4:** `cd packages/desktop && bun run pack` (Windows NSIS); installer name starts with `SuperTia-Setup-`.
- [ ] **Step 5:** update the ledger (P1.x statuses and notes).
