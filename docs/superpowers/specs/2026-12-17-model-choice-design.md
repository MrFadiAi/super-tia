# Model choice from the main settings — design (2026-12-17)

## Intent and why

Super Tia pins GLM through the TIA Portal settings' GLM presets: they write the config file's `model` field and the
provider keys (`provider.zai` / `provider.zai-glm`). The app's main provider/model surfaces (Settings → Providers,
Settings → Models, the composer's model chip + picker with its own `+ Connect` entry) exist and work — but only GLM
shows because only z.ai is connected. Three gaps remain:

1. The built-in free models of opencode.ai were removed with the call-home removal (P1.9), gated behind
   `SUPERTIA_OPENCODE_MODELS=1`.
2. Config-provided providers (the TIA GLM road `zai-glm`) show in Settings → Providers only with a misleading
   "Connected from your environment variables" hint and no key management.
3. Nothing tells the user other providers are connectable or that free models can come back.

The user wants: **GLM stays the default; the built-in free models come back behind a Settings toggle (their pick);
any provider connectable; the GLM key editable from the main provider settings.**

## Approaches for the free-models mechanism

- **(a) Settings toggle → opt-in-only flag `open_code_models`** — OpencodePlugin registers when the flag is on or
  the env var is set; the app's catalog filter becomes flag-aware so the picker's existing `free:opencode` group
  renders. **Chosen.**
- (b) Keep free models off; free = free-tier providers the user connects. — Offered, rejected by the user (toggle
  chosen).
- (c) Always on. — Rejected: abandons the no-call-home-by-default rule for chat traffic.
- Also considered: desktop env-at-spawn (rejected — the keep-running service survives app restarts, so the toggle
  would almost never apply; and env state is invisible to the app); flag-only with no restart action (rejected —
  with the keep-running service the "next service restart" may be weeks away, so the toggle would look broken).

## Decisions

- **Flag `open_code_models`** in the schema flag registry, member of `optInOnly` (default off in every build; needs
  `experimental.open_code_models: true` or `OPENCODE_FLAGS=open_code_models`) and of `ui` (so `GET
  /api/experimental/flag` reports it to the app). `SUPERTIA_OPENCODE_MODELS=1` stays as a dev force-on. The flag
  re-resolves live on config updates; the plugin registers at service start only, so **the toggle applies when the
  Super Tia service restarts** — the toggle flow therefore offers a restart action.
- **Restart the service from the app**: the desktop background service survives app restarts (keep-running default
  on), so "restart the app" would not apply the toggle. New platform method `restartService()` (desktop IPC →
  background service stop + ensure) following the `setSmoothScrollingEnabled` platform-IPC precedent; the toggle's
  confirm dialog offers "Restart now".
- **Config edits extend the existing patch endpoint**: `PATCH /api/experimental/config`
  (`experimental.config.update`, payload `Config.Patch`) already exists — JSONC-preserving, resolves the global
  config file by the usual precedence, reloads config live, and the app already calls it from two settings pages.
  `Config.Patch` (packages/schema/src/config.ts) gains the `experimental.open_code_models` facet so the toggle can
  write the flag. The client regenerates with `bun run generate`.
- **The GLM key edit reuses the app's own connect flow**: config-defined providers get a synthesized integration
  (core/src/config/plugin/provider.ts) with an API-key method, so the Providers page's Edit action opens the
  standard connect dialog for that provider; the resulting credential overrides the config-file key at resolution
  time and becomes a manageable account in the row. No config write and no server change needed for this facet.
- **App catalog filter flag-aware**: `OPENCODE_SERVICE_IDS` filtering in `providers/catalog/providers.ts` keeps
  `opencode`/`opencode-go` listed when the flag is on (the picker's Free group and the OpenCode console group then
  render as upstream), and filters them out when off. The `full_codemode` flag-read pattern already in the app is
  reused for the flag state.
- **GLM default untouched**: the config `model` field is never written by any of this.
- **TIA settings GLM section**: gains a hint line pointing to the main settings for model choice (the GLM
  presets stay the first-run GLM setup).

## Parts

1. **schema**: `open_code_models` into `ConfigFlag.registry` (+ `optInOnly`, `ui`). The config `experimental`
   section gains its field automatically (registry-driven).
2. **core**: OpencodePlugin unconditionally in `ProviderPlugins`, gated inside its effect (env OR flag);
   hosted-service test updated.
3. **server**: none needed — the patch endpoint and its handler exist; extending `Config.Patch` in schema flows
   through them.
4. **client**: regenerated (`bun run generate` in packages/client) after the `Config.Patch` schema change.
5. **app**: Providers page toggle section (flag read via the reported flags, write via the config patch, confirm +
   restart action via `platform.restartService()`, hidden on web); catalog filter flag-aware (reusing the existing
   in-app flag read pattern); config-provider rows get an honest description and an **Edit API key** action that
   opens the standard connect dialog for that provider (credential overrides config key, account manageable in the
   row); i18n keys in `runtime/i18n/en.ts`; toggle/restart flow as a small explicit state machine with a unit test.
6. **desktop**: `restartService` platform IPC (shared/ipc-rpc + handler + BackgroundService interface gains
   `restart`); tested through the raw IPC message format.
7. **gui-plugins**: TIA settings GLM section hint line (plugin i18n keys).
8. **docs**: this design; a plan; PLAN.md P1.9 row updated; PRIORITY.md entry.

## Non-goals

- No live plugin re-registration: the flag flip applies at the next service start (restart action provided).
- No Console/Go marketing surfaces beyond the hosted provider itself: catalog-driven, the Console row appears only
  once signed in; the Go row only with a saved Go key.
- No change to the GLM presets, the import tools, or the picker's connect flow.

## Review focus (inputs the spec implies but no task's tests exercise)

1. **User's real config has unquoted keys** (their `supertia.json` mixes quoted and unquoted keys — invalid strict
   JSON that jsonc-parser's lenient parse tolerates). The edit helpers must round-trip it without corrupting the
   file. Test with a fixture of that exact shape before touching the real file; never edit the real config from a
   test.
2. **The keep-running service survives app restarts** — any design that relies on "the user restarts the app" fails
   silently. Covered by the restart action; tests cover the IPC; the toggle copy names what applies when.
3. **Web (non-desktop) runs of the app**: no platform.restartService — the restart action hides, the description
   says applies at next service start.
4. **A paid+free mixed picker**: with the flag on, the picker must keep its popular-first ordering and put the Free
   group last (existing `splitFreeModels` handles this — verify, don't rework).
5. **Never edit the user's real config from a test or a live check** — live verification runs the dev server
   against a COPY of their config in an isolated config dir; the real file is only written when the user flips the
   toggle in the installed app.
