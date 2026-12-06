# TIA Agent — Electron + React App Feature Inventory

> Source: `D:\Tools\tia-agent` (read-only recon, 2026-12-03). Scope: `electron/`, `src/`, `packages/*`, `shared/`, `types/`, `docs/`, `.claude/`, `public/`, `resources/`, `scripts/`, root configs, `.github/workflows`. `mcp-host/` (Python host) and `.config/` are covered elsewhere and are only referenced where the Electron side touches them.
>
> Every claim below is backed by a file path. "FE" = renderer (`src/`), "Main" = Electron main (`electron/main/`), "Preload" = `electron/preload/index.ts`.

---

## 0. Quick orientation

| Item | Value | Source |
|---|---|---|
| Package name | `tia-agent` | `package.json:2` |
| Version | `0.14.2` | `package.json:4` |
| Product name | `TIA Agent` | `electron-builder.json:4` |
| Upstream | Fork of OpenAgentPlatform **Dive** (`repository.url` still points at Dive) | `package.json:15-18` |
| Stack | Electron 39 + React 18 + TypeScript 5.6 + Vite 7 + Jotai + react-router (hash router) + i18next | `package.json`, `src/router.tsx` |
| Python host | `mcp-host/` git submodule (`https://github.com/MrFadiAi/dive-mcp-host.git`) | `.gitmodules` |
| TIA worker | External C# repo `D:\Tools\tia-portal-mcp` — spawned **directly by Electron main**, not via the Python host | `electron/main/ipc/tia.ts:57-64` |

Two independent "backend" connections exist side by side:
1. **Python MCP host** (`dive_httpd`, FastAPI) — spawned by Main, discovered via a "bus" file, then the renderer monkey-patches `window.fetch` to prefix `http://localhost:<port>` (`src/ipc/init.ts:97-107`). All chat/config/tools/docs/skills APIs go through it.
2. **TIA Portal MCP server** (C# `TiaMcpServer.exe`) — spawned by Main as a child process speaking JSON-RPC over stdio (`electron/main/ipc/tia.ts`). Only the TIA-specific UI (project bar, project select, panel, Download, Compare) and the "Approve Always" button use it, via `tia:*` IPC.

---

## 1. App identity & packaging

### 1.1 Identity
- `appId`: `ai.oaphub.tia-agent` (`electron-builder.json:3`)
- `productName`: `TIA Agent`; window title `"TIA Agent"`; `document.title` set to `"<chat title> - Tia Agent"` (`electron/main/index.ts:122`, `src/views/Chat/index.tsx:176`)
- Copyright string still `"Copyright © 2025 Open Agent Platform"` (`electron-builder.json:5`)
- Artifact name: `${productName}-electron-${version}-${os}-${arch}.${ext}`, output `release/${version}` (`electron-builder.json:7,19`)
- `asar: true`, `asarUnpack: **/*.node` (`electron-builder.json:6,15-17`)

### 1.2 Icons / assets
- `public/icon.ico`, `public/icon.png` (tray + packaged window icon), `public/tia-agent-icon.svg` (favicon via `index.html`), `build/icon.{ico,png,icns}` (electron-builder default icon dir), `public/image/**` (provider SVGs, `logo_oap.png`, UI glyphs) — `public/image` is copied to `resources/image` as extraResources (`electron-builder.json:186-190`).
- **Bug:** window icon path is `path.join(process.env.VITE_PUBLIC, "favicon.ico")` but no `favicon.ico` exists in `public/` (`electron/main/index.ts:123`).
- Bundled `electronLanguages`: the 22 locale codes (`electron-builder.json:14`).

### 1.3 Installer targets (`electron-builder.json`)
| Platform | Target | Notes |
|---|---|---|
| Windows x64 | **NSIS** | `oneClick:false`, `perMachine:false` (per-user), `allowToChangeInstallationDirectory:true`, `deleteAppDataOnUninstall:true` (`:174-179`) |
| macOS arm64+x64 | dmg + zip | hardenedRuntime, entitlements `resources/mac/entitlements.mac.plist`, notarization via `scripts/notarizer.js` (afterSign), `darkModeSupport`, mic/camera usage strings mention "Jitsi video conferencing" (Dive leftover) |
| Linux x64 | AppImage | `executableName: tia-agent`; desktop `MimeType: x-scheme-handler/dive;` (**stale — registered scheme is `tia-agent`**) (`:129-137`) |

### 1.4 Bundled runtimes (extraResources)
Copied from `bin/<tool>/<platform>/` into `resources/<tool>/`:
- **Node.js 22.22.0** (win-x64 only in `extraResources.win`; linux downloads at runtime, see §1.5). Windows filter: `node.exe, npx.cmd, npm.cmd, node_modules/**` (`electron-builder.json:86-95`).
- **uv 0.6.9** (`uv.exe`/`uvx.exe` or `uv`/`uvx`) — win + mac + linux (`:96-100,139-145`).
- **Python 3.12** (installed via `uv python install 3.12`) — win + mac + linux (linux excludes `lib/libpython3.12.so`) (`:101-108,146-153`).
- **mcp-host** (win + linux only): whole dir minus `.venv`, `logs`, `tests`, `*.env`, `command_alias.json`, `dive_httpd.json`, `mcp_config.json`, `model_config.json` (`:110-126,154-170`).
- **prebuilt/** (dive-mcp Rust binary) — currently only `.gitkeep` (`prebuilt/`, `:180-185`).

### 1.5 Download scripts
| Script | What it does |
|---|---|
| `scripts/download-node.ts <platform>` | Downloads `node-v22.22.0-<platform>.{zip\|tar.gz}` from nodejs.org into `bin/node/<platform>` (skips if present) |
| `scripts/download-uv.ts <platform> <arch>` | Downloads uv `0.6.9` release archive from GitHub into `bin/uv/<platform>-<arch>`; follows redirects; handles cross-arch on macOS via `arch -x86_64/-arm64` |
| `scripts/download-python-via-uv.ts <platform>` | Runs `uv python install 3.12` with `UV_PYTHON_INSTALL_DIR=./tmp`, copies the `cpython-*` tree into `bin/python/<platform>` |
| `scripts/download-python.ts <platform>` | Alternative: downloads python-3.12.10 embed-amd64 zip (not wired into npm scripts) |
| `scripts/download-host-deps.ts` | `uv sync --frozen` in `mcp-host/` (dev dependency install) |
| `scripts/before-package.ts <platform>` (`npm run prepare-python`) | `uv export` → `uv pip install -r requirements.txt --target <site-packages>` + `uv pip install .` for dive_mcp_host into the bundled Python; writes `bin/dive_httpd` launcher script (macOS does both arches) |

npm wiring (`package.json:35-49`): `download:windows-bin` = node+uv+python; `download:darwin-bin[:x64|:arm64]`; `download:linux-bin` = uv+python (no node — Linux fetches node at first run, §4.1); `package:windows` = download + `build:electron` + `electron-builder --win nsis --x64 --publish=never`.

### 1.6 Updater (`electron/main/update.ts`, `src/updater.tsx`, `src/hooks/useUpdateProgress.ts`)
- `electron-updater` autoUpdater; `autoDownload=false`; checks 3 s after launch then every hour when packaged (`:36-53`).
- **Primary feed**: generic `https://oaphub.ai/api/v1/version` with headers `User-Agent: DiveDesktop/<ver>`, `X-Dive-Id: <CLIENT_ID>` (`:12,133-146`). **Fallback**: GitHub releases `OpenAgentPlatform/Dive` (`:14-18`). Both point at **Dive**, not TIA Agent.
- IPC: `check-update`, `start-download`, `quit-and-install` (invoke); events `update-can-available`, `download-progress`, `update-downloaded`, `update-error` (`:80-121`).
- Renderer: "auto download" toggle persisted in `localStorage.autoDownload` (`src/updater.tsx:14-15`); UpdateButton in Header shows ready/downloading/click-to-install (`src/components/UpdateButton.tsx`). macOS never auto-downloads.
- A parallel **Tauri** updater branch exists (`src/updater.tsx:58-96`) — dead in Electron.

### 1.7 Deep links / protocol
- Scheme registered: `tia-agent` (`electron-builder.json:8-13`; `app.setAsDefaultProtocolClient("tia-agent")` in `electron/main/index.ts:55-61`).
- Second-instance and `open-url` both call `deeplinkHandler` (`:38-52`).
- `deeplink.ts:12-30` classifies URLs: `login` **only if URL starts with `dive://signin/`**, `refresh` (contains "refresh"), `mcp.install`, `mcp.oauth.redirect`, `open` (never produced), else `unknown`.
  - **Risk:** the login deep link will never match for `tia-agent://signin/<token>` — OAP browser login cannot complete in the rebranded app.
- Linux AppImage: writes `~/.local/share/applications/oaphub-dive.desktop` with `Name=Dive`, `MimeType=x-scheme-handler/dive` (`deeplink.ts:118-171`) — stale brand.
- `mcp.install` flow: `tia-agent://...mcp.install?name=<n>&config=<base64 json>` → Main sends `mcp.install` `{name, config}` → `App.tsx` decodes (`parseMcpInstallConfig`); stdio servers (or any with `command`/`args`) show a confirm popup (`deeplink.mcpInstallConfirm` + `<pre>command args</pre>`); others open Setting→Tools with `installToolBufferAtom`; `Tools/index.tsx:153-178` merges it into `mcp_config.json` (`:158-178`).

### 1.8 Autostart, tray, window lifecycle
- `system:getAutoLaunch/setAutoLaunch` → `app.setLoginItemSettings({openAsHidden:false})` + `electron-store` `preferences.autoLaunch` (`electron/main/ipc/system.ts:23-37`). AppImage path uses `~/.config/autostart/dive-ai.desktop` (`platform/appimage.ts`).
- `minimalToTray` default **true** (`store.ts:5-10`): window `close` is intercepted and hidden unless quitting (`index.ts:162-170`); tray icon with Open/Quit (`tray.ts`); `Ctrl/Cmd+W` hides or closes based on the same flag (`src/atoms/hotkeyState.ts:263-275`).
- Single instance lock; second instance focuses the window (`index.ts:33-48`).
- Custom privileged schemes: `local-file://` (file read for images) and `img://` (serves `public/image/*`) (`protocol.ts`).
- `setWindowOpenHandler`: only `https:` links open externally (`index.ts:155-160`).

### 1.9 On-disk layout (`electron/main/constant.ts:29-38`)
Root `~/.dive/` (name **not** rebranded): `bin/` (linux node), `scripts/` (user MCP scripts, `system:openScriptsDir`), `config/` (packaged) — dev uses `<repo>/.config/` — `host_cache/` (bus file, deps, `host-cache` store), `log/` (`main-electron.log`, `host/`), `skills/` (`DIVE_SKILL_DIR`), `.client` (random 16-char CLIENT_ID, `oap.ts:29-39`), `db.sqlite` (dive_httpd checkpointer). electron-store files: `preferences.json`, `oap.json` (token), `host-cache.json` (lockHash).

### 1.10 Tauri remnants (dead code / to drop)
`src-tauri/` (full Tauri app + icons), root `Cargo.toml` (workspace member `src-tauri`), `Cargo.lock`, 13 `@tauri-apps/*` devDependencies (`package.json:79-91`), `isTauri`/`isWeb` branches in every `src/ipc/*.ts`, `src/ipc/init.ts:waitHostBus/initTauriFetch`, `TauriUpdater`, `vite.config.ts` (Tauri vite config), `npm run dev:tauri`, `scripts/docker/build-linux-tauri.sh`, `docker/linux-tauri-build/`, `public/linux/dive-ai.desktop`, `release-tauri` job in `.github/workflows/release.yml`, `tauriErrorLog` in `src/main.tsx:13`.

---

## 2. Complete screen / overlay inventory

Router (`src/router.tsx`): hash router under `<Layout>`: `/` → `Welcome`, `/chat`, `/chat/:chatId` → `Chat`, `/setup` → `Setup`. `Layout.tsx` mounts `HistorySidebar`, `Header`, `<Outlet>`, `Overlay`, `GlobalToast`, `KeymapModal`, `RenameConfirmModal`, `CodeModal`; sidebar/header hidden while `isConfigNotInitializedAtom` is true.

### 2.1 Boot sequence
- `src/main.tsx` → `initPlatform()` (sets `window.PLATFORM`) → `<Root>`.
- `Root.tsx`: `initFetch()` waits for the host port (`app-port` IPC or polling `env:port`), patches `window.fetch`, polls `/api/ping` every 50 ms; loads hotkey map + `/api/config/model`; migrates `model_config.json` → `model_settings.json` if missing; shows `InstallHostDependencies` until done.
- `App.tsx`: removes the HTML splash (`window.postMessage removeLoading`), loads tools + MCP config, registers backend events (OAP login/logout/refresh, `mcp.install`, `mcp.elicitation`), fetches OAP user, writes OAP model group if none, sets `document.documentElement.lang`.

### 2.2 Views (`src/views`)

| View | What the user sees / can do | Backend / IPC |
|---|---|---|
| `Welcome.tsx` (`/`) | If never initialized, no OAP login and no model groups → `Login`. Else: title/subtitle, **TiaProjectSelect** card (scan → pick project → pick devices → "Start chat"), "Change Project" button, `ChatInput` (page=`welcome`; submits by navigating to `/chat` with `state.initialMessage`+files), and up to 3 recent chats as clickable suggestion cards | `/api/chat/list` |
| `Login.tsx` | Two cards: "Use own API key" (→ `/setup`, sets `localStorage.isInitialized`) and "Sign in / Sign up with OAPHub" (both buttons call `openOapLoginPage(false)` — signup button is wrong, `:70-78`) | `oap:login` |
| `Setup/index.tsx` + `Setup/ModelConfigForm.tsx` | First-run provider form driven by `defaultInterface[provider]` fields (apiKey, baseURL, skip TLS, model dropdown fetched live, Bedrock creds, Azure fields); submit saves config + toast | `/model_verify`, `llm:*ModelList`, `writeRawConfigAtom` → `/api/config/model/replaceAll` |
| `Chat/index.tsx` (1105 lines) | See §2.3 | |
| `InstallHostDependencies.tsx` | Full-screen log console streamed during host dependency install (Windows/Linux first run) | IPC `install-host-dependencies-log` |
| `Layout.tsx` | Shell described above | |

### 2.3 Chat view (`src/views/Chat/index.tsx`, `ChatMessages.tsx`, `Message.tsx`)
Layout top→bottom: **TiaProjectBar** → scrolling message list → **ChatInput**; **TiaPanel** as a right side panel.

Sending: `onSendMsg` builds `FormData{message, chatId?, files[], instructions?}`; if `tiaBatchContextAtom` holds selected block paths they are prefixed as `[Selected blocks: a, b]\n\n`. New chats use `__temp__<ts><rand>` ids until `chat_info` arrives, then state is migrated to the real id and the URL replaced (`:340-408, 761-825`).

Streaming parser (`handlePost`, `:576-960`): reads SSE `data:` lines, each `{message: JSON string}` with `type`:
- `text` → append to current assistant message.
- `tool_calls` → emits `<tool-call toolkey=N name="..." messageid=...>##Tool Calls:<base64>` block.
- `tool_result` → appends `##Tool Result:<base64>`; special-case `add_mcp_server` triggers `loadTools()`.
- `chat_info` → `{id,title}`; migrates temp→real; `loadHistories()`.
- `message_info` → `{userMessageId, assistantMessageId}` to re-key DOM ids.
- `interactive` → `authentication_required` (forces MCP restart via `/api/config/mcpserver?force=1`, shows **AuthorizePopup** with tool name/url; confirm opens Setting→Tools→Connector; cancel posts `/api/tools/login/oauth/callback?code=''&state=`) or `elicitation_request` → pushes to `elicitationRequestsAtom` → `PopupElicitationRequest`.
- `token_usage` → `{modelName,inputTokens,outputTokens,userToken,customPromptToken,systemPromptToken,timeToFirstToken,tokensPerSecond,contextWindow}` stored on the message for the tokens popup.
- `error` → `{type:"rate_limit_exceeded"}` renders `<rate-limit-exceeded>` card; other errors appended as error text.

Other actions: **Abort** (Esc or Stop button: cancels the reader + `POST /api/chat/:id/abort`), **Retry** (`/api/chat/retry` JSON), **Edit** user message inline (`/api/chat/edit` FormData, re-attaches files; local paths via `util:readLocalFile`), **Copy** (strips tool-call and `<think>` blocks), `chat-message:copy-last` hotkey, per-chat instructions appended on send/retry/edit.

Loading history (`loadChat`, `:140-285`): `GET /api/chat/:id` → folds raw `user/assistant/tool_call/tool_result` rows into `Message[]`; consecutive assistant chunks merge; tool_call/tool_result rows are base64-packed into the same `<tool-call>` markup.

`Message.tsx` rendering (react-markdown + remark-gfm + remark-math + rehype-katex + rehype-raw):
- Custom tags: `tool-call` → `ToolPanel` (collapsible "Tool Calls: name" with pretty-printed JSON Call/Results + copy buttons); `think` handled in JS via `splitThinkSegments` (`src/utils/markdown.ts`) → one `<details class="think-details">` per reasoning segment with live "Thinking…" dots while streaming; `thread-query-error` → `<details>`; `chat-error`, `system-tool-call` spinner, `rate-limit-exceeded`.
- Code blocks: `mermaid` → inline `<Mermaid>` (routes before length check); >10 lines → "Preview code" button opening **CodeModal** (live-streams while generating); else inline with Prism (`tomorrow`/`oneLight`) + Copy.
- Links: copy-URL button on hover; links whose text contains "audio"/"video" render `<audio>`/`<VideoPlayer>`; `img` → `<Zoom>` (copy/download) with `https://localfile` → `local-file:///` rewrite.
- Per-message footer: Copy; user: Edit; assistant: Retry (only when id contains "-"); **Tokens** button → `TokenUsagePopup`.
- `FilePreview`: images via `Zoom`, others as file chips.

`TokenUsagePopup.tsx`: model name, input/output counts, **composition donut** (chart.js) of user / langchain(4) / custom prompt / system prompt / MCP tool prompt (derived = input − others), TTFT and tokens/s with tooltips, **Context Usage bar** (`used / contextWindow`, percent, warning + "(auto-compact at 80%)" when over threshold via `computeContextUsage`).

`ChatMessages.tsx`: auto-stick-to-bottom logic, scroll-to-bottom button (hover-reveal), `scrollToMessage` with dynamic bottom padding (used by history search jump), loading spinner, optional `ActiveToolsPanel` (**never passed** — dead).

`CodeModal.tsx`: resizable side panel (drag handle, 20–80 % width, CSS var `--code-modal-width`), tabs Code / Preview (preview for `mermaid|html|svg|xml`; HTML in sandboxed iframe via blob URL), copy, auto-scroll while streaming; registered as a `Surface` layer so Esc closes it first.

### 2.4 Chat input (`src/components/ChatInput.tsx`, 1665 lines)
- Textarea (auto-height, IME composition safe), Enter=send, Shift+Enter newline, Alt+Enter insert newline, Esc=abort while streaming.
- **Files**: attach button, drag&drop overlay, paste images (dedupe by name/size/mtime), previews with remove, hotkey `Ctrl/Cmd+U`. `ACCEPTED_FILE_TYPES="*"`.
- **Draft autosave** per chat (`draftMessagesAtom`, cleaned against existing history).
- **Message history** ArrowUp/ArrowDown at cursor start/end (localStorage, 50 entries, `src/utils/messageHistory.ts`).
- **Banners**: "model doesn't support tools" with Enable/Disable tools toggle; "no model" banner.
- **TIA controls** (button group, `:1560-1622`): **Guide Mode** toggle (`guideMode`), when on shows **SCL / STL language toggles** (`codeLanguages`, at least one must stay), **Code Review Mode** toggle (`codeReviewMode`), **per-chat Instructions** button → inline editor textarea + "Import .md/.txt" (`chatInstructionsAtom` persisted in localStorage, sent as `instructions` form field).
- **ModelSelect** dropdown (all active models across groups; persists `localStorage.selectedModel`).
- **ToolDropDown**: enable/disable MCP servers and sub-tools from the input bar (`exclude_tools`).
- **Suggestion menus**: `@` → tools (`@server/tool`) + built-in `@search`; `@/` or `@C:/` → **path autocomplete** (`path:search`, `Ctrl+S` toggles fuzzy mode → `path:fuzzy-search`, recent paths in localStorage); `/` → built-in commands `new-session, copy, models, settings, mcp, model` + **skills** (`/api/skills/`); `/model <q>` → model picker.
- Stop / Send buttons with tooltips.

### 2.5 History sidebar (`src/components/HistorySidebar.tsx`) and Header
- Header (hamburger inside sidebar): `New chat` (Ctrl+Shift+O), **Download** (batch download overlay), **Compare** overlay button, **Search history** (Ctrl/Cmd+K), list with **Starred** section then normal chats; each item: title, date, streaming indicator, `…` menu → Star/Unstar, Rename (→ `RenameConfirmModal`, `PATCH /api/chat/:id {title}`), Delete (→ confirm, `DELETE /api/chat/:id`). Footer: OAP avatar/username/level or "Manage & Settings" → opens Setting overlay on last-used tab.
- `Header.tsx` (app bar): sidebar toggle, `UpdateButton`, in-chat **search** button (Ctrl/Cmd+F), `?` help → `KeymapModal` (lists every hotkey from `shared/keymap.ts`).

### 2.6 Overlay pages (`src/views/Overlay/index.tsx`, `layerState.ts`)
`OverlayType.page ∈ {Setting, Connector, History, Compare, Download}`; overlays stack, each with `.overlay-mask`; `layersStackAtom` gives Esc-a-layer-at-a-time semantics.

#### Setting (`Setting.tsx`) — sidebar tabs **Tools, Model, Account, System, Docs** + OAPhub dashboard link (when logged in) + version footer.

| Tab | File | Features | Backend |
|---|---|---|---|
| **Tools** | `Tools/index.tsx` (1777), `Popup/CustomEdit.tsx` (1849), `Popup/OAPServerList.tsx` | List of MCP servers (status light, OAP badge/store link, command-not-found warning, "install failed" label, enable Switch, expandable sub-tool checklist with Enable all/Disable all + Save, unsaved-changes popup, error text); tabs All/OAP/Custom + text filter; header: OAP store picker, **Add custom** (form: name, command, transport select `stdio/sse/streamable/websocket`, args list, env key/value pairs, headers key/value, URL, verify-SSL toggle, `initialTimeout` (min 10), `toolCallTimeout` (default 600)), **Add JSON** / **Edit JSON** (CodeMirror JSON editor with jsonlint + custom linter, copy, download, multi-server add), **Reload all**; per-tool `…` menu: Detail, Reload, Edit, Connect/Disconnect (OAuth connectors), Delete; connector OAuth flow streams `auth_url` and opens browser; tool install log viewer (`/api/tools/logs/stream`) | `GET /api/tools`, `GET/POST /api/config/mcpserver[?force=1]`, `POST /api/tools/login/oauth`, `POST /api/tools/login/oauth/delete`, `POST /api/tools/login/oauth/callback`, `POST /api/plugins/oap-platform/config/refresh`, `util:checkCommandExist`, OAP `oap:*` |
| **Model** | `Model/Layout.tsx`, `GroupItem.tsx`, `Popup/{GroupCreator,GroupEditor,ModelsEditor,CustomId,AdvancedSetting}.tsx`, `Popup/SpecialParameters/{NonStreaming,ReasoningLevel,TokenBudget}.tsx`, `ModelVerify.tsx`, `ParameterPopup.tsx` | Provider table (Provider/Info/Models/Status); **New provider** (any of 16 providers; `oap` hidden unless `window.isDev`); per group: toggle active, edit key/credentials (GroupEditor: show/hide key, copy, verify), **Models editor** (search, reload list, checkboxes, **Custom model ID** add, per-model menu Verify/Ignore/Advanced/Delete, "expired" badge, verify on save with skip/next-time/ignore options); **Advanced setting** popup: Streaming mode (`disable_streaming`), special params (`reasoning_effort` for o3-mini; **Token budget** 1024–64000 toggle for anthropic/bedrock non-claude-3-5 → saved as `thinking:{type:"enabled",budget_tokens}`), free-form custom params (name/type int/float/string/value, dedupe check), Verify button; **Custom instructions** popup (global rules editor) | `/model_verify`, `llm:*ModelList`, `/api/config/model/replaceAll`, `/api/config/customrules` |
| **Account** | `Account.tsx` | OAP login/signup buttons; logged-in: avatar, username (edit → oaphub `/u/account`), email, plan badge BASE/PRO, usage analytics link, subscription dates, remaining usage `$` + progress bar (model vs MCP), BASE warning, token package (coupon) section, MCP rate-limit warning, Sign out | `oap:getMe/getUsage/limiterCheck/logout` |
| **System** | `System.tsx` | Theme (system/light/dark), Minimize to tray (non-mac), Auto launch, Auto download updates, **Language** select (22 locales), **Default system prompt** on/off + "Custom instructions" shortcut (opens Model tab + flashes popup), **TIA Portal Openness Access → "Approve Always"** (Windows only; launches elevated whitelist script; status text), **Delete all sessions** (danger, confirm → purge) | `system:*`, `tia:whitelistOpenness`, `DELETE /api/chat/purge` |
| **Docs** (RAG) | `Docs.tsx` | Status badge (retriever ready, docs/chunks/dims), **Embedding model** switch (input + Switch, auto re-index), upload dropzone (`.pdf,.txt,.md,.markdown,.rst,.html,.htm`), **Index folder** (native folder picker) with Reindex toggle + live progress bar/phase, document table (source/chunks/indexed at/Delete, pagination 5/page, Refresh, Delete all), **Search** tester (query, top 5, `max_distance`, `source_filter` dropdown, results with distance) | `/api/docs/{stats,list,upload,index,progress,delete/:source,search,model}`, `util:openFolderDialog` |

#### History (`Overlay/History.tsx`, 712 lines) — full-screen chat search
Debounced (300 ms) `POST /api/chat/search {query, max_length:100}`; result rows with highlighted title/content snippets; click navigates to the chat and scrolls to the message with a flash highlight; **multi-select** with Select all / Delete selected (`POST /api/chat/bulk-delete`), per-row menu Star/Rename/Delete; New chat button.

#### Download (`Overlay/Download.tsx`, 385 lines) — **Batch Download screen**
Project select → PLC checklist (label = software name, secondary = device name; secondary-function PLCs like `carrousel/snijtool` sort last); options: Refuse DB reinit (`keepActualValues`, default on), Start after, Auto-compile, Stop before, PLC **password**, scope `Changed only | Whole program (resets DBs)`, **PG/PC interface** override (persisted `localStorage["download.pgPcInterface"]`, options seeded from preview results' `routeInterfaces`). Buttons: **Check readiness** (preview), **Download** (confirm dialog), **Stop** (between PLCs). Runs one `download_plcs` `tiaCallTool` per PLC sequentially; rows show status icon, message, `E/W` counts, expandable **TIA prompts receipt** (type/answer/applied/why). Pure helpers in `src/utils/downloadPanel.ts` (`buildDownloadArgs`, `applyResult`, `buildPlcOptions`, `comparePlcLabels`, `countByStatus`).

#### Compare (`Overlay/Compare.tsx`, 543 lines) — **EXCLUDED from new product; boundaries**
Purpose: diff PLC program blocks of two open TIA projects (any versions). UI: Side A / Side B cards (project select → PLC device select, device names preferred), **Compare** button → `window.ipcRenderer.tiaCallTool("compare_plc_blocks", {plcNameA,tiaVersionA,plcNameB,tiaVersionB})` (single IPC call, 10-min `tools/call` timeout). Result sections tabs Blocks / Tag tables / UDT types (only if returned), category pills changed/added/removed/unchanged with counts, roster pane (name/type), diff pane: side-by-side A|B with identical runs collapsed (`collapseIdenticalRuns`), Siemens syntax highlighting (`tokenizeSiemensLine`) and green+bold changed tokens. **IPC used:** only `tia:callTool` (no new channels). **Files to exclude:** `src/views/Overlay/Compare.tsx`, `src/styles/overlay/_Compare.scss`, `src/utils/compareResult.ts`, `src/utils/siemensDiff.ts`, `test/utils/{compareResult,siemensDiff}.test.ts`, `compare` i18n keys, the Compare button in `HistorySidebar.tsx:295-307`, `"Compare"` in `layerState.ts:5` and `Overlay/index.tsx:41-46`, and the `tia:callTool` 10-minute timeout comment (`tia.ts:28-33`). Shared helpers that must **stay**: `compareNatural` (in `tiaDevices.ts`, also used by Download), `tiaOpenProjectsAtom`.

### 2.7 TIA-specific UI
| Component | Role | IPC |
|---|---|---|
| `TiaProjectSelect/index.tsx` (Welcome) | Auto-connects on mount (`tiaStatus` → `tiaConnect`), `scan_open_projects` → project cards (version badge V16/V18/v21, PLC names, blocks/tags/devices stats, device chips) → **device picker** step (`DeviceScopeList`, Select all/Clear all, "No device focus" note) → **Start chat**; states: Scanning / Not detected (Scan Again) / Connected (Rescan ↻) / Disconnected (Scan for TIA Portal) | `tia:status/connect/callTool(scan_open_projects)/updateContext` |
| `TiaProjectBar/index.tsx` (in chat, always visible) | **Back** to main; connected: status dot, version pill, project name, device-scope chips (→ device name when differs), **Devices** button (popover: grouped PLC/HMI/Other toggles, Apply — re-fires `tia:updateContext` mid-chat), PLC names, stats, **Panel** toggle, ✕ Disconnect (clears binding + version file); unbound with open projects: "No project connected" + Devices + **Connect** dropdown (quick connect, unscoped); bare: Back + Select devices (project list → devices) | `tia:updateContext` |
| `DeviceScopeList/index.tsx` | Shared grouped chip list (PLC devices / HMI devices / Other devices with counts) | — |
| `TiaPanel/index.tsx` + `actions.ts` (right side panel) | Header with status dot, Connect/Refresh, Close; tabs **Project / Blocks / Tags / Hardware / HMI** (each probes a list of candidate tools in order, e.g. `browse_project_tree` → `list_projects` → `get_project_info`); tree with type icons (FB/FC/OB/DB/UDT/folder/device/HMI/tag), block **checkboxes** → footer "N blocks selected" Clear / **Send to Chat** (sets `tiaBatchContextAtom`); **hover action chips** on leaves in Blocks/Tags/HMI (`Show code, Call graph, Callers, Callees, Cycles, Dead code?` / `Trace tag` / `Describe screen`) → compose a `[From TIA Panel] Project: … (TIA Vn), path: …` message and **auto-send** via `pendingChatMessageAtom` (flushed by Chat when idle) | `tia:connect/callTool` (injects `tiaVersion` from binding) |

State: `tiaConnectionState.ts` (status, project info, selected project/devices, installed versions, open projects, **per-chat bindings** `tiaChatBindingsAtom[chatId] = {project, version, devices}`, `currentTiaBindingAtom`), `tiaPanelState.ts` (panel open, selected blocks, batch context, pending message). `tiaSelectedVersionAtom`/`tiaInstalledVersionsAtom`/`tiaScanVersions` are declared but unused.

### 2.8 Popups / modals (`src/components`)
`PopupConfirm` (generic confirm/cancel dialog, props: title, zIndex, footerType, disabled, listenHotkey, footerHint), `PopupWindow` (overlay shell with Escape handling), `PopupElicitationRequest` (MCP elicitation form rendered from `requestedSchema`, Accept/Decline; responds `POST /api/tools/elicitation/respond {request_id, action, content}` or `lipc:elicitation`), `PopupElicitationList` (queue with Accept all / Decline all), `Modal/KeymapModal`, `Modal/RenameConfirmModal`, `SearchBar` (in-chat find bar: next/prev/close, match counter, CSS Custom Highlight API + minimap markers in `src/ipc/search.ts`), `Zoom` (lightbox with copy image / copy URL / download), `VideoPlayer` (play/pause/fullscreen/speed/volume/download), `UpdateButton`, `Toast`/`GlobalToast`, `SuggestionMenu`, `DropDown`/`DropDownSearch`, `Select`/`SelectSearch`, `Tabs`, `Switch`, `CheckBox`, `InfoTooltip`, `MultiTooltip`, `ScrollFade`, `InfiniteScroll`, `ThemeSwitch`, `ClickOutside`, `CustomInstructions` (**unused dead code** with TIA rule templates).

---

## 3. Settings & configuration model

### 3.1 Files the Electron side creates / reads (`electron/main/service.ts:56-113`)
| File | Created by | Read/written by | Content |
|---|---|---|---|
| `config/mcp_config.json` | `initApp` (empty `{mcpServers:{}}`; re-adds `__SYSTEM_DIVE_SERVER__` stdio entry if `prebuilt/dive-mcp*` exists) | FE Tools tab (GET/POST `/api/config/mcpserver`) | `{mcpServers:{<name>:{enabled, command?, args?, env?, headers?, url?, verify?, transport, initialTimeout?, toolCallTimeout?, exclude_tools?:string[], disabled?, extraData?:{oap?:{id,name,planTag,description}}}}}` (`toolState.ts:4-24`, `CustomEdit.tsx:50-112`) |
| `config/customrules` | `initApp` (empty) | FE Model→Custom instructions (`GET/POST /api/config/customrules`, body = raw text) | user-authored global rules |
| `config/custom_rules` | `tia:updateContext` (`tia.ts:221-256`) | Python host (system prompt) | **auto-generated** TIA context rules from `TIA_CUSTOM_RULES_TEMPLATE` (`tiaCustomRules.ts:6-52`): version, project, optional **Device Scope** block (focused PLC/HMI lists, software→device name mapping rules, tool-usage rules: preview-then-apply, compile after write, `read_cross_references filter="UnusedObjects"`). `version=null` → writes "Not connected"/"None". Note: two files (`customrules` vs `custom_rules`). |
| `config/model_config.json` | `initApp` (`{activeProvider:"none", configs:{}, enableTools:true}`) | FE `/api/config/model` + `/replaceAll` (wholesale overwrite) | `RawModelConfig` (`configState.ts:73-87`) |
| `config/model_settings.json` | FE `Root.tsx` migration or Main `util:setModelSettings` | FE group editor | `ModelGroupSetting` (`types/model.d.ts:87-94`): `{groups: LLMGroup[], disableDiveSystemPrompt, common:{configuration:{temperature,topP}}}` |
| `config/dive_httpd.json` | `initApp` | Python host | `{db:{uri:"sqlite:///~/.dive/config/db.sqlite", pool_*…, migrate:true}, checkpointer:{uri}}` |
| `config/plugin_config.json` | `initApp` | Python host | `[{name:"oap-platform", module:"dive_mcp_host.oap_plugin", config:{}, ctx_manager:"…OAPPlugin", static_callbacks:"…get_static_callbacks"}]` |
| `config/command_alias.json` | `initApp` | Python host | Windows packaged: `{"npx": resources/node/npx.cmd, "npm": resources/node/npm.cmd}` else `{}` |
| `config/tia_default_version` | `tia:updateContext` (string e.g. `"18"`; deleted on disconnect) | C# TIA MCP server (version routing fallback) | — |
| `oap_config.json` | — | Python host only | **not referenced anywhere in `src/` or `electron/`** |
| `rag_sources/` | — | Python host only (RAG uploads) | not referenced in FE |
| `~/.dive/mcp/fs.json` | Rust `dive-mcp` | Rust `dive-mcp` | `{fs:{allow_dir:string[]}}` allowed dirs for its fs tools (`packages/dive-mcp/src/service/mod.rs:28-60`) |

### 3.2 Model config fields (`model_config.json` ↔ `RawModelConfig`)
| Field | Meaning | Where toggled |
|---|---|---|
| `activeProvider` | key of the active provider config | `selectModelAtom`, ModelSelect |
| `configs[provider]` = `{modelProvider, apiKey?, baseURL?, model, configuration:{temperature,topP}, active, enableTools?, disable_streaming?, toolsInPrompt?, custom?, isCustomModel?, verifyStatus?}` | legacy flat per-provider config derived from `model_settings.json` groups (`helper/model.ts:intoRawModelConfig`) | Model tab |
| `enableTools` | global tool-calling on/off (also mirrored per model `enableTools`) | ChatInput banner toggle |
| `disableDiveSystemPrompt` | suppress the built-in Dive system prompt | System tab "Default system prompt" |
| `guideMode` | read-only guided mode (backend appends `guide-mode` skill instructions) | ChatInput Guide button |
| `codeReviewMode` | code-review mode prompt | ChatInput shield button |
| `codeLanguages` | `["scl","stl"]` subset the agent should use | ChatInput SCL/STL toggles (shown when guide mode on) |
| `contextWindow` | model context window for auto-compaction; **must be preserved on every replaceAll** (see `configPayload.ts`) | set by backend/`[1m]` model marker; FE only preserves it |
| `autoCompact` | auto-compaction on/off | FE only preserves it |
| `maxTokens` (on `LLMGroup`), per-model `custom.{reasoning_effort, budget_tokens, thinking:{type:"enabled",budget_tokens}, disable_streaming}` | advanced params | AdvancedSetting popup |
| `verifyStatus` per model: `ignore/success/successInPrompt/unSupportTool/unSupportModel/unVerified/error/verifying/abort` | outcome of `/model_verify` (`ModelVerify.tsx:getVerifyStatus`) | ModelsEditor |

`writeRawConfigAtom` is the single chokepoint; `preserveCompactionFields` + `buildToggleConfigPayload` stop `replaceAll` from wiping `contextWindow`/`autoCompact`. Verified-model cache lives in `localStorage.modelVerify` keyed by API key or baseURL (`helper/verify.ts`). `selectedModel` persisted in localStorage (safe-parsed by `src/utils/selectedModel.ts`).

### 3.3 Providers (`src/atoms/interfaceState.ts`)
16 providers: `openai, openai_compatible, ollama, anthropic, google-genai, mistralai, bedrock, azure_openai, openrouter, lmstudio, groq, grok, nvdia, perplexity, oap, cerebras` (+ `default`). Field schemas per provider (`defaultInterface`): API key (password), Base URL, `skip_tls_verify`, model list fetched live via `fetchModels` → Main `llm:*` handlers; Bedrock needs accessKeyId/secretAccessKey/sessionToken/region + **Custom Model ID** (its list callback always returns `[]`); Azure needs endpoint/deployment/apiVersion. OpenAI-compatible presets: OpenRouter, LM Studio (`apiKey` fixed "lmstudio"), Groq, Grok, NVIDIA, Perplexity, Cerebras. `oap` provider uses the OAP token as key and `https://proxy.oaphub.ai/v1`. `matchOpenaiCompatible(baseURL)` maps known URLs back to a provider label for display. `ignoreFieldsForModel`: `o3-mini` hides `topP`/`temperature` (`src/constants.ts`).

---

## 4. IPC surface

### 4.1 Preload API (`electron/preload/index.ts`) — exposed as `window.ipcRenderer` (generic `on/off/send/invoke` + typed helpers)

| Domain | Channel | Dir | Payload / returns | Purpose | Handler |
|---|---|---|---|---|---|
| **util** | `util:fillPathToConfig` | invoke | config JSON string → string | Rewrites `args` script paths to `~/.dive/scripts/` | `ipc/util.ts:14` |
| | `util:download` | invoke | `{url}` | Save dialog + `electron-dl` download (filename from URL/Content-Disposition) | `:55` |
| | `util:copyimage` | invoke | url / `local-file:///` / Uint8Array | Image → clipboard | `:92` |
| | `util:getModelSettings` / `util:setModelSettings` | invoke | `ModelGroupSetting` | Read/write `model_settings.json` | `:125-135` |
| | `util:refreshConfig` | invoke | — | `POST /api/plugins/oap-platform/config/refresh` on host | `deeplink.ts:32` |
| | `util:getInstallHostDependenciesLog` | invoke | string[] | Host install log buffer | `service.ts:54` |
| | `util:getClientInfo` | invoke | `{version, client_id}` | For updater headers | `:145` |
| | `util:checkCommandExist` | invoke | command → bool | `which` lookup for MCP server commands | `:152` |
| | `util:openFolderDialog` | invoke | title? → path\|null | Native folder picker (Docs index) | `:156` |
| | `util:readLocalFile` | invoke | path → `{data,name,mimeType}` | Re-attach local files on edit | `:167` |
| **system** | `system:openScriptsDir` | invoke | — | Open `~/.dive/scripts` | `ipc/system.ts:14` |
| | `system:getAutoLaunch` / `setAutoLaunch` | invoke | bool | Login item + preferences store + AppImage autostart | `:18-37` |
| | `system:getMinimalToTray` / `setMinimalToTray` | invoke | bool | Preferences store + tray init/destroy | `:39-51` |
| | `system:closeWindow` / `hideWindow` | invoke | — | Window control (Ctrl+W) | `:53-61` |
| **llm** | `llm:openaiModelList(apiKey)`, `llm:openaiCompatibleModelList(apiKey,baseURL)`, `llm:anthropicModelList(apiKey,baseURL)`, `llm:ollamaModelList(baseURL)`, `llm:googleGenaiModelList(apiKey)`, `llm:mistralaiModelList(apiKey)`, `llm:bedrockModelList(ak,sk,token,region)`, `llm:azureOpenaiModelList(key,endpoint,deployment,apiVersion)` | invoke | → `{results:string[], error}` | Live model-list fetching (SDKs: openai, @anthropic-ai/sdk, ollama, @mistralai/mistralai, @aws-sdk/client-bedrock, raw fetch for Gemini; Bedrock prefixes `us./eu./apac.` by region) | `ipc/llm.ts` |
| **menu** | `show-selection-context-menu`, `show-input-context-menu` | invoke | — | Native copy/paste/select-all popups | `ipc/menu.ts` |
| **env** | `env:getPlatform`, `env:port`, `env:getResourcesPath(p)`, `env:isDev` | invoke | platform / host port / resource path / bool | Runtime info | `ipc/env.ts` |
| **oap** | `oap:login(regist)`, `oap:logout`, `oap:getToken`, `oap:searchMCPServer`, `oap:modelDescription`, `oap:applyMCPServer(ids)`, `oap:getMCPServerConfig(ids)`, `oap:getMCPServers`, `oap:getMe`, `oap:getUsage`, `oap:limiterCheck`, `oap:getMCPTags` | invoke | → OAPHub REST (`https://oaphub.ai/api/v1/...`, Bearer token) | OAP account / MCP marketplace | `ipc/oap.ts`, `oap.ts` |
| **events (Main→FE)** | `app-port` | send | port | Host port after bus handshake | `service.ts:128` |
| | `install-host-dependencies-log` | send | string (`"finish"` sentinel) | Host dependency install progress | `service.ts` |
| | `oap:login`, `oap:logout` | send | — | OAPClient events | `index.ts:97-103` |
| | `refresh` | send | — | Deep link `refresh` | `deeplink.ts:95` |
| | `mcp.install` | send | `{name, config(base64)}` | Deep link MCP install | `deeplink.ts:100` |
| | `mcp.elicitation` | send | JSON string | Reserved (core-js listener commented out) | `index.ts:83-90` |
| | `update-can-available`, `download-progress`, `update-downloaded`, `update-error` | send | update payloads | Updater | `update.ts` |
| | `main-process-message` | send | date string | Dev ping | `index.ts:151` |
| **lipc** | `lipc:elicitation(action, content)` | invoke | — | **No-op** (core-js call commented out) | `ipc/lipc.ts` |
| **updater** | `check-update`, `start-download`, `quit-and-install` | invoke (via generic `invoke`) | — | electron-updater | `update.ts:80-121` |
| **path** | `path:search(path)`, `path:fuzzy-search(basePath, query)` | invoke (generic, not typed in preload) | → `{entries:[{name,path,isDir}], error?}` | Chat input `@/` autocomplete (prefix listing, max 20; fuzzy recursive depth 5 via fuzzysort) | `ipc/path.ts` |
| **tia** | `tia:connect` | invoke | → `{success, error?}` | Spawn `TiaMcpServer.exe` (hardcoded `D:\Tools\tia-portal-mcp\TiaMcpServer\bin\Debug\net8.0\TiaMcpServer.exe`, fallback `dotnet run --project D:\Tools\tia-portal-mcp\TiaMcpServer --no-restore`), JSON-RPC `initialize` (protocol `2024-11-05`) + `notifications/initialized` | `ipc/tia.ts:49-144` |
| | `tia:disconnect` | invoke | → `{success}` | Kill child, clear pending | `:146` |
| | `tia:reconnect` | invoke | → `{success, message}` | Kept for back-compat; no-op; **not exposed in preload** | `:157` |
| | `tia:callTool(toolName, args)` | invoke | → `{success, result?, error?}` | `tools/call` over stdio; **timeout 600 s** for tools/call, 30 s otherwise | `:17-41,161` |
| | `tia:status` | invoke | → `{connected}` | Child alive? | `:173` |
| | `tia:scanVersions` | invoke | → `{success, result}` | Calls `get_tia_version` — **unused by FE** | `:177` |
| | `tia:whitelistOpenness` | invoke | → `{success, message/error}` | Windows only: `powershell Start-Process -Verb RunAs D:\Tools\tia-portal-mcp\scripts\whitelist-tia-openness.bat` | `:192-212` |
| | `tia:updateContext(version\|null, projectName\|null, plcDevices[]?, hmiDevices[]?, plcNameMap{}?)` | invoke | → `{success}` | Writes `tia_default_version` + regenerates `custom_rules` | `:219-263` |
| **window** | `open-win` | invoke | url/hash | Dev helper; **unused by FE** | `index.ts:235` |

### 4.2 Python MCP host supervision (`electron/main/service.ts`)
- Exec: packaged → `<resources>/python/python.exe -I -c "import site; site.addsitedir('<mcp-host>'); site.addsitedir('<host_cache>/deps>'); from dive_mcp_host.httpd._main import main; main()"` (macOS: `python3 -I <bin>/dive_httpd`); dev → `uv run dive_httpd` (uv located under `%LOCALAPPDATA%\Python\pythoncore*\Scripts\uv.exe` if present) (`:172-201`).
- Args: `--port 0 --report_status_file <host_cache>/bus --cors * --log_dir <~/Library/Logs|logs>/TIA Agent/host --plugin_config <config>/plugin_config.json` (`:271-283`).
- Env: `DIVE_CONFIG_DIR`, `RESOURCE_DIR`, `DIVE_SKILL_DIR`, `DIVE_USER_AGENT`, packaged `TOOL_NPX_PATH`/`TOOL_UVX_PATH` (`:203-233`).
- Port discovery: `fse.watch` on the bus file; parses `{server:{listen:{ip,port}}}`, emits `app-port`, runs queued callbacks 100 ms later (`:123-146,243-269`).
- **No health check / no restart**: `close` only logs; the renderer polls `/api/ping` itself. stdout/stderr piped into electron-log with `[dived]` prefix when packaged (`:297-318`).
- Host dependency install (`installHostDependencies`, Windows/Linux packaged only): Linux downloads Node 22.22.0 to `~/.dive/bin/nodejs` if missing; `uv export` + `uv pip install --target <host_cache>/deps>` when `uv.lock` MD5 ≠ `hostCache.lockHash`; 10-min timeout; logs streamed to FE (`:333-458`).
- Shutdown: `cleanup()` SIGTERM all spawned children + host, SIGKILL fallback, truncates bus file (`:148-170`).

### 4.3 MCP server configuration
- Schema per server (validated in `CustomEdit.tsx:FieldType`): `enabled` (bool), `command` (string), `args` (string[]), `env` (object), `headers` (object), `url` (string), `verify` (bool, "ignore verification"), `transport` (`stdio|sse|streamable|websocket`; defaults to first option when missing), `initialTimeout` (number, min 10 s), `toolCallTimeout` (number, default 600 s), plus FE-only `exclude_tools: string[]` (sub-tool disable list), `disabled` (set on start error), `extraData.oap {id,name,planTag,description}` (marks an OAP-installed server; the **display name** comes from `extraData.oap.name`). `extraData.hide` is **not referenced anywhere in the frontend** (backend-only if it exists).
- Per-tool enable/disable: `Tools/index.tsx:toggleTool` / `ToolDropDown` POST the full config to `/api/config/mcpserver` with `enabled` flipped; sub-tools are `exclude_tools` diffs (`:724-822, 850-1032`). "Reload" posts with `?force=1`.
- MCP elicitation: FE receives `interactive: elicitation_request` in the chat stream (not via `mcp.elicitation` IPC) → `PopupElicitationRequest` → `POST /api/tools/elicitation/respond`. `lipc:elicitation` (Rust core-js path) is dead.
- OAuth connectors: servers with `transport === "streamable"` are "connectors"; `POST /api/tools/login/oauth {server_name}` streams `auth_url`; deep link `…mcp.oauth.redirect?code=&state=` is forwarded to `/api/tools/login/oauth/callback` by Main (`deeplink.ts:105-108`).

---

## 5. OAPHub / plugins the app ships or configures

| Item | What it does | Source |
|---|---|---|
| `plugin_config.json` → **`oap-platform`** plugin | Loaded by the Python host; exposes `/api/plugins/oap-platform/auth` (receive OAP token), `/config/refresh` (re-pull user's MCP configs) | `constant.ts:92-100`, `deeplink.ts:32-64` |
| `OAPClient` (Main) | Bearer-token REST + **WebSocket** `wss://oaphub.ai/api/v1/socket`; messages `user.settings.mcps.updated`, `user.account.subscription.update`, `user.account.coupon.update` → `refreshConfig()` | `oap.ts:41-209`, `index.ts:105-117` |
| Token flow | Dev: `VITE_OAP_TOKEN` → `setOAPTokenToHost`; prod: browser login → `dive://signin/<token>` deep link (broken for `tia-agent://`, §1.7) → `setOAPTokenToHost` → POST to host + `oapClient.login` | `deeplink.ts:39-75` |
| OAP MCP marketplace | `OAPServerList.tsx`: tag facets, subscription filter ALL/BASE/PRO, sort popular/newest, search (`oap:searchMCPServer`), apply selected → server entries keyed `<name>_<ts>_<rand>` with `extraData.oap`, `Authorization: Bearer <token>` header when `auth_type==="header"`, or `external_endpoint` + `protocol` | `Tools/index.tsx:451-502` |
| OAP model provider | `writeOapConfigAtom`: lists models from `proxy.oaphub.ai/v1` (OpenAI-compatible), auto-marks them verified + tools-capable | `configState.ts:374-455` |
| Usage / limits | `oap:getUsage`, `oap:limiterCheck` (MCP rate limit), BASE vs PRO plan gating, coupon token packs | `oapState.ts`, `Account.tsx` |
| Built-in `__SYSTEM_DIVE_SERVER__` | Rust `dive-mcp` stdio server (tools: `echo`, `fetch`, `read_file`, `write_file`, `list_directory`, `create_directory`, `delete_file`, `remove_allowed_directory`; fs allow-list in `~/.dive/mcp/fs.json`) — only registered if `prebuilt/dive-mcp*` exists (currently empty) | `constant.ts:54-80`, `packages/dive-mcp/src/service/*.rs` |
| `core-js` (napi) | `listenIpcElicitationRequest` / `responseElicitation` — stubbed, unused | `packages/core-js/index.d.ts`, `wrapper.js` |
| `MCP_SETUP.md` examples | fetch (`uvx mcp-server-fetch --ignore-robots-txt`), filesystem, youtubedl, SearXNG via streamable `proxy.oaphub.ai`, generic SSE | `MCP_SETUP.md` |
| `file-uploader-mcp`, Search/Fetch MCP | **Not referenced** anywhere in `src/`, `electron/`, `scripts/`, or config defaults — they exist only as OAP marketplace entries / docs. | grep-verified |

---

## 6. i18n

- Framework: `i18next` + `react-i18next` + `i18next-browser-languagedetector`, `fallbackLng: "en"`, `escapeValue:false`, all locales bundled (no lazy loading) — `src/i18n.ts`.
- 22 locales in `src/locales/<code>/translation.json`: `de, en, es, fi, fil, fr, id, it, ja, ko, lo, no, pl, pt, ru, sv, th, tr, uk, vi, zh-CN, zh-TW`.
- Leaf key counts: **en 622**; zh-CN/zh-TW/ja/ko/es 523; vi 503; fi/fil/id/lo/no/pl/sv 507; de/fr/it/pt/ru/th/tr 505. The ~100–117 keys only in `en` are the TIA-era additions: `chat.guide-btn.*`, `chat.codeReview-btn.*`, `chat.codeLanguage.*`, `chat.instructions-btn.*`, `setting.tabs.Docs`, `docs.*` (all), `compare.*`, `download.*` (many rendered via `t("key", "fallback")`), `chat.commands.*`, `chat.tokens.contextUsage`, `system.tiaOpenness*`, `system.deleteAllSessions*`. Non-en users see English fallbacks for these.
- Language choice: System tab select (`"default"` → `navigator.language`); detector also consults localStorage/navigator; `document.documentElement.lang` synced in `App.tsx`.
- `scripts/checkI18n.js` (`npm run check-i18n`): diffs the union of leaf keys across all locale files, prints missing/extra per language, exits 1 on any mismatch. It currently **fails** (en-only keys).
- Hardcoded English (not i18n'd): all TIA UI strings in `TiaPanel`, `TiaProjectBar`, `TiaProjectSelect`, `DeviceScopeList`, `ActiveToolsPanel`, `Login.tsx` title "Start Your TIA Agent", ToolDropDown/OAPServerList labels.

---

## 7. Ported analysis logic living in TypeScript

| File | Logic | Notes |
|---|---|---|
| `src/utils/siemensDiff.ts` (277) | `langFor` (STL/FBD/LAD/GRAPH → stl; SCL/ST/DB/UDT → scl), `tokenizeSiemensLine` (STL mnemonic regex, operand/number/timers `T#/S5T#`, SCL keyword set, `//` comments), `buildSideBySide` (uses `diffLines`/`diffWordsWithSpace`), `singleSideRows`, `collapseIdenticalRuns`, `renderLineTokens` (changed-token highlighting) | Compare screen only — exclude with Compare |
| `src/utils/compareResult.ts` | `normalizeSource` (CRLF→LF, trailing-space trim, drop trailing blanks — must match C#), `parseCompareResult` (shape validation, error-section normalization) | Compare screen only |
| `src/utils/contextUsage.ts` | `computeContextUsage(used, window, threshold=0.8)` → ratio/percent/barWidth/overThreshold | Token popup; mirrors backend `COMPACTION_THRESHOLD` |
| `src/utils/tiaDevices.ts` | `compareNatural` (natural sort), `plcDeviceOptions` (device↔software pairing with legacy fallback), `deviceOptionsFor` (PLC / HMI via `HMI|MTP|MP_\d|Panel|TP\d` / Other classification), `groupDeviceOptions`, `splitDeviceScope`, `plcNameMapFor` | Shared by TiaProjectSelect, TiaProjectBar, Download |
| `src/utils/downloadPanel.ts` | `buildDownloadArgs`, `applyResult`, `collectRouteInterfaces`, `buildPlcOptions`/`comparePlcLabels` (secondary-PLC regex), `countByStatus`, PG/PC interface persistence | Download screen |
| `src/components/TiaPanel/actions.ts` | Action registry + chat-message composer for launcher chips | TIA panel |
| `electron/main/ipc/tiaCustomRules.ts` | `buildCustomRules` template renderer (version/project/device scope) | Main |
| `src/utils/markdown.ts` | `extractCodeLanguage`, `splitThinkSegments` (`<think>` parser) | Chat |
| `src/utils/{json,selectedModel,messageHistory,mcpConfig,mcpInstall,docsSearch}.ts` | Safe parse / param builders | hardening helpers |

**Not in TS:** there is no XML→STL/SCL source reconstructor, no call-graph/SCC/cycle detection, no tag cross-reference parser in TypeScript — all of that lives in the C# worker (`BlockSourceReconstructor`, `Tarjan SCC` in Python `query_plc_blocks`). The TS side only renders Mermaid the backend emits and composes prompts for the AI.

Tests (`vitest`, node env, `test/**`): 16 files incl. `siemensDiff`, `compareResult`, `downloadPanel`, `tiaDevices`, `contextUsage`, `json`, `markdown`, `mcpConfig`, `mcpInstall`, `docsSearch`, `messageHistory`, `selectedModel`, `configPayload`, `TiaPanel/actions`, `TiaProjectBar/scope`, `electron/tiaCustomRules`.

---

## 8. Docs & skills

### 8.1 `docs/TIA_OPENNESS_FIXES.md` (615 lines, 52 numbered sections + 45-row learnings table) — concise gotchas
| § | Topic | Key gotcha |
|---|---|---|
| 1 | Export fallback chain | `ExportAsDocuments` throws on readable blocks; fall back to `Export(FileInfo, ExportOptions.WithDefaults)` (skipped-protected 90→2) |
| 2 | STL read/write classification | Openness XML is tokenized; the instruction `<StlToken>` sits above the operand — derive read/write from it (`=`/`T`/`S`/`R` = write) |
| 3 | `tag_usage` absolute addresses | STL uses absolute addresses incl. **German** mnemonics `E 301.0`; search `%I`, `I`, `E` variants |
| 4 | `knowhow_unlock` | `PlcBlockProtectionProvider.Unprotect(SecureString)`; password cache `%AppData%/tia-mcp/knowhow.json`; V21-only |
| 5 | Skills escalate to `read_cross_references` | compiled cross-reference pierces know-how protection; source grep does not |
| 6 | Code-index cache | only useful with a persistent worker |
| 7 | TIA "Business access" whitelist | HKLM `...\Openness\<VER>\Whitelist\<EXE>\<Entry>\{Path,DateModified,FileHash=SHA-256 base64}`; keyed by exe filename+hash; pre-seed via PowerShell (launched by Settings → "Approve Always"); **re-run after every rebuild** |
| 8 | Persistent worker | one long-lived worker process, SemaphoreSlim serialization, respawn on death/version change |
| 9 | STL source reconstruction | port of the Python XML→STL parser; SCL/FBD/DB pass through |
| 10 | Local-var quoting | globals `"Name"`, locals `#name`; 37 xunit tests; `build-and-approve.ps1` |
| 11 | Comment false positives | skip `//` lines in `tag_usage`, keep in `search_code`; `StlAccessClassifier` extracted |
| 12 | Worker client review | version→worker routing (16→V16, 17–20→Legacy, 21+→standard) unit-tested; V17/19/20 unverified on real TIA |
| 13 | (Py) compactor IndexError | recent-window walk must keep ≥1 message |
| 14 | `worker_status` tool | reports persistent worker alive/version |
| 15 | (FE) `useRef` missing | Vite doesn't type-check; run `tsc --noEmit` |
| 16 | (FE) unguarded `JSON.parse` in render | `safeJsonParse`/`safeJsonParseArray`; first vitest wired |
| 17 | SCL reconstruction | reuses STL `AppendOperand`; SCL-only scopes skipped gracefully |
| 18 | (Py) ruff F-rules | lint new modules |
| 19 | (FE) `computeContextUsage` extracted | 80 % threshold mirror |
| 20 | (Py) chunker overlap no-op | split on `(?<=[.!?])\s+`; word-level fallback makes `chunk_size` a ceiling |
| 21 | (Py) `max_distance` relevance filter | `search_docs` + API |
| 22 | (Py) `source_filter` after KNN LIMIT | push filter inside KNN via `rowid IN (…)` |
| 23 | (Py) content-hash re-index | `content_hash` column; skip only when name+hash match |
| 24 | (Py) short embedding responses | assert count; never `zip` silently |
| 25 | (Py) `CachedEmbedder` | in-memory + persistent sqlite cache keyed `(sha256(text), model)` |
| 26 | (Py) same-dim model switch | track `indexing_model`, invalidate on model change |
| 27 | (Py) search surface exposed | `source_filter` + `max_distance` in HTTP + tool |
| 28 | (FE) `selectedModel` localStorage parse | `parseStoredSelectedModel` |
| 29 | (FE) message history dedup | `messageHistory.ts` |
| 30 | (FE) `JSON.parse("")` in ToolDropDown | `resolveMcpConfig` |
| 31 | (Py) persistent embedding cache | sqlite table, `json_each` SQL |
| 32 | (Py) orphan ToolMessage compaction | never start `recent` with a ToolMessage |
| 33 | (Py) `list_indexed_docs` tool | discover sources |
| 34 | (FE) elicitation payload logged | removed; `parseMcpInstallConfig` |
| 35 | (Py) compaction summary keeps all tools | deduped by name, not capped at 5 |
| 36–39 | (Py) skill install/uninstall/list tools | call `skill_manager.refresh()`; register in `get_local_tools()`; `dive_list_skills` |
| 40 | (Py) file tools never raise; `dive_create_skill` | catch `(OSError, UnicodeError, LookupError)`; cap whole `dive_skill` output |
| 41 | (Py) bash risk detector | flag-tokeniser for `rm -r -f`; escalate `dd of=/dev`, `mkfs`, `shutdown`, fork bombs |
| 42 | `query_plc_blocks` + `dive_search_skills`; Docs `max_distance` wired | cache reader must ship with the extract tool |
| 43 | `query_hmi_screens`, `read_file` line range; Docs `source_filter` | renderer must match producer shape |
| 44 | HMITags auto-discovery; `dead_code`; `dive_skill_info` | documented defaults must actually run |
| 45 | `fetch` JSON truncation; PLC `search`; `write_file` append | one `_truncate_response` helper |
| 46 | HMI `orphans`; `list_dir`; Docs embedding-model switch wired | `InstallerToolLog.tool` is a `Literal` — extend it |
| 47 | `path` call-path BFS; `list_extraction_cache` | header text trips `index()` order assertions |
| 48 | `trace_tag`; `search_files` | per-side "not found" |
| 49 | `coverage_gap`; `file_tree` | `depth+1 < max_depth` off-by-one |
| 50 | PLC call graph Mermaid; `edit_file`; **FE inline Mermaid** | short ```mermaid blocks must render inline (`Message.tsx` routes before length check) |
| 51 | HMI navigation Mermaid; `search_files` context lines | — |
| 52 | Call-cycle detection (Tarjan SCC); `find_files` | explicit work-stack to avoid recursion limits |

### 8.2 `docs/superpowers/specs` and `plans`
| File | One-liner |
|---|---|
| `specs/2026-06-15-tia-panel-command-launcher-design.md` (190) | Turn the read-only TIA Panel into a launcher: hover chips on block/tag/screen leaves compose + auto-send a chat message; no new backend endpoints; zero-regression constraints. |
| `specs/2026-07-23-plc-block-compare-design.md` (156) | Dedicated Compare overlay diffing PLC blocks between two open TIA projects; C# `compare_plc_blocks` tool does extraction + diff in the persistent worker; FE renders roster + drill-in diff via `tiaCallTool`. |
| `plans/2026-06-15-tia-panel-command-launcher.md` (695) | Task-by-task TDD plan: pure `actions.ts` composer, `pendingChatMessageAtom`, guarded flush effect in `Chat/index.tsx`, hover chips in `TiaPanel`. |
| `plans/2026-07-23-plc-block-compare.md` (815) | Two-repo plan (C# Tasks 1–5, FE Tasks 6–10): `compareResult.ts`, `Compare.tsx`, `_Compare.scss`, sidebar button, i18n, raise `tools/call` timeout. |

Other `docs/` assets: `0.8.0_DiveGIF.gif`, `DiveAI.gif`, `Dive_Screenshot_0.7.4.jpg`, `ToolsManager.png` (Dive marketing/images).

### 8.3 `.claude/skills/*`
| Skill | Purpose / key instructions |
|---|---|
| `tia-architecture` (135) | Onboarding reference: data flow (React → HTTP/SSE → FastAPI host → MCP → TIA worker), integration points (config camelCase vs backend snake_case, chat SSE, guide mode path `utils.py:789-791`, RAG pipeline + `docs` router has **no prefix**, skills engine via `SKILL.md` frontmatter, the **4-file IPC pattern** — `ipc/*.ts` handler, `preload`, `vite-env.d.ts`, `src/ipc/*.ts` wrapper; components never call `window.ipcRenderer` directly — exception: TIA UI does), i18n, env paths table. |
| `tia-orchestrator` (122) | Coordinates `frontend-dev`/`backend-dev`/`qa` agents for any tia-agent task; sub-agent execution mode; QA boundary checks. |
| `ponytail` (120) + `ponytail-lite/ultra` | Minimal-code discipline (YAGNI → stdlib → native → one line). |
| `ponytail-review`, `ponytail-audit`, `ponytail-debt`, `ponytail-gain`, `ponytail-help` | Over-engineering review/audit/ledger/scoreboard/help — generic tooling, not TIA-specific. |

### 8.4 `.claude/agents/*`
| Agent | Role |
|---|---|
| `backend-dev` (opus) | Python/FastAPI host dev: routers, Pydantic models, skills engine, prompts, LangChain agent, migrations, MCP config; source layout map. |
| `frontend-dev` (opus) | React/Electron FE dev: components, Jotai atoms, SCSS, i18n, Electron main/preload, Vite. |
| `qa` (opus) | Boundary verification: FE atoms ↔ backend models, config round-trip, skill frontmatter, i18n completeness, no `console.log` of sensitive data, RAG contract, 4-file IPC completeness; use `mcp-host/.venv` Python. |

Also `.claude/loop/*` and `.claude/scheduled_tasks.json` (automation loop state, not product features).

---

## 9. Build / dev workflow

| Command | What |
|---|---|
| `npm run dev` | `vite --config vite.config.electron.ts` (Vite + vite-plugin-electron/simple; main → `dist-electron/main`, preload → `dist-electron/preload/index.mjs`, dev server `127.0.0.1:7777`, DevTools auto-open; `rmSync dist-electron` first) |
| `npm run dev:full` | `uv sync --frozen` in `mcp-host` then dev |
| `npm run build:electron` | `tsc -b` + `download-host-deps` + `vite build --config vite.config.electron.ts` |
| `npm run package:windows` | download node/uv/python → build → `electron-builder --win nsis --x64 --publish=never` |
| `npm run package:darwin[-dmg:arm64|x64]`, `package:linux[-tar|-appImage]` | analogous |
| `postinstall` | `patch-package` + `electron-builder install-app-deps` |
| `npm test` / `check` / `lint` / `check-i18n` | vitest / `tsc -b` / eslint / locale key diff |
| `build:core-js`, `build:pkgs` | napi build of `packages/core-js` (workspace) |

Build details: `vite.config.electron.ts` aliases every `@codemirror/*` and `@uiw/react-codemirror` to single ESM dist files (duplicate-instance fix), jotai babel plugins, `define process.env.MCP_HOST_COMMIT_HASH` from `git -C mcp-host rev-parse HEAD`, externals = all `dependencies`. `tsconfig.app.json` includes `src, electron, services, types, shared` (ES2020, strict). `vitest.config.ts` tests `test/**` (node env).

**Patches (`patches/`, applied by patch-package):**
- `@codemirror+state+6.5.2.patch` — replaces the "Unrecognized extension value … multiple instances of @codemirror/state" throw with a silent skip (belt-and-braces for the alias dedupe).
- `JSV+4.0.2.patch` — removes the empty `"dependencies": []` line from `JSV/package.json` (electron-builder `install-app-deps` / npm parse issue).

CI: `.github/workflows/build.yml` (PRs to main: `npm ci` on 3 OSes), `release.yml` (tags `v*`: matrix windows/darwin/linux → `npm run package:*` → GitHub release → `scripts/publish-to-oap.sh electron` uploads to S3 bucket `oap-releases` with rewritten `blob.oaphub.ai` URLs; plus a `release-tauri` job). Docker: `docker/win-build/Dockerfile` (cross-build Windows), `docker/linux-tauri-build/` (Tauri legacy). `.env.example`: `APPLETEAMID`, `APPLEID`, `APPLEIDPASS`, `VITE_OAP_TOKEN`.

---

## 10. Open questions / risks noticed

1. **Hardcoded absolute paths** to the sibling C# repo in `electron/main/ipc/tia.ts:57,63,197` (`D:\Tools\tia-portal-mcp\...`) — unusable on any other machine; no config for the worker path.
2. **OAP login deep link broken** by the rebrand: handler matches `dive://signin/` only (`deeplink.ts:13`) while the registered scheme is `tia-agent`. Signup button calls the login URL (`Login.tsx:70-78`, `Account.tsx:62-77`).
3. **Updater feeds point at Dive**: primary `oaphub.ai/api/v1/version`, fallback GitHub `OpenAgentPlatform/Dive` — a TIA Agent install could auto-update into a Dive build. `notarizer.js` still uses `appBundleId: ai.oaphub.dive`.
4. **Dual TIA connection path**: the Electron main process spawns the C# TIA MCP server itself (stdio JSON-RPC, 10-min timeout, no restart/health check), while the README says the Python host launches it via `mcp_config.json`. The chat agent and the TIA UI can therefore hit **two separate Openness instances** of the same project.
5. `tia:callTool` 600 s timeout + no cancellation; `tia:connect` is idempotent but `tia:disconnect` leaves the renderer's `tiaConnectionStatusAtom` untouched.
6. **Dead code to prune**: `CustomInstructions.tsx` (unused), `ActiveToolsPanel` (never rendered), `tiaScanVersions`/`tiaInstalledVersionsAtom`/`tiaSelectedVersionAtom`, `tia:reconnect` handler, `lipc:elicitation` no-op, `mcp.elicitation` IPC send path, `open-win`, `getHotkeyMap` type in `vite-env.d.ts` (no preload impl), `download-python.ts`, `scripts/docker/build-linux-tauri.sh`, all Tauri branches.
7. **Two similar files**: `customrules` (user rules via API) and `custom_rules` (auto-generated TIA context, overwritten on every project switch) — easy to confuse; `tia:updateContext` overwrites any manual edit of `custom_rules`.
8. **Window icon path** `favicon.ico` doesn't exist (`index.ts:123`).
9. Linux branding leftovers: desktop MimeType `x-scheme-handler/dive`, AppImage `.desktop` `Name=Dive`, `dive-ai.desktop`.
10. **Config dir divergence**: dev uses `<repo>/.config`, packaged uses `~/.dive/config`; `constant.ts:35` vs `service.ts:31`/`tia.ts:10` compute it differently (`process.cwd()` vs `__dirname`), documented as a past bug.
11. `i18n` check fails (~117 en-only keys); large parts of the TIA UI are hardcoded English.
12. `model_config.json` is replaced wholesale on every toggle (`/replaceAll`); `configPayload.ts` guards `contextWindow`/`autoCompact` but any new backend field must be added to `RawModelConfig` or it will be wiped.
13. `electron-store` defaults `minimalToTray: true` — closing the window hides it; users may think the app did not close.
14. `electron-builder` mac `extendInfo` strings mention Jitsi plugins; `MCP_SETUP.md`, `BUILD.md`, `README` still describe Dive in places.
15. `release.yml` still runs a Tauri release job and `publish-to-oap.sh` only uploads files starting with `dive*`/`Dive*` — the `TIA Agent-electron-…` artifacts would be skipped.
16. `GroupCreator` hides the `oap` provider unless `window.isDev`; `bedrock` model list callback always returns `[]` (custom ID required).
17. `deeplink.ts` `refresh` matches any URL containing "refresh" and `mcp.install` any containing "mcp.install" — loose matching could misclassify.
18. Elicitation from the **Rust** `dive-mcp` server (`__SYSTEM_DIVE_SERVER__`) would use `core.listenIpcElicitationRequest`, which is commented out; only Python-host elicitation works.
