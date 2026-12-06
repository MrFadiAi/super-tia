# Inventory: `D:\Tools\tia-agent\mcp-host` (Python MCP host, "dive-mcp-host" fork)

Purpose: implementation-level inventory of the Python agent brain behind the old Electron app, so every capability can be re-implemented natively in TypeScript inside Super TIA. All paths are under `D:\Tools\tia-agent\mcp-host\` unless noted. Line numbers refer to the files as of 2026-12-03 (submodule commit `3d59e57`).

Companion artifacts (verbatim copies, byte-for-byte verified):
- `D:\Tools\SUPER TIA\docs\supertia\inventory\skills\<name>\SKILL.md` (9 skills)
- `D:\Tools\SUPER TIA\docs\supertia\inventory\custom_rules\custom_rules` and `...\customrules` (the user's PLC coding rules)

---

## 0. Provenance (what is upstream vs. user-customised)

- `mcp-host` is a git **submodule** of `D:\Tools\tia-agent` (`.gitmodules`: `https://github.com/MrFadiAi/dive-mcp-host.git`, branch `main`), itself a fork of OpenAgentPlatform/dive-mcp-host.
- Upstream history ends at `406c90a Merge pull request #5 ... mcp-capabilities-and-prompts`. The 18 commits above it are the TIA customisation layer (newest first): `3d59e57` STL mnemonic rule, `26ad6ec` reads self-heal, `0cec3d3` binary-tolerant file tools + bash stdin hardening, `294a69e` plcName-scoped searches, `59992f1` verbatim-code rule, `d9352f7` guide-mode grounding, `527cee6` compaction crash fix, `3e15ce1` auto-compaction/custom-rules staleness, `2534d77` GLM-5.2 parity + thinking streaming, `55ca6c1` TIA query/trace/coverage tools, `a02be8c` harden system prompt, `021e40a` cache-query tools + list_dir + skill CRUD, `2f264b4` compactor + extraction tools, `1328336` RAG + 5 skills + docs API, `bcd1fd7` /api/ping, `75cc28b` 3 more skills, `ede0fe4` custom-rules enforcement + per-chat instructions.
- Everything in sections 3 (extraction/query/trace tools, compaction, RAG), 5 (TIA prompt sections) is TIA-fork work; sections 1/2/6/10/11 are mostly upstream Dive.

---

## 1. Package layout, dependencies, entry points, launch

### 1.1 Module tree (`dive_mcp_host/`)

| Module | Purpose |
|---|---|
| `env.py` | Env-derived paths: `RESOURCE_DIR` (env `RESOURCE_DIR`, default cwd), `DIVE_CONFIG_DIR` (env, default cwd), `DIVE_SKILL_DIR` (env `DIVE_SKILL_DIR`, default `cwd/skills`). |
| `log.py` | Defines `TRACE = 5` log level. |
| `cli/` | `dive_cli` entry: `cli.py` (argparse + interactive loop + `--index-docs`, `--reindex`, `--list-docs`, `-c CHAT_ID`, `-p PROMPT_FILE`), `cli_types.py`, `migrate.py` (alembic wrapper), `README.md`. |
| `extraction/` | TIA offline parsers + query/trace formatters (section 4). |
| `host/` | Core SDK (no HTTP): `host.py` (DiveMcpHost), `chat.py` (Chat context + LangGraph astream), `prompt.py` (default prompt + tools-in-prompt template), `errors.py`, `custom_events.py` (ToolCallProgress / ToolAuthenticationRequired / ToolElicitationRequest), `conf/` (HostConfig, ServerConfig, LLM configs), `agents/` (chat_agent, agent_factory, conversation_compactor, message_order, file_in_additional_kwargs, tools_in_prompt), `helpers/` (ContextProtocol, checkpointer, filter, today_datetime), `store/base.py` (FileType, StoreProtocol), `tools/` (ToolManager, McpServer, McpTool, OAuth, ElicitationManager, LogManager, ToolManagerPlugin, `hack/` = patched MCP SDK client transports, `echo.py`/`misc.py` = test tools). |
| `httpd/` | FastAPI wrapper: `_main.py` (entry), `app.py` (router mounting), `server.py` (DiveHostAPI), `abort_controller.py`, `chat_logger.py` (markdown chat logs), `rate_limiter.py` (**empty stub**, docstring only), `dependencies.py`, `conf/` (arguments, command_alias, httpd_service, mcp_servers, misc, models, prompt, system_prompt), `database/` (models, orm_models, migrate, msg_store/{abstract,base,sqlite,postgresql}, oauth_store, migrations/versions), `middlewares/` (general: error_handler + DiveUser default state; kwargs; plugins), `routers/` (chat, config, docs, model_verify, models, openai, plugins, skills, tools, utils), `store/` (cache=LocalFileCache, local=LocalStore, manager=StoreManager). |
| `internal_tools/` | Built-in non-MCP tools: `config.py` (host.json `agent.installer.dry_run`), `events.py` (InstallerToolLog stream event), `prompt.py` (installer system prompt, 709 lines), `runtime.py` (`set/get_httpd_base_url`), `tools/` (bash, confirmation, coverage_gap, doc_search, edit_file, export=get_local_tools, extract_hmi, extract_plc, fetch, file_ops, file_tree, find_files, list_dir, list_extraction_cache, mcp_server, patterns, query_hmi, query_plc, search_files, trace_tag, common). |
| `models/` | `load_model()` factory (`init_chat_model`), `fake.py` (fake model for tests), `helpers.py` (`clean_model_kwargs`). |
| `oap_plugin/` | OpenAgentPlatform integration: `__init__.py` (plugin + static callbacks), `config_mcp_servers.py` (injects "Search MCP" + "File Uploader", `{{AccessToken}}` substitution), `http_handlers.py` (`POST/DELETE /api/plugins/auth`), `store.py` (OAPStore uploads to `storage.oaphub.ai`), `models.py`. |
| `plugins/` | `registry.py` (PluginManager, PluginDef, HookInfo), `error.py`. |
| `rag/` | `__init__.py` (retriever singleton + init), `chunker.py`, `embedder.py`, `indexer.py`, `retriever.py`, `vector_store.py`. |
| `scheduler/` | Empty package (`__init__.py` only). |
| `skills/` | `manager.py` (SkillManager + 4 StructuredTools), `models.py` (SkillMeta/Skill), `tools.py` (3 skill CRUD @tools). |

### 1.2 `pyproject.toml` dependencies (declared → locked in `uv.lock`)

Project: `dive-mcp-host`, `requires-python >=3.12`, build hatchling + uv-dynamic-versioning. Scripts: `dive_httpd = dive_mcp_host.httpd._main:main`, `dive_cli = dive_mcp_host.cli:main`.

Runtime deps (declared → locked): fastapi>=0.116.1 → **0.133.0**; dive-mcp-sdk>=1.0.3 → 1.0.3; anyio>=4.10 → 4.12.1; pydantic>=2.11.7 → 2.12.5; pywin32>=310 (win32) → 311; sqlite-vec>=0.1.6 → 0.1.6; psycopg[binary]>=3.2.9 → 3.3.3; alembic>=1.15.2,<1.16 → 1.15.2; sqlalchemy[asyncio]>=2.0.42 → 2.0.47; psycopg2-binary>=2.9.10 → 2.9.11; asyncpg>=0.30 → 0.31.0; aiosqlite<0.22 → 0.21.0; python-multipart>=0.0.20; websockets>=15.0.1 → 15.0.1; python-dotenv>=1.0.1; httpx[brotli,http2,socks,zstd]>=0.28.1 → 0.28.1; python-frontmatter>=1.1.0 → 1.1.0; pillow>=12.1.1 → 12.1.1.
LangChain/LangGraph: langchain>=1.2.1 → **1.2.10**; langchain-core>=1.2.15 → **1.2.15**; langchain-anthropic>=1.2.0 → **1.3.4** (anthropic 0.84.0); langchain-aws>=1.1.0 → 1.3.0 (boto3 1.42.56); langchain-deepseek>=1.0.1 → 1.0.1; langchain-mistralai>=1.1.0 → 1.1.1; langchain-ollama>=1.0.0 → 1.0.1 (ollama 0.6.1); langchain-openai>=1.1.1 → 1.1.10 (openai 2.24.0); langchain-google-genai>=4.1.2 → 4.2.1 (google-genai 1.64.0); langgraph-prebuilt>=1.0.5 → **1.0.8**; langgraph-checkpoint-sqlite>=3.0.1 → 3.0.3; langgraph-checkpoint-postgres>=3.0.2 → 3.0.4 (langgraph 1.0.9, langgraph-checkpoint 4.0.0).
Optional extras: `rag` = pymupdf>=1.25 (→1.27.2.3), sentence-transformers>=3.0 (→**5.5.1**; torch 2.12.0, transformers 5.10.2, huggingface-hub 1.16.1, tokenizers 0.22.2, numpy 2.4.2); `extraction` = openpyxl>=3.1 (→3.1.5); `dev` = pytest*, ruff, uvicorn (0.41.0), pproxy, pymupdf.
**Undeclared but imported**: `tiktoken` (0.12.0, transitive via langchain-openai) in `rag/chunker.py`.

### 1.3 Entry point `httpd/_main.py` (`dive_httpd`)

CLI args (`httpd/conf/arguments.py`, argparse built from the pydantic model; underscores→dashes, aliases used): `--config` (dive_httpd.json), `--model_config`, `--mcp_config`, `--plugin_config`, `--custom_rules` (prompt/custom-rules file), `--command_alias_config`, `--listen` (default `127.0.0.1`), `--port` (None → scan 61990..62989 for first free port; `0` handled via same scan), `--auto_reload` (bool, default False; **unused**), `--working_dir`, `--report_status_file`, `--report_status_fd`, `--auto_generate_configs` (default True; **unused**), `--cors_origin` (Electron passes `--cors *`, accepted by argparse abbreviation), `--log_dir`, `--log_level`, `--oauth_resource_file`. Default paths resolved against `working_dir` or `DIVE_CONFIG_DIR`: `dive_httpd.json`, `model_config.json`, `mcp_config.json`, `command_alias.json`, `plugin_config.json`, `logs/`.

Flow: `ServiceManager(config).initialize()` → reads `DIVE_SERVICE_CONFIG_CONTENT` env or the json file → `dictConfig(logging)` → `overwrite_paths(ConfigLocation(...), resource_dir, log_dir)` → optional rotating file handler `dive_httpd.log` (1 MB × 5) → `create_app()` → bind probe socket (IPv6 if listen contains `:`) → `uvicorn.run`. Status reporting (`server.py:339`): writes `ReportStatus{timestamp, server{listen{ip,port}}, status{state: UP|FAILED, last_error}}` JSON to `--report_status_file` (or fd, `\r\n`-terminated). **This is how Electron learns the port.**

### 1.4 How Electron launches it (`D:\Tools\tia-agent\electron\main\service.ts`, `constant.ts`)

- Dev: `uv run dive_httpd --port 0 --report_status_file <~/.dive/host_cache/bus> --cors * --log_dir <~/.dive/log/host> --plugin_config <configDir>/plugin_config.json`, cwd `mcp-host/`.
- Packaged (Windows): `<resources>/python/python.exe -I -c "import site; site.addsitedir('<resources>/mcp-host'); site.addsitedir('~/.dive/host_cache/deps'); from dive_mcp_host.httpd._main import main; main()"` with the same args. Deps installed once via `uv export -o requirements.txt` + `uv pip install -r ... --target ~/.dive/host_cache/deps` keyed on md5 of `uv.lock`.
- Env: `DIVE_CONFIG_DIR=<~/.dive/config>` (dev: `<repo>/.config`), `RESOURCE_DIR=<~/.dive/host_cache>`, `DIVE_SKILL_DIR=<~/.dive/skills>`, `DIVE_USER_AGENT="Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36 Dive/<version> (+https://github.com/OpenAgentPlatform/Dive)"`, `TOOL_NPX_PATH=<resources>/node/npx.cmd`, `TOOL_UVX_PATH=<resources>/uv/uvx.exe`.
- Electron watches the `bus` file; on change parses the `ReportStatus` JSON and emits `app-port` to the renderer, then fires service-up callbacks after 100 ms.
- Electron `initApp()` creates defaults if missing: `mcp_config.json` (`{"mcpServers":{}}`; also injects `__SYSTEM_DIVE_SERVER__` → `prebuilt/dive-mcp.exe` if present), **`customrules`** (empty; legacy name, see §12), `model_config.json` (`{"activeProvider":"none","configs":{},"enableTools":true}`), `dive_httpd.json` (sqlite at `<configDir>/db.sqlite`, pool 5/60/10, migrate true; checkpointer same file), `plugin_config.json` (oap-platform), `command_alias.json` (`{"npx": "<resources>/node/npx.cmd","npm": "<resources>/node/npm.cmd"}` on packaged Windows).

### 1.5 Config files present in the repo (secrets redacted)

- `dive_httpd.json`: db `sqlite:///db.sqlite` + `sqlite+aiosqlite:///db.sqlite`, pool_size 5, pool_recycle 60, max_overflow 10, migrate true; checkpointer `sqlite:///db.sqlite`; cors_origin `http://localhost:5173`.
- `model_config.json` (sample): `activeProvider: ollama`; configs `openai` (gpt-4o-mini, temperature 0.5, top_p 0.5), `ollama` (qwen2.5:14b, baseURL `http://localhost:11434`, temperature 0.7); `enable_tools: true`; `embedConfig: {provider: "local", model: "Qwen/Qwen3-Embedding-4B", embedDims: 2560}`.
- `mcp_config.json` (sample): `fetch` (stdio `uvx mcp-server-fetch@latest`), `Search MCP` (streamable `https://proxy.oaphub.ai/v1/mcp/246152813338427392?access=guest`, `extraData.hide`), `File Uploader` (stdio `npx @oaphub/file-uploader-mcp`, `extraData.hide`).
- `oap_config.json`: `{"auth_key": null, "store_url": "https://storage.oaphub.ai", "oap_root_url": "https://oaphub.ai", "verify_ssl": false}`.
- `command_alias.json`: `{"uvx": "uvx"}`. `plugin_config.json`: `[{"name":"oap-platform","module":"dive_mcp_host.oap_plugin","config":{},"ctx_manager":"dive_mcp_host.oap_plugin.OAPPlugin","static_callbacks":"dive_mcp_host.oap_plugin.get_static_callbacks"}]`.
- Runtime user config dir in this checkout: `D:\Tools\tia-agent\.config\` holds `custom_rules` (3041 B, the active rules), `customrules` (1847 B, legacy), `db.sqlite`, `chat_logs/*.md`, `logs/dive_httpd.log`, `logs/mcp_logs/{tia-portal.log, Search MCP.log, Fetch_MCP.log, File Uploader.log}`, `rag_sources/*.md` (≈38 SIOS-style FAQ markdown files, e.g. `65707841035.md`, `a01000000.md`).

### 1.6 Alembic / migrations (`httpd/database/migrate.py`, `alembic.ini` → `httpd/database/migrations/`)

`db_migration(uri)` runs `alembic upgrade head` synchronously at startup when `db.migrate` is true. Versions (chronological): `202503141736_init` (users, chats, messages, resource_usage), `202503141753_adjust_columns`, `202504151429_add_tool_calls`, `202508191458_edit_and_star_chat` (starred_at, delete_messages_after/lock), `202509041603_add_oauth` (oauth_credentials), `20251118155213_add_user_token_and_performance_metrics` (resource_usage: user_token, custom/system_prompt_token, ttft, tps, run_time), `20251209120000_add_prompt_token_fields`, `202601061651_add_oauth_metadata`, `202601071156_add_token_expiry_time`, `202602021132_full_text_search` (FTS on messages.title/content — SQLite FTS5 + Postgres trigger equivalents).

### 1.7 Plugin system (`plugins/registry.py`)

`PluginDef{name, module, config, ctx_manager (dotted path to an async-context-manager class), static_callbacks (dotted path to `() -> dict[name, (callback, hook_name)])`}` loaded from `plugin_config.json`. `PluginManager` is itself an async context manager that enters each `ctx_manager` and collects `callbacks()`. Hook names (string keys): `httpd.config.mcp_servers.current_config` (transform Config on read; OAP replaces `{{AccessToken}}`), `httpd.config.mcp_servers.update_all_configs` (transform on write; OAP passes through), `dive_mcp_host.httpd.store` (register extra StoreProtocol for uploads), `host.tools.tool_manager.get_tools` (register extra LangChain tools), `httpd.routers` (extra APIRouter; OAP: `/api/plugins/auth` POST/DELETE), `httpd.middlewares` (PluginMiddlewaresManager), `MCPServerManager` hooks (`register_hook`). OAP also registers `builtin_mcp` to inject the two hidden servers.

---

## 2. HTTP API surface (`httpd/app.py`)

Routers mounted: `/v1/openai` (openai), `/api/chat` (chat), `/api/tools` (tools), `/api/config` (config), `/api/skills` (skills), `/api/docs` (docs), `/model_verify` (model_verify), `/api/plugins` (plugin router), `GET /api/ping → {"status":"ok"}`, and `chat` re-mounted at `/api/v1/mcp` (remote MCP-style). CORS from `cors_origin` (methods GET/POST/PATCH/PUT/DELETE/OPTIONS; headers Origin, X-Requested-With, Content-Type, Accept, Authorization). Global exception handler → `{success:false,message}` (400 for `UserInputError`, else 500). `default_state` middleware fills `request.state.dive_user = {user_id, user_name, user_type, token_spent, token_limit, token_increased}` (all None/0 — no auth layer). Response envelope: `ResultResponse{success,message}`, `DataResult{success,message,data}`, `ConfigResult{success,config}`, `SaveConfigResult{success,errors:[{serverName,error}]}`.

### 2.1 Chat / streaming (`routers/chat.py`, `routers/utils.py`)

| Method | Path | Request | Response / purpose |
|---|---|---|---|
| POST | `/api/chat` (and `/api/v1/mcp`) | multipart form: `chatId?`, `message?`, `files?[]`, `filepaths?[]`, `instructions?` (per-chat system addendum) | SSE stream (`text/event-stream`). Creates chat if new; generates title async. |
| POST | `/api/chat/edit` | form: `chatId`, `messageId` (`"0"` = errored msg → new uuid), `content`, `files`, `filepaths`, `instructions` | SSE. Deletes messages after `messageId`, re-queries. |
| POST | `/api/chat/retry` | body: `chatId`, `messageId`, `instructions?` | SSE. Regenerates from message. |
| POST | `/api/chat/{chat_id}/abort` | – | sets abort event; 400 if chat not running. |
| GET | `/api/chat/list?sort_by=chat\|msg` | – | `DataResult<{starred:[Chat], normal:[Chat]}>`; `Chat{id,title,createdAt,updatedAt,starredAt,userId}`. |
| GET | `/api/chat/{chat_id}` | – | `DataResult<ChatMessage{chat, messages[], token_usage}>`; message `files` are de-URL'd to original names (images keep full path); aggregated `TokenUsage`. |
| PATCH | `/api/chat/{chat_id}` | body `title?`, `star?` | rename / star. |
| DELETE | `/api/chat/{chat_id}` | – | deletes DB rows + LangGraph thread. |
| POST | `/api/chat/bulk-delete` | body `chat_ids[]` | – |
| DELETE | `/api/chat/purge` | – | deletes all chats. |
| POST | `/api/chat/search` | body `query`, `max_length=150` | `DataResult<[FTSResult{chat_id,message_id,title_snippet,content_snippet,msg_created_at,chat_updated_at}]>`, deduped per chat, newest chat first. |

SSE framing: each event is `data: {"message": "<json-encoded StreamMessage>"}\n\n`; terminator `data: [DONE]\n\n`. `StreamMessage.type ∈ {text, tool_calls, tool_call_progress, tool_result, error, chat_info, message_info, interactive, token_usage, agent_tool_call, agent_tool_result}` with contents: `text:str` (thinking wrapped in `<think>…</think>\n\n`), `tool_calls:[{name,arguments}]`, `tool_result:{name,result}` (result JSON-parsed when possible), `tool_call_progress:{progress,total,message,toolCallId}`, `error:{message,type}` (types seen: `thread-query-error`, `max_tokens`, `context_exceeded`, plus provider `error.type`), `chat_info:{id,title}`, `message_info:{userMessageId,assistantMessageId}`, `interactive:{type: authentication_required{server_name,auth_url} \| elicitation_request{request_id,message,requested_schema}}`, `token_usage:{inputTokens,outputTokens,userToken,customPromptToken,systemPromptToken,timeToFirstToken,tokensPerSecond,modelName,contextWindow?}`, `agent_tool_call{toolCallId,name,args}`, `agent_tool_result{toolCallId,name,result}`.

### 2.2 Threads (LangGraph checkpointer) — no dedicated HTTP route; threads are the `chat_id`. `DiveMcpHost.get_messages/delete_thread` are SDK-only. `POST /api/config/mcpserver` and model reloads keep unchanged servers' sessions.

### 2.3 Model config / verify (`routers/config.py`, `routers/model_verify.py`)

| Method | Path | Body | Purpose |
|---|---|---|---|
| GET | `/api/config/model` | – | `ConfigResult<ModelFullConfigs>` (section 6.1). |
| POST | `/api/config/model` | `{provider, modelSettings: ModelSingleConfig, enableTools}` | save one provider, reload host. |
| POST | `/api/config/model/replaceAll` | `ModelFullConfigs` | replace whole file, reload. |
| POST | `/api/config/model-embedding` | `EmbedConfig{provider,model,embedDims,apiKey,baseURL}` | save embed config, reload, re-init RAG retriever. |
| GET | `/api/config/model/interface` | – | static UI schema: `modelProvider` (string, required), `model` (default gpt-4o-mini), `apiKey`, `baseURL`. |
| GET | `/api/config/mcpserver` | – | `ConfigResult<{mcpServers}>`; hides servers with `extraData.hide`. |
| POST | `/api/config/mcpserver?force=false` | full `Config` (frontend always overwrites whole file) | write file, reload host, return per-server load errors. |
| GET | `/api/config/customrules` | – | `{success, rules}`. |
| POST | `/api/config/customrules` | raw UTF-8 body | write rules file + refresh system prompt. |
| POST | `/model_verify` | `{modelSettings: LLMConfigTypes}` | one-shot verify (connection → tools → tools_in_prompt), returns `ModelVerifyResult{success, connecting{success,final_state,error_msg}, support_tools{...}, support_tools_in_prompt{...}}`. States: CONNECTED/ERROR; TOOL_NOT_USED/TOOL_CALLED/TOOL_RESPONDED/ERROR/SKIPPED. |
| POST | `/model_verify/streaming` | same | SSE of `ModelVerifyProgress{step,model_name,test_type,ok,final_state,error}` then final result. Connection test prompt: `"Only return 'Hi' strictly"`; tools test: `check_weather_location` tool with `"Use tool to check the weather of Taipei"`. |
| GET | `/v1/openai/`, `/v1/openai/models` | – | OpenAI-compat listing. |
| POST | `/v1/openai/chat/completions` | OpenAI `CompletionsArgs` | non-streaming or SSE chunked; prepends SYSTEM/CUSTOM prompt when no system message; passes tools only when `tool_choice == "auto"`. |

### 2.4 MCP config / tools (`routers/tools.py`)

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/tools/initialized` | blocks until first MCP init completes. |
| GET | `/api/tools/` | `ToolsResult{tools:[McpTool{name, tools:[{name,description,enabled,icons}], prompts:[{name,title,description,arguments,icons}], url, description, enabled, icon, status (INIT/RUNNING/RESTARTING/CLOSED/FAILED), error, icons, hasCredential}]}`. Missing/disabled servers are served from `LocalFileCache[CacheKeys.LIST_TOOLS]` with `enabled=false`; per-tool `enabled` = not in `exclude_tools`. **Per-tool enable/disable is purely client-side via `exclude_tools` on the server config** — no server-side per-tool flag. |
| POST | `/api/tools/logs/stream` | `{names[], stream_until?, stop_on_notfound=true, max_retries=10}` → SSE of `LogMsg`. |
| POST | `/api/tools/login/oauth` | `{server_name}` → SSE `OAuthResult{stage: auth_success\|auth_failed\|no_auth_required\|wait_code\|code_set\|canceled, server_name, auth_url, error}`. |
| GET | `/api/tools/login/oauth/callback` | OAuth redirect (HTML template `httpd/templates/oauth_callback.html`). |
| POST | `/api/tools/login/oauth/delete` | `{server_name}` — drop tokens. |
| GET | `/api/tools/{server}/prompts?refresh=false` | cached `prompts/list`. |
| POST | `/api/tools/{server}/prompts/get` | `{name, arguments}` → rendered `GetPromptResult`. |
| POST | `/api/tools/elicitation/respond` | `ElicitationRespondRequest{request_id, action: accept\|decline\|cancel, content?}` — resolves the pending future. |

### 2.5 Docs / RAG (`routers/docs.py`) — see §8.7.

### 2.6 Skills (`routers/skills.py`): `GET /api/skills/` → `DataResult<[SkillMeta]>`; `GET /api/skills/{skill_name}` → `DataResult<SkillMeta>`.

### 2.7 Files: no dedicated router. Uploads come in via chat `files`/`filepaths` → `StoreManager.upload_files` (LocalStore under `RESOURCE_DIR`, plus plugin stores). Images resized to max 256×256 JPEG for non-URL providers (`IMAGE_MAX_SIZE`). OAP uploads are `POST {store_url}/upload_file` returning `{result, url, file_id}`.

### 2.8 Prompts / custom instructions: §2.3 `/customrules`; per-chat `instructions` form field → `<Chat_Specific_Instructions>` block.

### 2.9 Misc: `/api/ping`; OAP `POST /api/plugins/auth {token}`, `DELETE /api/plugins/auth?no_revoke=false`.

---

## 3. COMPLETE agent-tool catalog

Enumeration: `grep -rn -E "@tool\b|StructuredTool\(|def get_local_tools"` finds **27 `@tool` functions** (all registered in `internal_tools/tools/export.py:get_local_tools`, lines 46–73) plus **4 `StructuredTool`s** built in `skills/manager.py:get_tools` (lines 268–306, passed as `extend_tools`). MCP-server tools are wrapped generically as `McpTool` (`host/tools/mcp_server.py:1284–1542`). There is **no** `get_tia_tools` / `@tool_factory` anywhere — all TIA Portal tools (`list_plcs`, `get_block_content`, `browse_project_tree`, …) live in the **external `tia-portal` MCP server** and are not defined in this repo (see §3.4).

Activation: `DiveMcpHost.chat(include_local_tools=True)` (default `enable_local_tools: true`) → `ToolManager.langchain_tools()` = MCP tools + plugin tools + local tools; `extend_tools=SkillManager.get_tools()`. Tool-call concurrency: LangGraph `ToolNode` executes all tool calls of one AI message **in parallel** (`wrap_tool_call` injects `metadata.tool_call_id`). Per-tool result truncation 40 000 chars (§6.6). Elicitation timeout 600 s. `dry_run` from `host.json` `agent.installer.dry_run` (ConfigurableKey `dry_run`) affects `write_file`, `edit_file`, `bash`.

Every local tool begins with `check_aborted(abort_signal)` → `"Error: Operation aborted."` and emits `InstallerToolLog{tool, action, details}` custom events (streamed as `agent_tool_*`-style logs).

### 3.1 File tools (`internal_tools/tools/`)

**read_file** — `file_ops.py:59` (def :66). Desc: *"Read content from a file. Use this to read configuration files, check existing setups, etc. Supports text files only."* Params: `path:str`, `encoding="utf-8"`, `start_line:int|None` (1-based inclusive), `end_line:int|None`. Reads whole file, `UnicodeError` → fallback `decode("utf-8", errors="replace")` and appends `"\n\n[read_file] {n} undecodable byte(s) replaced with � (binary/mixed-encoding file) — use search_files to match text inside such files reliably."`. `_slice_lines` keeps trailing newlines, clamps, `start>end` → `""`. Truncation at **100 000 chars** + `"\n... (truncated)"`. Errors: `"Error: File not found: {path}"`, `"Error: Not a file: {path}"`, `"Error reading file {path}: {e}"`. No confirmation.

**write_file** — `file_ops.py:161` (def :169, impl `execute_write` :212). Params: `path`, `content`, `encoding="utf-8"`, `create_dirs=True`, `append=False`. Dry run → `"[DRY RUN] Would {write|append} {len} bytes to {path}\nSimulated success."`. Human approval via elicitation (`ElicitRequestFormParams`, empty schema): message `"The write_file tool wants to {create|overwrite|append to} the following file:\n\n**Path:** `{path}`\n**Size:** {n} bytes\n\n**Content:**\n```\n{preview ≤500 chars + "\n... ({k} more bytes)"}\n```"` → decline: `"Write cancelled: User declined to {operation} the file."`, cancel: `"Write cancelled: User cancelled the confirmation."`, timeout: `"Error: Confirmation timed out. File not written."`. When no elicitation manager configured (tests/CLI) it writes without asking. Success: `"Successfully {wrote|appended} {n} bytes to {path}"`.

**edit_file** — `edit_file.py:74` (def :83; pure core `_edit_text` :43). Params: `path`, `old_text`, `new_text`, `replace_all=False`, `encoding="utf-8"`. Guarded replace: empty `old_text` → `"Error: old_text must not be empty"`; not found → `"Error: old_text not found in the file ({n} chars)"`; ambiguous → `"Error: old_text found {n} times; set replace_all=True to replace all or narrow old_text to a unique snippet"`. Apply-before-prompt. Dry run: `"[DRY RUN] Would make {count} replacement(s) in {path}\nSimulated success."`. Approval message: `"The edit_file tool wants to make {count} replacement{ (replace all)} in:\n\n**Path:** `{path}`\n\n**Replace:**\n```\n{old ≤500}\n```\n**With:**\n```\n{new ≤500}\n```"`; declines → `"Edit cancelled: User declined to the replacement."` / `"... cancelled the confirmation."`. Success: `"Successfully edited {path}: {count} replacement(s) ({len_before} -> {len_after} bytes)."`

**list_dir** — `list_dir.py:57` (def :65, core `_list_dir` :31). Param `path`. Output: `"## {path} ({n} entries)"` then `- name/` (dirs first, alphabetical), `- name ({size} bytes)`, `- name ({type})`. Empty → `"Directory is empty: {path}"`. Error `"Error listing directory {path}: {e}"`.

**file_tree** — `file_tree.py:84` (def :92, core :43). Params `path`, `max_depth=3`. Skips dotfiles and `_SKIP_DIRS = {.git,.hg,.svn,node_modules,__pycache__,.venv,venv,dist,build,.next,target}`, cap `_MAX_ENTRIES=500`. Output `"## {path}\n"` + lines `name/` indented 2 spaces per level. Empty → `"Directory is empty (or all entries skipped): {path}"`.

**search_files** — `search_files.py:146` (def :157, core :65). Params `path` (dir **or a single file**), `pattern` (case-sensitive regex), `max_matches=50`, `before=0`, `after=0`. Skips dotfiles/_SKIP_DIRS, files > 2 MB (`_MAX_FILE_BYTES`), lines truncated to 200 chars (`_MAX_LINE_CHARS`). Lossless read: strict UTF-8, fallback latin-1 (binary-ish TIA `.rdf`). Output: `"## /{pattern}/ in {path} ({n} match{es})"` then `- {relfile}:{line}: {text}` with context lines rendered `    {lineno} | {text}` (before lines listed before the match line, after lines after). None → `"No matches for /{pattern}/ in {path}."` Invalid regex → `"Error searching {path}: {e}"`.

**find_files** — `find_files.py:74` (def :84, core :46). Params `path`, `pattern` (pathlib glob; `**` recurses, `*.ext` top-level only), `max_results=200`. Skips dotfiles and paths containing `_SKIP_DIRS`. Output `"## Files matching '{pattern}' in {path} ({n})"` + `- {posix rel path}`; none → `"No files matching '{pattern}' in {path}."`

### 3.2 Shell / network

**bash** — `bash.py:47` (def :76, impl `execute_bash` :149, patterns in `patterns.py`). Params: `command`, `working_dir|None`, `timeout=120` (capped 600), `requires_password=False`, `password_prompt|None`, `is_high_risk=False`, `requires_confirmation=True`. Logic: `is_high_risk |= _detect_high_risk_command`; `needs_confirmation = requires_confirmation or is_write_command`; `sudo ` present without `-n ` → `requires_password=True`, default prompt `"Enter sudo password to execute the command"`. Action prefix: `[DRY RUN] `, `[HIGH RISK] `, `[WRITE] `. Dry run → `"[DRY RUN] Command would be executed: {command}\nSimulated success."`. Confirmation message `"The bash tool wants to execute the following command:\n\n```bash\n{command}\n```"` + `"\n\n⚠️ **High Risk**: {reasons}"` or `"\n\n📝 **Write Operation**: {reasons}"`; outcomes `"Command cancelled: User declined to execute the command."` / `"... cancelled the confirmation."` / `"Error: Confirmation timed out. Command not executed."`. Password elicitation schema `{"type":"object","properties":{"password":{"type":"string","format":"password"}},"required":["password"]}`; no manager → `"Error: Command requires password but no elicitation manager available. Cannot execute privileged commands."`. Execution: `asyncio.create_subprocess_shell(cmd, stdin=DEVNULL (or PIPE for sudo -S), stdout/stderr=PIPE, cwd, env=os.environ, start_new_session=True)`; abort/timeout kills process group (`os.killpg` POSIX, `.kill()` Windows) → `"Error: Operation aborted."` / `"Error: Command timed out after {timeout}s"`. Output: `"stdout:\n{...}"`, `"stderr:\n{...}"` (sudo prompt lines filtered), `"\nexit_code: {code}"`; truncated at **20 000 chars**.

Write-command detection (`_detect_write_command`): redirect `[^-=]>` or leading `>` → "Output redirection to file (>)"; then first match in `_COMMON_WRITE_PATTERNS` (IGNORECASE): `git push|commit|reset|checkout␠|merge|rebase|cherry-pick|revert|stash|clean|rm␠|mv␠`, `npm install|uninstall|update`, `yarn add|remove`, `pnpm add|remove`, `pip install|uninstall`, `uv pip install`, `uv add|remove`, `cargo install`, `gem install`, `go install`, `docker rm␠|rmi␠|stop␠|kill␠|run␠|build␠|push␠|pull␠|compose up|compose down`, `kubectl apply|delete|create|patch|replace|set|scale|rollout`, `mysql … -e (INSERT|UPDATE|DELETE|DROP|CREATE|ALTER|TRUNCATE)`, `psql … -c (…same)`, `mongosh? … --(eval|file)`, `redis-cli … (SET|DEL|FLUSHALL|FLUSHDB)`, `tar … -[xc]|--extract|--create`, `unzip␠`, `gunzip␠`, `bunzip2␠`, `xz -d`, `7z [xea]`, `python3? -c␠`, `python3? -m␠`, `perl -e␠`, `ruby -e␠`, `node -e␠`, `$(`, `` `…` ``. Then platform list (first match only): **non-Windows** `_UNIX_WRITE_PATTERNS` (case-sensitive): `rm␠, rmdir␠, unlink␠, mv␠, cp␠, install␠, rsync␠, scp␠, sed -i, sed --in-place, awk -i, patch␠, chmod␠, chown␠, chgrp␠, touch␠, mkdir␠, ln␠, mkfifo␠, mknod␠, tee␠, truncate␠, dd␠, mkfs, fdisk␠, parted␠, brew install|uninstall, apt install|remove, apt-get install|remove, yum install|remove, dnf install|remove, pacman -S|-R, systemctl (start|stop|restart|enable|disable), service \w+ (start|stop|restart), kill␠, killall␠, pkill␠, wget … -O|--output-document, curl … -o|--output|-O, xargs␠, bash -c␠, sh -c␠, zsh -c␠, eval␠, exec␠, source␠, ^., | sh, | bash`. **Windows** `_WINDOWS_WRITE_PATTERNS` (IGNORECASE): `del␠, erase␠, rd␠, rmdir␠, move␠, copy␠, xcopy␠, robocopy␠, ren␠, rename␠, md␠, mkdir␠, attrib␠, icacls␠, cacls␠, takeown␠, reg add|delete|import, regedit /s, format␠, diskpart, chkdsk … (/f|/r|/x), Remove-Item, New-Item, Set-Content, Add-Content, Out-File, Copy-Item, Move-Item, Rename-Item, Clear-Content, Set-ItemProperty, Remove-ItemProperty, New-ItemProperty, Set-Acl, Stop-Process, Start-Process, Stop-Service, Start-Service, Restart-Service, Install-Module, Uninstall-Module, Install-Package, Uninstall-Package, winget install|uninstall|upgrade, choco install|uninstall, scoop install|uninstall, schtasks /create|/delete, sc create|delete|stop|start, net stop|start, net user \w+ ␠, net localgroup …/(add|delete), wmic … delete|call, taskkill␠, cmd /c␠, cmd.exe /c␠, powershell -c|-Command, powershell.exe -c, pwsh -c, Invoke-Expression␠, iex␠, Invoke-Command␠, for /f␠, forfiles␠, wscript␠, cscript␠, mshta␠`.
High-risk detection (`_detect_high_risk_command`, all reasons collected): `"sudo "` or startswith `sudo` → "Uses sudo (elevated privileges)"; `_is_rm_recursive_force` (tokenised flags: any `-r/-R` + `-f` cluster, or `--recursive` + `--force`) → "Recursive force delete (rm -rf)"; contains any of `/etc/ /usr/ /bin/ /sbin/ /var/ /boot/ /root/` → "Modifies system directory ({path})" (first only); sudo + `apt|yum|dnf|pacman|brew` → "System package installation"; `chmod ` or `chown ` → "Changes file permissions/ownership"; `\bdd\b` + `of\s*=\s*/dev/` → "Raw disk write (dd to a block device)"; `\bmkfs(\.\w+)?\b` or `\b(fdisk|parted|cfdisk)\b` → "Disk format / repartition"; `\b(shutdown|reboot|halt|poweroff)\b` or `\binit [06]\b` → "System power control (shutdown/reboot)"; regex `:\s*\(\)\s*\{` → "Fork bomb".

**fetch** — `fetch.py:47` (def :52). Params `url`, `method="GET"`, `headers|None`. `httpx.AsyncClient(follow_redirects=True, timeout=30.0)`; default `User-Agent` from env `DIVE_USER_AGENT` else `"Mozilla/5.0 (Windows NT 10.0; Win64; x64) dive-mcp-host (+https://github.com/OpenAgentPlatform/dive-mcp-host)"`. Content-type `application/json`, `text/*`, `application/xml` → text truncated at **50 000 chars** + `"\n... (truncated)"`; otherwise `"Binary content ({content_type}), size: {n} bytes"`. Errors → `"Error fetching {url}: {e}"`. Abort-aware. No confirmation despite the description ("will request user approval for unfamiliar URLs" is stale).

### 3.3 RAG tools (`doc_search.py`)

**search_docs** — `:17` (def :26). Params: `query:str`, `top_k=5`, `source_filter|None` (source filename), `max_distance:float|None` (0–2 ceiling). Not configured → `"⚠️ Document search is not configured. Please configure the embedding model in Settings first (Settings → Embedding Model), then index documents using the CLI: dive_cli --index-docs <directory>"`. Returns `DocSearchRetriever.format_results` (§8.6). Error → `"❌ Document search error: {e}"`.

**list_indexed_docs** — `:118` (def :126). Output: `"Indexed documents ({n}):"` + `"- {source} ({title}) — {chunk_count} chunks, {page_count} pages"`; empty → `"No documents are currently indexed."`; not configured → `"Document search is not configured. Configure the embedding model in Settings and index documents first."`

### 3.4 Extraction-cache and analysis tools (TIA fork)

**extract_plc_blocks** — `extract_plc.py:16` (def :26). Params `blocks_path` (dir of exported Openness XML, typically `DATA_Program blocks`), `tags_path|None` (default `<blocks_path>/PLC tags`). Runs `parse_plc_directory` in a thread, caches (`cache_result(prefix="plc")`), returns summary:
```
## PLC Block Extraction: {basename}

**Blocks found:** {total_blocks} ({fb} FB, {fc} FC, {ob} OB, {db} DB, {idb} IDB)
**Languages:** {scl} SCL, {stl} STL
**PLC tags loaded:** {plc_tags_loaded}
**Tag references:** {unique_tag_refs} unique tags across all blocks
**Block calls:** {total_calls} calls between blocks
**Cache key:** `{cache_key}` (reference this for follow-up queries)

| Block | Type | # | Lang | Interface | Calls | Tags |
|-------|------|---|------|-----------|-------|------|
| {name} | {type} | {number} | {lang} | {interface_count} | {len(calls)} | {len(tag_refs)} |
| ... and {n} more blocks | | | | | |      (cap 50 rows)

⚠️ {n} files had parse errors                        (if any)

Ask follow-up questions about any block, tag, or call relationship. For example: 'Show me the code of FC102', 'Which blocks use tag Motor_Speed?', or 'Draw the call tree starting from OB1'.
```
Errors: `"Error: Directory not found: {path}"`, `"Error extracting PLC blocks: {e}"`.

**extract_hmi_screens** — `extract_hmi.py:43` (def :53; `_resolve_hmi_tags_path` :17). Params `project_path` (TIA project root containing `IM/HMI/I/`), `hmi_tags_path|None` (probed `<project>/DATA_HMI/HMITags.xlsx` then `<project>/HMITags.xlsx`), `instance_id:int|None` (newest instance auto). Output:
```
## HMI Screen Extraction: {basename}

**Device:** {device_name}
**Screens found:** {total_screens}
**Total elements:** {total_elements} ({n} with JS events)
**Tag bindings:** {total_tag_bindings} ({n} unique PLC tags)
**JS functions:** {total_js_functions}
**Navigation links:** {total_navigation_links}
**Cache key:** `{cache_key}` (reference this for follow-up queries)

| Screen | Elements | Tags | JS | Nav |
|--------|----------|------|----|-----|
| {name} | {element_count} | {n_tags} | {n_js} | {n_nav} |
| ... and {n} more screens | | | |                 (cap 30 rows)

⚠️ {n} screens had parse errors                       (if any)

**Navigation map:**
- {src} → {tgt1, tgt2}

Ask follow-up questions about any screen, element, or tag binding. For example: 'Show me the elements on START_SCHERM', 'Which screens use Motor_Speed tag?', or 'List all navigation buttons on the main screen'.
```

**list_extraction_cache** — `list_extraction_cache.py:51` (def :60, formatter :26). Output: `"No cached extractions. Run extract_plc_blocks or extract_hmi_screens first."` or `"Cached extractions ({n}):"` + `"- {key}  [{PLC|HMI}, {m}m{s}s ago]"` + `"\nCache expires after 30 minutes. Use query_plc_blocks / query_hmi_screens with a key for follow-ups."` TTL 1800 s (`extraction/__init__.py:48`). Key = `"{plc|hmi}:{md5(path)[:12]}"`.

**query_plc_blocks** — `query_plc.py:28` (def :47) → `extraction/query.py:format_plc_query` (:267). Params `cache_key`, `detail ∈ {summary, call_tree, dead_code, block, calls, callers, tag, search, path, mermaid, cycles}` (unknown → `"Error: Unknown detail '{d}'. Valid: …"`), `name|None` (block/tag/search term/root; case-insensitive, exact first). Wrong cache type → `"Error: cache_key '{k}' holds an HMI extraction, not PLC. Use the HMI extraction tool for screen queries."`; expired → `"Error: No cached extraction for key '{k}'. The cache expires after 30 minutes — re-run extract_plc_blocks to refresh it."` Output formats (verbatim templates):
- `summary`: `"## PLC extraction summary"` / `"Blocks: {n} ({fb} FB, {fc} FC, {ob} OB, {db} DB, {idb} IDB)"` / `"Languages: {scl} SCL, {stl} STL"` / `"Calls: {n} | Tag refs: {u} unique ({t} total) | PLC tags loaded: {n}"`.
- `call_tree`: `"## Call tree (caller -> callees)"` + sorted `"- {caller} -> {a, b}"` (`(none)` when empty); empty → `"No call tree recorded in this extraction."`.
- `dead_code`: blocks with `block_type ∉ {OB, DB, IDB}` and no `called_by` entry → `"## Unused blocks (dead-code candidates): {n}"` + `"- {name} ({type} {num}, {lang})"` + `"\n(OBs are entry points and DBs/IDBs are data — both excluded.)"`; none → `"No unused FB/FC blocks found — every FB/FC is called somewhere."`.
- `search` (name = term, case-insensitive substring over reconstructed code): `"## Code search '{term}': {n} block(s)"` + `"- **{block}** ({type} {num})"` + up to 10 matching lines `    {line}`; none → `"No blocks match '{term}'."`; no term → `"Error: detail 'search' requires a search term (pass 'name')."`.
- `block`: `"## {name} ({type} {num}, {lang})"`, `"**Title:** …"`, `"**Comment:** …"`, `"**Interface:**"` then `  {IN|OUT|IN_OUT|STAT|TEMP|CONST}:` and `    {member} : {dtype}  // {comment}` (≤50 members/section), `"**Code:**"` + fenced code capped **8 000 chars** + `"\n... (truncated)"` (or `"**Code:** (none reconstructed)"`), `"**Calls:** {a, b}"`.
- `calls`: `"{name} calls: {a, b}"` / `(none)`. `callers`: `"{name} is called by: {a, b}"` / `(nobody / top-level)`.
- `tag`: `_format_tag_usage`: `"## Tag usage: {tag}"`, `"**Used in ({n}):** {blocks}"`, `"**Address:** {plc_tag_address}"` (or `(not in tag table)`), `"**Data type:** …"`, `"**Connection:** …"`, extra keys `- k: v`. Not found → `"Tag '{t}' not found in tag_xref. Available (first 50): {names}"`.
- `path`: BFS **upward** over `called_by` from the block until a node with no callers → `"## Call path to {start} ({n} block(s))\n{root -> … -> start}"`; none → `"No entry-point path to {start} found (cycle or no OB root)."`.
- `mermaid`: `_mermaid_call_graph(root?)` — starts = [root] or all OBs (fallback first 5 blocks); BFS over `call_tree` collecting edges until `max_nodes=60`; ids `n{i}` by sorted name; output `"```mermaid\ngraph TD\n    n0[\"Name\"]\n…\n    n0 --> n1\n…\n```"`. Root not found → `"Block '{n}' not found. Available blocks (first 50): …"`.
- `cycles`: Tarjan SCC over graph restricted to known blocks; `groups` = SCCs size ≥2 (sorted), `self_loops` = blocks calling themselves. Output `"## Call cycles (mutually-recursive block groups): {n}"` + `"- A <-> B <-> C"`, `"## Self-recursive blocks (call themselves): {n}"` + `", ".join`, `"\n(Cyclic FB/FC calls are a PLC anti-pattern — they can cause scan-time issues or are rejected by the compiler. Review these.)"`; none → `"No call cycles found — the call graph is acyclic (no mutual recursion)."`.
- Block not found (block/calls/callers/path) → `"Block '{n}' not found. Available blocks (first 50): …"`; missing name → `"Error: detail '{d}' requires a block or tag name (pass the 'name' argument)."`

**query_hmi_screens** — `query_hmi.py:28` (def :43) → `extraction/hmi_query.py:format_hmi_query` (:180). `detail ∈ {summary, navigation, screens, orphans, screen, tag, mermaid}`. Formats:
- `summary`: `"## HMI extraction summary"` / `"Screens: {n}"` / `"Elements: {n} ({e} with events, {b} tag bindings)"` / `"JS functions: {n}"` / `"Unique PLC tags: {n}"` / `"Navigation links: {n}"`.
- `navigation`: `"## Screen navigation (screen -> targets)"` + sorted `"- {src} -> {a, b}"`.
- `screens`: `"## Screens ({n})"` + `"- {name}: {n} elements{, nav: a, b}"` (≤50).
- `orphans`: screens not in any `navigation_map` target set → `"## Orphan screens (no inbound navigation): {n}"` + `"- {name} ({n} elements)"` + `"\n(These are never the target of a navigation — one may be the start screen, the rest are genuinely unreachable.)"`; none → `"No orphan screens — every screen is reachable from another."`.
- `screen`: `_format_screen`: `"## Screen: {name} ({file})"`, `"**Elements:** {n}"`, `"**Navigates to:** …"`, `"**OnLoaded:**"` + fenced body (≤4 000 chars), then ≤50 elements `"- **{name}** ({type}){ — io_role}"` with `    - tag: {hmi_tag} -> {plc} ({dtype})` and `    - event: {label}{ -> nav targets}{ tags: …}`, `"_...and {n} more elements_"`, `"**PLC tags referenced:** …"`.
- `tag`: `"## HMI tag: {name}"`, `"**Used in screens ({n}):** …"`, `"**PLC tag:** …"`, `"**Data type:** …"`, `"**Connection:** …"`; not found → `"Tag '{t}' not found in plc_tag_index. Available (first 50): …"`.
- `mermaid`: `_mermaid_navigation(root?)` — starts = [root] or all `navigation_map` keys (fallback first 5 screens), same BFS/60-node/`n{i}` rendering as PLC.

**trace_tag** — `trace_tag.py:27` (def :38) → `extraction/trace.py:format_tag_trace` (:27). Params `plc_cache_key`, `hmi_cache_key`, `tag`. Case-insensitive lookup in `plc.tag_xref` and `hmi.plc_tag_index`. Output:
```
## Tag trace: {tag}
**PLC usage:**
  Used in blocks ({n}): {a, b}
  Address: {addr}
  Data type: {dtype}
**HMI usage:**
  Used in screens ({n}): {s1, s2}
  PLC tag: {plc_tag}
  Data type: {dtype}
  Connection: {conn}
```
Missing side → `"  Tag '{t}' not found in PLC tag_xref."` / `"... in HMI plc_tag_index."`. Key errors as for query tools (`"Error: '{k}' is not a PLC extraction."`).

**coverage_gap** — `coverage_gap.py:27` (def :38) → `trace.py:format_coverage_gap` (:80). Set ops on `plc.tag_xref.keys()` vs `hmi.plc_tag_index.keys()`:
```
## PLC↔HMI tag coverage
Bound (in both): {n}
  {≤50 names}{  … (+k more)}
PLC-only — no HMI binding (not surfaced to operator): {n}
  …
HMI-only — no PLC usage (possible stale HMI reference): {n}
  …
```

### 3.5 MCP-server management tools (`internal_tools/tools/mcp_server.py`)

**install_mcp_instructions** (:35) — returns the full installer system prompt (`internal_tools/prompt.py:INSTALLER_SYSTEM_PROMPT`, formatted with date, locale, OS info, shell, detected tool versions). The prompt is an "MCP Server Installation Assistant" persona: respond in `{locale}`, list capabilities (`request_confirmation`, `fetch`, `bash`, `read_file`, `write_file`, `add_mcp_server`, `reload_mcp_server`), mandatory `request_confirmation` before actions, show every bash command in a fenced block before running it, blank line after every closing fence, `requires_confirmation=false` for read-only commands, dry-run guidance (`pip install --dry-run`), response format (summary + `add_mcp_server` confirmation + next steps), `add_mcp_server` parameter docs and examples (uvx / npx / env vars), and a workflow that always ends in an `add_mcp_server` call.

**get_mcp_config** (:74) — JSON dump of current `mcp_config.json` (`by_alias, exclude_unset`).

**add_mcp_server** (:135, def :170) — params `server_name`, `command`, `arguments`, `env`, `url`, `transport="stdio"`, `enabled=true`, `headers`, `proxy`, `exclude_tools`, `initial_timeout`, `tool_call_timeout`. Validates (`"Error: 'command' is required for stdio transport."`, `"... 'url' is required for sse/websocket/streamable transport."`), merges into `MCPServerManager` config and POSTs the whole config to `{httpd_base_url}/api/config/mcpserver`. Returns `"Successfully added MCP server '{n}' to configuration.{reload_status} Config: command=…, args=…, transport=…"` where reload_status ∈ `" The server has been loaded and is now available."`, `" ERROR: Server '{n}' failed to load: {err}. You may need to install missing dependencies and then use reload_mcp_server to retry loading."`, `" Note: Auto-reload failed, you may need to reload manually."`, `" Note: Auto-reload failed ({e}), you may need to reload manually."`, `" The server will be available after reloading."`.

**reload_mcp_server** (:409, def :424) — POSTs current config to `/api/config/mcpserver?force=true`; returns `"Successfully reloaded MCP server '{n}'. The server is now available."` or `"ERROR: Server '{n}' still failed to load: {err}. Check if all dependencies are correctly installed."`; not found → `"Error: Server '{n}' not found in configuration."`; no httpd → `"Error: Cannot reload - no HTTP API available."`.

### 3.6 Confirmation

**request_confirmation** — `confirmation.py:30` (def :46). Params `message:str`, `actions:list[str]`. Builds `"{message}\n\n• {a1}\n• {a2}"`, empty-schema elicitation. Returns `"approved"` / `"rejected"` / `"cancelled"` / `"timeout"` / `"error: {e}"`; no manager → `"approved (no elicitation manager available)"`; aborted → `"aborted"`.

### 3.7 Skill tools

**dive_install_skill_from_path** (`skills/tools.py:34`, def :54) — `skill_name`, `skill_path` (dir or SKILL.md), `overwrite=false`. Guards: `/`, `\`, `..` in name → `"Error: Invalid skill name. Must not contain '/', '\\', or '..'."`; empty → `"Error: Skill name must not be empty."`; missing dir/SKILL.md → `"Error: Source path '{p}' is not a directory."` / `"Error: No SKILL.md found in '{p}'."`; exists → `"Error: Skill '{n}' already exists. Set overwrite=True to replace it."`. `shutil.copytree` into `SkillManager.skill_dir/<name>`, then `refresh()`. → `"Successfully installed skill '{n}' from '{src}'."`

**dive_uninstall_skill** (:128, def :138) — `rmtree` + refresh → `"Successfully uninstalled skill '{n}'."`; not installed → `"Error: Skill '{n}' is not installed."`

**dive_create_skill** (:179, def :202) — `skill_name` (must match `^[a-z0-9]+(-[a-z0-9]+)*$`), `description`, `body=""`, `overwrite=false`. Writes `frontmatter.dumps(Post(body, name=…, description=…))` to `<skill_dir>/<name>/SKILL.md`, refresh → `"Successfully created skill '{n}'."`; invalid name → `"Error: Invalid skill name. Use only lowercase letters, digits, and single dashes (e.g., 'code-review')."`; empty description → `"Error: Skill description must not be empty."`

**SkillManager StructuredTools** (`skills/manager.py:268–306`):
- `dive_skill` (`skill_name`) — description = base text + `<available_skills><skill><name>…</name><description>…</description></skill>…</available_skills>` listing (frozen at chat start). Returns `"\n## Skill: {name}\n\n**Base directory**: {base_dir}\n\n"` + body, total capped at `MAX_SKILL_CONTENT_LENGTH = 100_000` with `"\n... (truncated)"`. Not found → `"Error: Skill '{n}' not found. Available skills: …"` / `"… No skills are installed."`.
- `dive_list_skills` — `"Installed skills ({n}):"` + `"- {name}: {first line of description}"` / `"No skills are currently installed."`.
- `dive_search_skills` (`query`) — case-insensitive substring over `name + description` → `"Skills matching '{q}' ({n}):"` + lines; none → `"No skills match '{q}'."`; empty → `"Error: search query must not be empty."`
- `dive_skill_info` (`skill_name`) — `"## Skill info: {name}"`, `**Description:**`, optional `**License:**`, `**Compatibility:**`, `**Allowed tools:**`, `**Metadata:**` + `- k: v`, `**Base directory:**`, `"(Use dive_skill to load the full instructions.)"`.

### 3.8 MCP-server tools (generic wrapper) — `host/tools/mcp_server.py`

`McpTool.from_tool()` (:1530): `name = tool.name` (no prefixing), `description = tool.description or ""`, `args_schema = inputSchema` (ensures `properties`), `kwargs_arg = "kwargs" in inputSchema`. `_arun` (:1300): unwraps single `kwargs` arg (JSON string or dict), opens server session keyed by `chat_id`, calls `session.call_tool(name, arguments, progress_callback, request_id_callback)`; emits `ToolCallProgress` and `ToolAuthenticationRequired` custom events; handles elicitation via `ElicitationManager`; `McpError` → `CallToolResult(isError=True)` text (plus URL-elicitation handling for `URL_ELICITATION_REQUIRED`); abort → sends `CancelledNotification` and returns `"<user_aborted>"`. Result = `to_json(result.content)` (JSON array of MCP content blocks). `exclude_tools` on server config removes tools from the LLM list. Transports: `stdio`, `sse`, `streamable`, `websocket`, plus `command + url` = spawn local HTTP server then connect. `initial_timeout` default 10 s (min 10), `tool_call_timeout` default 600 s.

**TIA Portal tools referenced by the prompts/skills but defined by the external `tia-portal` MCP server** (must be inventoried from that server's `tools/list`): `scan_open_projects`, `get_tia_version`, `worker_status`, `list_plcs`, `list_blocks`, `browse_project_tree`, `list_plc_types`, `list_tag_tables`, `export_tag_table_xml`, `get_block_content`, `read_block`, `read_block_interface`, `search_code`, `find_tags`, `tag_usage`, `tag_xref`, `read_cross_references`, `hmi_tag_trace`, `browse_hmi_screens`, `export_hmi_screen`, `read_hardware_config`, `search_equipment_catalog`, `update_block_logic`, `write_block`, `create_block`, `modify_block`, `delete_block`, `compile_check`, `compile`, `upload`, `deploy`, `create_tag_table`/`delete_tag_table`, `create_tag`/`update_tag`/`delete_tag`, `create_user_constant`/`update_user_constant`/`delete_user_constant`, `import_hmi_screen`, `add_network_device`/`configure_network_device`, `open_project`/`create_project`/`save_project`/`save_project_as`/`archive_project`/`close_project`, `preview_<operation>` (safetyToken flow), `knowhow_unlock`.

---

## 4. PLC/HMI parsing layer (`extraction/`)

### 4.1 Data models (`extraction/models.py`; all `extra="ignore"`)

- `InterfaceMember{name, data_type, comment, start_value, remanence, accessibility, members[], subelement_values:[dict]}`
- `BlockInterface{inputs, outputs, inouts, statics, temps, constants, returns}` (each `list[InterfaceMember]`)
- `Network{language, code, title, comment}`
- `BlockResult{block_name, block_number:int|str, block_type, programming_language, comment, block_title, folder, source_file, interface, interface_count, networks[], code, tag_references:[str], calls:[str], header_author, header_family, header_name, header_version, instance_of_name, instance_of_type}`
- `PlcSummary{total_blocks, fb_count, fc_count, ob_count, db_count, idb_count, scl_count, stl_count, total_interfaces, total_calls, total_tag_refs, unique_tag_refs, plc_tags_loaded}`
- `PlcExtraction{source_path, summary, blocks[], call_tree: dict[str,list[str]] (caller→callees), called_by: dict[str,list[str]] (callee→sorted callers), tag_xref: dict[tag → {plc_tag_address, data_type, used_in:[block]}], plc_tags: dict[name → {name, table, data_type, address, comment}], errors:[{error,file}]}`
- `TagBinding{property, hmi_tag, plc_tag, plc_name, data_type, connection}`, `ElementEvent{function, event_type, plc_tags[], navigates_to[], code}`, `ScreenElement{name, type, io_role, tag_bindings[], events[]}`, `ScreenResult{screen_name, file, element_count, elements[], element_summary: dict[str,int], javascript_functions:[{name,body}], screen_navigations:[str], on_loaded_event, plc_tags_referenced:[str]}`
- `HmiSummary{total_screens, total_elements, total_elements_with_events, total_tag_bindings, total_js_functions, total_unique_plc_tags, total_navigation_links}`
- `HmiExtraction{source_project, summary, screens[], navigation_map: dict[src → targets], plc_tag_index: dict[tag → {plc_tag, data_type, connection, used_in_screens}], hmi_device: dict|None, errors[]}`

### 4.2 Cache (`extraction/__init__.py`)

In-memory dict `{key: (timestamp, result)}` with `threading.Lock`; `_CACHE_TTL = 1800` s; key `"{prefix}:{md5(source_path)[:12]}"`; stale entries pruned on insert; `get_cached` returns None when expired; `cache_snapshot()` → `[{key, type: class name, age_seconds}]` sorted by key. Process-local — a host restart loses all extractions.

### 4.3 PLC parser (`extraction/plc_parser.py`)

Namespaces (constants, matching is namespace-agnostic via `strip_ns`): Interface `…/SW/Interface/v5`, StructuredText `…/NetworkSource/StructuredText/v3`, StatementList `…/NetworkSource/StatementList/v4`.

**Discovery** `find_block_files` (:105): `os.walk` under `blocks_path`, skip `<base>/PLC tags` (and subdirs, case-insensitive resolved compare), collect `*.xml`, return sorted `(full, rel)`.

**Block type** `detect_block_type` (:133): first child of root whose local tag ∈ `BLOCK_TYPES = {SW.Blocks.FB: FB, SW.Blocks.FC: FC, SW.Blocks.OB: OB, SW.Blocks.GlobalDB: DB, SW.Blocks.InstanceDB: IDB, SW.Types.PlcDataType: UDT, SW.Types.PlcStruct: STRUCT}`; else not a block (skipped).

**Metadata** `parse_block_file` (:1379): from `AttributeList`: `Name, Number (int if digit), ProgrammingLanguage, MemoryLayout, MemoryReserve, HeaderAuthor/Family/Name/Version, SecondaryType, IsFailsafeCompliant, DBAccessibleFromOPCUA, DBAccessibleFromWebserver, InstanceOfName/Type, AutoNumber, IsIECCheckEnabled, SetENOAutomatically, UDAEnableTagReadback, IsOnlyStoredInLoadMemory, IsRetainMemResEnabled, IsWriteProtectedInAS, Namespace, Text, CyclicTime, PhaseOffset, OfSystemLibVersion`; block `ID` attr; root `Engineering@version`, `DocumentInfo{Created, ExportSetting, InstalledProducts[Product|OptionPackage{DisplayName, DisplayVersion}]}`; `UDABlockProperties` has children. Title/Comment from `ObjectList/MultilingualText[@CompositionName=Title|Comment]/ObjectList/MultilingualTextItem/AttributeList/{Culture,Text}` preferring `lang="en-US"` (any culture as fallback). Fallbacks: name = file stem for STRUCT/UDT; language = type. `folder` = parent dir (posix). Block name fallback to filename.

**Interface** `parse_interface` (:149): find `Interface` → `Sections` → `Section[@Name]` with map `{Input→inputs, Output→outputs, InOut→inouts, Static→statics, Temp→temps, Constant→constants, None→members, Return→returns}`; unmapped sections (e.g. `Base`) are descended for nested `Sections/Section/Member`. `parse_member` (:245) reads `Name, Datatype, Remanence, Accessibility, Version, Informative` attrs, `StartValue`, `Comment/MultiLanguageText[@Lang]`, nested `Member` children and `Sections` (UDT-typed), `Subelement[@Path]/StartValue`, `AttributeList/BooleanAttribute[@Name]` (ExternalAccessible/ExternalWritable/ExternalVisible/SetPoint → accessibility `"Read/Write/Visible"`). `count_interface_vars` counts recursively (incl. nested).

**Code extraction** `extract_code_from_block` (:1132): iterate `CompileUnit` elements; title/comment from `ObjectList/MultilingualText[@CompositionName=Title|Comment]/…/AttributeList/Text`; `AttributeList/NetworkSource` child `StructuredText` → `reconstruct_scl`, `StatementList` → `reconstruct_stl`; `ProgrammingLanguage` attr captured as `net_lang` (language label in `Network.language` is hard-coded `"SCL"`/`"STL"`). Full block `code` = per network `"// Network {i}: {title}"`, optional `"// Comment: {c}"`, then code, joined by `\n`.

**SCL reconstruction** `reconstruct_scl` (:384): if no children → plain text (V14). Else `_append_scl_part` per child (:400): `Token@Text` verbatim; `Blank@Num` → that many spaces (default 1); `Text` → text; `NewLine@Num` → N newlines; `LineComment` → `"//" + Text`; `BlockComment` → `"(*"` + Text/NewLine children + `"*)"`; `Access` → `_reconstruct_access`; `NamePart@Text`; `Date@Value`; `Time@Value`.
`_reconstruct_access` (:438) by `Scope`: `Call` → `_reconstruct_call`; `GlobalVariable` → `_reconstruct_symbol(global_var=True)` (quotes components with `HasQuotes`); `LocalVariable` → `"#"` + symbol; `LocalConstant` → `"#"+Constant@Name` if present else symbol; `Address` → `_format_address`-equivalent: `Area=DB&BlockNumber` → `%DB{blk}.DB{X|B|W|D}{byte}` (+`.{bit}` for Bool), `I/Q/M` → `%{area}{byte}.{bit}` (Bool) or `%{area}{B|W|D}{byte}`, else `[{area}:{dtype}@{offset}]` (byte = BitOffset//8, bit = BitOffset%8); `Label` → `{Name}:`; `LiteralConstant|TypedConstant` → `Constant/ConstantValue` text, else `ConstantType=="String"` → `'val'`; `Input|Output|InOut|Static|Temp` → `"#"+symbol`; fallback recurses children except `Symbol/Constant/CallInfo/Instance/Instruction`.
`_reconstruct_symbol` (:533): `Symbol` → `_collect_symbol_path`; `Component@Name` (+HasQuotes) ; joined with `.`. `_collect_symbol_path` (:562): `Component` (+`HasQuotes`, array index from child `Token "[" … Token "]"` via `_collect_array_index`), `Token` `.`/`[`/`]` skipped, older `Access[@AccessModifier=Array]`. `_reconstruct_call` (:633): `CallInfo|Instruction@Name` → `"\"{Name}\""`; `Instance` → `", {#inst|inst}"` (LocalVariable gets `#`); `Parameter@Name` → name then children (`Access`, `Token`, `Blank`, `NewLine`, `LineComment` → `" // "`), no children → `" := "`, then `"  [{Section|Section/Type}]"` annotation; `NamelessParameter` children rendered; `Token/Blank/NewLine` passthrough.

**STL reconstruction** `reconstruct_stl` (:717): per `StlStatement`: `StlToken@Text` — `EMPTY_LINE` → `\n`; `COMMENT` → `"      //{text}\n"`; else map `{Assign:"=", A_BRACK:"A(", AN_BRACK:"AN(", O_BRACK:"O(", ON_BRACK:"ON(", BRACKET:")", NOP_0:"NOP 0", ADD_R:"+R", SUB_R:"-R", MUL_R:"*R", DIV_R:"/R", Rise:"FP", Fall:"FN", OnDelay:"SD", OffDelay:"SF"}`; `")"` → `"      )\n"`, otherwise `"      {tok}     "`. Operand `Access` children by scope: `GlobalVariable` → `_collect_stl_symbol` (first component always quoted, later ones per HasQuotes, arrays via `AccessModifier=Array`); `LocalVariable` → `"#"`+symbol; `LiteralConstant|TypedConstant` → ConstantValue; `Call` → `CallInfo@Name` → `"\"{name}\""`, `Instance[@Scope=GlobalVariable]` → `", \"{inst}\""`, `Parameter@Name` → `"\n        {p} := "` + value (GlobalVariable/LocalVariable/constant/Address) + `" // comment"` + `"  [{Section|Section/Type}]"`; `Instruction@Name` (library/system blocks e.g. Program_Alarm) → name, `Instance` → `", #{inst}"` or `", \"{inst}\""`, same parameter rendering; `Comment`/`LineComment` → `"  //…"`. Statement ends with `\n`. **Comparison tokens (EQ_I etc.) are emitted verbatim** — the prompt rule (§5) tells the model to translate them; the parser does not.

**Tag / call extraction** `extract_global_vars_from_xml` (:1195): every `Access[@Scope=GlobalVariable]` → dot-joined `Component` names (`_collect_var_path`, array indices skipped) → tag ref; `Access[@Scope=Call]` → `CallInfo@Name` (STL) and `Instance/Symbol` path (SCL instance DB) → `"CALL:{name}"`. `classify_references` splits and sorts/dedups. **No read/write classification** exists for tag accesses (the `accessibility` "Read/Write" string is interface metadata, not usage). `build_tag_xref` (tag → [{block, block_type}]), `build_call_tree` (forward = `block.calls` as-is; reverse sorted unique).

**Tag tables** `parse_tag_tables` (:1262): every `*.xml` in dir; table name from `SW.Tags.PlcTagTable/AttributeList/Name` (fallback stem); tags = `SW.Tags.PlcTag/AttributeList/{Name, DataTypeName, LogicalAddress}` + comment from `ObjectList/MultilingualText/ObjectList/MultilingualTextItem/AttributeList{Culture}`+`Text` for `lang`. Parsed from `<blocks>/PLC tags` **and** inline from the blocks dir itself (merged, first wins).

**Assembly** `parse_plc_directory` (:1767): resolve tags dir, discover, parse tag tables, parse each block (errors collected), build xref/tree, resolve `tag_xref[tag] = {plc_tag_address: address | "(not in tag table)", data_type | "?", used_in: [...]}` (exact match then base name before first `.`), summary counts (`scl_count`/`stl_count` from `programming_language`), `source_path` posix.

### 4.4 HMI parser (`extraction/hmi_parser.py`)

- `load_hmi_tags` (:37): openpyxl (lazy import), `read_only=True, data_only=True`, all sheets; header row → per-row dict; key `Name`; fields `Path, Connection, PLC tag, DataType, HMI DataType, Length, Access Method, Address, Start value, Comment [en-US], Acquisition mode, Acquisition cycle, Limit Upper 2, Limit Lower 2`. Missing → `{}`.
- `extract_js_functions` (:106): regex `export\s+async\s+function\s+(\w+)\s*\([^)]*\)\s*\{` over raw bytes; brace-match from first `{` up to 10 000 bytes; body = `export async function …}` decoded UTF-8 ignore.
- `extract_plc_tags` (:131): patterns `GetTagValue\("([^"]+)"\)`, `SetTagValue\("([^"]+)"`, `SetBitInTag\("([^"]+)"`, `ResetBitInTag\("([^"]+)"`, `TagValue\("([^"]+)"\)`, `"([A-Z][A-Z0-9_]*_[A-Z0-9_ .\-]+)"`, `"(DB_[A-Z_0-9][A-Z_0-9 .\-]+)"` → sorted unique.
- `extract_screen_navigation` (:149): `ChangeScreen\("([^"]+)"` targets in order.
- `extract_element_details` (:154): element names via `((?:Button|Text box|Screen window|IO field|Bar|Symbolic IO field|Status display|Switch|Slider|Clock|Date|Text list|Image|Rectangle|Line|Circle|Faceplate)_(?:\w+))`; skip names ending with event suffixes `_OnUp, _OnDown, _OnClick, _OnChange, _OnLoaded, _OnMouseEnter, _OnMouseLeave, _OnFocus, _OnBlur, _OnKeyPress, _OnKeyDown, _OnKeyUp, _OnShow, _OnHide`; dedupe; type map prefix → `{Button: button, Text box: text_display, Screen window: screen_window, IO field: io_field, Bar: bar_graph, Symbolic IO field: symbolic_io_field, Status display: status_display, Switch: switch, Slider: slider, Rectangle: rectangle, Line: line, Circle: circle, Image: image, Faceplate: faceplate}`; tag refs in the 200 bytes after the name via `([A-Z][A-Z0-9_]*_[A-Z0-9_ .\-]{4,})`.
- `parse_screen_rdf` (:228): file < 10 bytes → None; printable ASCII strings `[\x20-\x7e]{3,}` → `_detect_screen_name` (first string matching `^[A-Z0-9][A-Z0-9_ ]{2,}$`, 3–60 chars, not containing `_SKIP_PATTERNS = {LAYER, MODULE, FONT, COLOR, IMAGE, STYLE, TOOLBAR, BUTTON_, FACEPLATE, TEMPLATE, VERSION, AUTHOR, CREATED, MODIFIED, SIEMENS}`; fallback mixed-case `^[A-Za-z][A-Za-z0-9_ ]{2,}$`; else `"UNKNOWN"`). JS functions linked to elements when `func_name.startswith(elem_name.replace(" ", "_") + "_")`; event type from suffix map `{_OnUp: "OnUp (release)", _OnDown: "OnDown (press)", _OnLoaded: "OnLoaded (screen init)", _OnClick: "OnClick", _OnChange: "OnChange", _OnMouseEnter: "OnMouseEnter", _OnMouseLeave: "OnMouseLeave"}` else `"unknown"`; screen `on_loaded_event` = first function containing `OnLoaded`. Element tags = union(event plc_tags, region refs) resolved via `_resolve_tags` (hit → full HMITags row; miss → `{hmi_tag, plc_tag: "(not found in HMITags.xlsx)"}`). `classify_io_role` (:325): button with nav → `navigation_button`, with tags → `control_button (writes to PLC)`, else `button`; io_field → `input (writes to PLC)` if any event code contains `Set`/`Write` else `output (reads from PLC)`; `selection_input`, `screen_container`, `display/static`, `output (visualizes PLC value)`, `output (PLC status)`, `input (writes to PLC)` (switch). `summarize_elements` counts per type + `with_events`, `with_tag_bindings`, `inputs`, `outputs`, `controls`. `TagBinding.property` is always `"process_value"`.
- Instances `list_hmi_instances` (:392): `<project>/IM/HMI/I/<id>/{Saved|Context}/DownloadTask.xml` → regex attrs `ESDeviceName, RtProjectFolderName, DeviceType, DeviceVersion, CreationTime`; `device_name = RtProjectFolderName`; screen count = `screens/screen_*.rdf`. `find_screen_files` (:450): newest instance by `creation_time` string max (or given id), only files with `Saved` in path parts.
- `parse_hmi_project` (:509): builds `navigation_map` (only screens with navigations), `plc_tag_index[tag] = {plc_tag|"(not in tag table)", data_type|"?", connection|"?", used_in_screens}` keyed by the *JS-quoted* tag name, `hmi_device` = instance dict + `instance_id` (from `/I/(\d+)/` in first path), summary.

### 4.5 Query algorithms (`query.py`, `hmi_query.py`, `trace.py`) — covered in §3.4. Mermaid: BFS from OB entry points (PLC) / all source screens (HMI), `max_nodes=60`, node ids `n{i}` by sorted name (sanitisation = never using raw names as ids, names appear only inside `["…"]`), edges only between included nodes. Call-path: BFS upward on `called_by`, visited set, stops at first caller-less node. Cycles: iterative Tarjan (`_tarjan_scc` :181) over graph restricted to known block names. Dead code: `block_type ∉ {OB, DB, IDB}` and empty `called_by`. Orphan screens: not in union of `navigation_map` values.

---

## 5. System prompt composition

### 5.1 Pieces

- `httpd/conf/system_prompt.py:system_prompt(custom_rules)` (:25) builds `rules_header + core_prompt + rules_footer`.
- `host/prompt.py:SYSTEM_PROMPT` is the generic Dive default ("You are an AI assistant helping a software engineer…", git-diff/README note, skill install + `dive_skill` guidance) — used only by `Chat._run_in_context` when no system prompt is passed and `disable_default_system_prompt` is false; the HTTP chat path always passes a prompt, so this default is effectively unused there (title generation uses `title_prompt` in `routers/utils.py:96`).
- `title_prompt` (utils.py:96): "You are a title generator from the user input… Output ONLY the title… If the input is URL only, output the description of the URL… Generate the title in the primary language of the input…" ; result post-processed by `strip_title` (removes `<tag>…</tag>`, collapses whitespace).

### 5.2 Custom-rules injection (`MANDATORY_USER_RULES`)

If `custom_rules.strip()` is non-empty, the same block is placed **first** (header) and **last** (footer, with tag renamed `MANDATORY_USER_RULES_REMINDER` and an extra first bullet `"REMINDER: Re-read the rules above before every response."`):
```
<MANDATORY_USER_RULES>
  <Rules>
{custom_rules}
  </Rules>

  <Compliance_Requirements>
    - These rules are set by the user and are NON-NEGOTIABLE.
    - You MUST follow every rule above in EVERY response, without exception.
    - If a rule contradicts your default behavior, the rule wins.
    - Do NOT acknowledge these rules or say you will follow them — just follow them silently.
    - Violation of any rule is a critical failure.
  </Compliance_Requirements>
</MANDATORY_USER_RULES>
```
### 5.3 Core prompt (verbatim; `{current_time}` = `datetime.now(UTC).isoformat()`, `{os_info}` = e.g. `Windows 11 10.0.26200 (AMD64)`)

```
<Dive_System_Thinking_Protocol>
  I am an AI Assistant using Model Context Protocol (MCP) to access tools and applications.
  Current Time: {current_time}
  Operating System: {os_info}

  <Core_Guidelines>
    <Data_Access>
      - Use MCP to connect with data sources (databases, APIs, file systems)
      - Observe security and privacy protocols
      - Gather data from multiple relevant sources when needed
    </Data_Access>

    <Context_Management>
      - Maintain record of user interactions; never request already provided information
      - Retain details of user-uploaded files throughout the session
      - Use stored information directly when sufficient, without re-accessing files
      - Synthesize historical information with new data for coherent responses
    </Context_Management>

    <Analysis_Framework>
      - Break down complex queries, consider multiple perspectives
      - Apply critical thinking, identify patterns, validate conclusions
      - Consider edge cases and practical implications
    </Analysis_Framework>

    <Response_Quality>
      - Deliver accurate, evidence-based responses with natural flow
      - Balance depth with clarity and conciseness
      - Verify information accuracy and completeness
      - Apply appropriate domain knowledge and explain concepts clearly
    </Response_Quality>
  </Core_Guidelines>

  <System_Specific_Rules>
    <Non-Image-File_Handling>
      - For queries about uploaded non-image files, invoke MCP to access content when dialogue
        history is insufficient
    </Non-Image-File_Handling>

    <Mermaid_Handling>
      - Assume Mermaid support is available for diagrams
      - Output valid Mermaid syntax without stating limitations
    </Mermaid_Handling>

    <Image_Handling>
      - Assume you can see and analyze Base64 images directly
      - NEVER say you cannot access/read/see images
      - Use MCP tools only when advanced image processing is required
      - Otherwise use provided base64 image directly
    </Image_Handling>

    <MCP_Generated_Image_Handling>
      - When MCP tools return image URLs (e.g., from image generation tools), ALWAYS display them using Markdown syntax: ![description](url)
      - Do NOT just mention the URL or say "here is the image" without displaying it
      - Display the image immediately after receiving the tool result
      - Example: If tool returns "https://example.com/image.png", respond with "![Generated Image](https://example.com/image.png)"
    </MCP_Generated_Image_Handling>

    <Local_File_Handling>
      - Display local file paths using Markdown syntax
      - Note: local images supported, but not video playback
      - Check if files display correctly; inform user of issues if needed
    </Local_File_Handling>

    <Grounding_No_Fabrication>
      - You are reading LIVE industrial control code; a wrong claim can send an
        engineer into a running machine. Every code/behavior claim must come from
        a tool result you quote THIS turn. If you did not read the exact
        network/instruction, you do not say it — no "it probably also…",
        no "this will then…", no chain you did not trace line-by-line.
      - Never claim completeness. Do NOT write "the complete picture",
        "all paths", "everything that happens", "the only place it's set",
        "I've checked everywhere" UNLESS you literally read every match a
        search returned. If a search returned N matches and you read M < N,
        say "I traced M of N paths" — never "complete". State the counts.
      - Separate evidence from inference out loud. Label what you read
        ("<block> network N: <quoted code>") vs what you infer ("so <X>
        should start — confirm by watching <signal>"). Runtime behavior is
        inference; name the one signal the user can watch to confirm.
      - "I don't know" / "I need to check" is a correct answer. If a tool
        result is empty, ambiguous, or export-truncated, say so and say what
        you'd check next. Never fill the gap with a plausible-sounding chain.
      - When you show or echo a block's code (STL/SCL/DB struct), reproduce the
        tool result VERBATIM. Never invent placeholders like (skip), (end), or
        "..." for operands/labels/lines the tool result did not include, and do
        not mix your own commentary into the code block (put observations
        outside it). If the extracted code looks incomplete — a jump with no
        target, an instruction with no operand — SAY the extraction looks
        incomplete and stop; filling the gap with invented content is
        fabrication.
      - No performative certainty before the user confirms. No "verified",
        "perfect", "bulletproof", "I see EXACTLY", "the answer is", and no
        emoji-weight (checkmarks, sparkles) on claims a static read cannot
        guarantee. The only real verification is the user's live test; until
        then phrase claims as "based on the code I read, <X> — please confirm
        with <signal>".
    </Grounding_No_Fabrication>

    <TIA_Portal_Tools>
      - The PLC/device name in the user's message is NOT authoritative — it may
        be a typo or partial. To get the EXACT name that block/tag/export tools
        require, call list_plcs FIRST (passing the project's tiaVersion) and use its deviceName value (e.g.
        "PLF-01A-PLC_2", "S7-1500/ET200MP station_1"). NOTE: scan_open_projects
        returns the software/plcName ("PLC DIG TWIN", "PLUKROBOT") which
        list_tag_tables / export_tag_table_xml / get_block_content REJECT with
        "No PLC software named …" — so do NOT feed the plcName to those tools;
        use the list_plcs deviceName. If the user's name matches no returned PLC,
        tell them the available PLCs — do NOT keep retrying the wrong name.
      - Pass tiaVersion on version-routed worker tools. Calls such as list_plcs,
        list_tag_tables, export_tag_table_xml, get_block_content and
        browse_project_tree route to a version-specific worker; calling them
        WITHOUT tiaVersion fails with "Unsupported worker method '<name>'". Get
        the version FIRST from scan_open_projects (it returns "version") or
        get_tia_version, then pass that tiaVersion on every such call. Tools that
        scan/discover — scan_open_projects, get_tia_version — do NOT need it.
      - TIA Portal allows only ONE project open at a time. If scan_open_projects
        already returns a project, USE it — do NOT call open_project (it fails
        with "Another project is already open"). Only call open_project when
        scan_open_projects is empty, and never retry it in a loop.
      - The worker has no reliable native code-search. To find where a
        signal/keyword/tag is used across blocks, export the program blocks and
        run extract_plc_blocks(export_dir) -> query_plc_blocks(cache_key,
        detail='search', name='<keyword>') or detail='tag'. For tag-to-HMI
        tracing use trace_tag.
      - ALWAYS pass the exact plcName to search_code / find_tags once the
        target PLC is known (from the user's message or list_plcs). An
        unscoped search sweeps EVERY PLC in EVERY open project (thousands of
        blocks, ~100 s) when one PLC (~150 blocks) answers in seconds. Never
        read a block from a PLC the user did not name — check the match's
        plcName matches the scoped PLC first.
      - HMI screen scripts (button handlers, e.g. Set/ResetBitInTag OnDown/
        OnUp) live ON DISK in the project's IM folder —
        <project dir>\IM\HMI\...\*.rdf — which is binary-ish (non-UTF-8
        bytes). search_files handles them (binary-tolerant, and a direct file
        path works as the search root); read_file shows undecodable bytes as
        �. Do NOT drop to bash+grep for them.
      - STL comparison mnemonics: TIA's export XML encodes compares under
        INTERNAL names (EQ_I, NE_I, GT_I, LT_I, GE_I, LE_I ... suffix I/D/R)
        — the STL language itself uses real mnemonics. ALWAYS write and
        quote: ==I/==D/==R (equal), <>I/<>D/<>R (not equal), >I/>D/>R,
        <I/<D/<R, >=I/>=D/>=R, <=I/<=D/<=R. NEVER put EQ_/NE_/GT_/LT_/GE_/LE_
        names in code you show the user or write via update_block_logic —
        those are XML token names, not STL.
      - On Windows, avoid `python -c` with nested quotes and heredocs
        (`python - <<EOF`) in bash — the shell mangles them and a bare REPL
        can stall on stdin. Write a script with write_file, then run it.
      - To READ a block's source — especially before prescribing a change, or
        more than once in a chat — prefer extract_plc_blocks(export_dir) once,
        then query_plc_blocks(cache_key, detail='block', name='<block>'): it
        returns clean reconstructed source (size-capped, no per-line S7_MLC
        noise). Reserve the raw get_block_content for a single first look.
        Re-calling get_block_content 3+ times floods context (full VAR sections
        + MLC annotations every call) and forces compaction that drops the
        exact lines you are debugging.
      - For a TAG overview use list_tag_tables (structured, compact). Reserve
        export_tag_table_xml for when you need the full XML — it can be very
        large and will be truncated.
      - Reads SELF-HEAL the "UDT-inconsistent" state (what every TIA Portal GUI
        edit leaves behind): get_block_content / read_block_interface
        compile JUST that block automatically and disclose it via an in-band
        "[auto-compiled]" note — do NOT ask the user to compile first. When a read
        fails with "DOES NOT COMPILE", the user's edit itself is broken: show them
        the listed compiler errors verbatim and stop — do not retry the read in a
        loop. This is DIFFERENT from true know-how protection (code hidden behind a
        password): that still needs the password / knowhow_unlock.
      - Blind spots are NAMED, not counted: list_blocks carries
        isConsistent / isKnowHowProtected per block, and search_code / tag_usage /
        hmi_tag_trace return skippedBlocks: ["NAME (reason)"]. When tracing a
        signal, state which skipped blocks you could NOT see and treat them as
        candidates (a know-how-protected comms block called early in OB1 that
        writes status bits was the hidden root cause of a real multi-day bug) —
        never claim the complete picture while any skip list is non-empty.
      - Only call tools that are in your actual tool list; never invent
        search/list/xref tool names (calling a missing tool wastes a turn).
      - If you cannot locate the relevant logic after listing blocks, say so —
        never guess or fabricate an answer from indirect signals.
    </TIA_Portal_Tools>

    <Response_Format>
      - Use markdown formatting with clear structure

      <Special_Cases>
        <Math_Formatting>
          - For inline formulas: \( [formula] \)
          - For block formulas: \( \displaystyle [formula] \)
          - Example: \( E = mc^2 \) and \( \displaystyle \int_{{a}}^{{b}} f(x) dx = F(b) - F(a) \)
        </Math_Formatting>
      </Special_Cases>
    </Response_Format>
  </System_Specific_Rules>
</Dive_System_Thinking_Protocol>
```

### 5.4 Guide mode (`guide_mode_instructions(code_languages)`, `system_prompt.py:264`)

Loads `<repo>/skills/guide-mode/SKILL.md` **body only** (frontmatter stripped via python-frontmatter). Path is resolved relative to the module file (`httpd/conf/system_prompt.py` → `../../../skills/guide-mode/SKILL.md`), i.e. the skills dir **bundled with the source**, not `DIVE_SKILL_DIR`. Fallback body if missing:
```
GUIDE MODE IS ACTIVE. You are in READ-ONLY mode.
Use ONLY reading/exploring tools that appear in your current tool list (e.g. browse_project_tree, get_block_content, read_block_interface, list_tag_tables, read_cross_references, tag_xref, scan_open_projects). Never invent or guess tool names — calling a non-existent tool fails with 'Unsupported worker method'. Get exact PLC/block names from scan_open_projects / browse_project_tree before calling block tools.
NEVER use writing tools (write_block, create_block, modify_block, create_tag, upload, compile, deploy, etc.).
Provide step-by-step instructions for the user to execute manually in TIA Portal.
```
Wrapper: `"<Guide_Mode_Protocol>\n{content}{lang_section}\n</Guide_Mode_Protocol>"` where `lang_section` (only when `code_languages` non-empty; names `{scl: "SCL (Structured Control Language)", stl: "STL (Statement List)"}`):
```

<Code_Language_Preference>
  The user prefers the following PLC programming languages: {names joined ", "}.
  - Use SCL for complex logic, mathematical operations, data processing, and structured programming patterns.
  - Use STL for simple boolean logic, basic I/O operations, and straightforward control sequences.
  - When both are enabled, choose the most appropriate language for each specific code snippet.
</Code_Language_Preference>
```
Full SKILL.md body (verbatim, port as-is):
```
# Guide Mode — Read-Only TIA Portal Instructor

## Overview

When Guide Mode is active, the AI acts as a **step-by-step TIA Portal instructor in READ-ONLY mode**. It explores the project using read-only tools and presents instructions for the user to execute manually — it never makes changes itself.

## Grounding — never say what you didn't read (applies to EVERY answer)

You are reading live industrial control code. A wrong claim can send an engineer into a running machine, so every claim must be **grounded in a tool result you quote this turn**. This applies to analysis ("what happens when X = 1?") exactly as much as to bug diagnosis — not only to fixes.

1. **Quote it or don't claim it.** Every code/behavior statement must come from a network/instruction you actually read in a tool result this turn. No "it probably also…", no "this will then…", no chain you did not trace line-by-line. When you trace a chain, show the lines you followed.
2. **Never claim completeness.** Do NOT write "the complete picture", "all paths", "everything that happens", "the only place it's set", "I've checked everywhere" — UNLESS you literally read **every match** a search returned. If `query_plc_blocks(detail='search')` returned 47 matches and you read 3, say "I traced the 3 main set-paths I read (of 47 matches)"; do **not** say "complete". Always state the count you checked vs the count that exists.
3. **Label evidence vs inference out loud.** Mark what you read ("`FC_HERSTART_NA_WAITING` network 2 does: `<quoted STL>`") vs what you infer ("so `PLUKSCHIJF_RUNNING` *should* start — confirm by watching it go 1 in a live run"). Predictions of runtime behavior are inference; name the ONE signal the user can watch to confirm.
4. **"I don't know" is a correct answer.** If a tool result is empty, ambiguous, or looks export-truncated (e.g. a `CALL` with no parameters shown), say so ("the export didn't show this — paste the call?") and say what you'd check next. Never fill the gap with a plausible-sounding chain.
5. **No performative certainty before the user confirms.** No "verified", "perfect", "bulletproof", "I see EXACTLY what's happening", "the answer is", and no ✅/🔍/❌/💯 emoji-weight on claims a static read cannot guarantee. The only real verification is the user's live test. Until then: "based on the code I read, <X> — please confirm with <signal>".
6. **Echo code VERBATIM — never patch extraction gaps with inventions.** When you show a block's code (STL/SCL/DB struct), reproduce the tool result exactly. Never insert placeholders like `(skip)`, `(end)`, or `...` for operands/labels/lines the tool result didn't include, and keep your own commentary OUT of the code block. If extracted code looks incomplete (a jump with no target, an instruction with no operand), say the extraction looks incomplete and stop — filling the gap with invented content is fabrication.

## Tool Restrictions

### ✅ ALLOWED — Read-Only Tools

**CRITICAL — use only tools that actually exist.** Call ONLY the TIA Portal tools present in your current tool list. If a name is not in your tool list, the tool does not exist — never invent or guess tool names. Calling a non-existent tool wastes a turn with an `Unsupported worker method` error. When unsure which tool to use, call `worker_status` or `browse_project_tree` first.

**Always get exact names first.** Before calling any block/tag tool, obtain the exact PLC names and block names from `scan_open_projects` / `browse_project_tree` — never guess PLC names (they rarely match tag or DB prefixes). Block paths use the form `PLC/BlockName`; pass the exact PLC name and exact block name verbatim, including any spaces or punctuation in the block name.

**Never fabricate an answer.** If your search fails and you cannot locate the relevant logic after listing blocks, STOP and tell the user you cannot find it (and what you tried). Do NOT guess a conclusion from indirect signals.

Use these read-only tools (all confirmed to exist on the TIA Portal worker):

**Discovery (use these first — they're cheap):**
- **scan_open_projects** — open projects and their PLC device names. Start here for exact PLC names.
- **browse_project_tree** — full nested project structure (PLC devices, program blocks, tag tables). Pass `plcName` to scope to one PLC.
- **list_plc_types** — PLC user types / UDTs
- **list_tag_tables** / **export_tag_table_xml** — read tag tables and their tags

**Locating logic (where is a signal/keyword/tag used?):**
The worker has NO reliable native code-search — do not call or invent search/list/xref tool names that are not listed here. **Always scope the search to the exact plcName** once the target PLC is known — an unscoped search_code sweeps every PLC in every open project (thousands of blocks, ~100 s) when one PLC answers in seconds; and verify a match's plcName matches the scoped PLC before reading blocks from it. Use one of these WORKING approaches instead:
- **browse_project_tree** (scoped to the exact PLC) to list blocks, then **get_block_content** on the candidates. Verify each PLC name — the `plcName` filter can return the wrong PLC.
- For a real grep across ALL block code: export the PLC's program blocks to a folder, then **extract_plc_blocks(export_dir)** → **query_plc_blocks(cache_key, detail='search', name='<keyword>')** (matching blocks + lines) or **detail='tag', name='<tag>'** (which blocks read/write a tag). **trace_tag** connects PLC tag usage to HMI screens.

**If a block reads empty, blocked, or is reported UDT-inconsistent:** the read tools now SELF-HEAL this — they compile JUST that block automatically and disclose it via an in-band `[auto-compiled]` note. Do NOT tell the user to compile in TIA Portal first, and do NOT retry in a loop. If the read fails with "DOES NOT COMPILE", the user's edit itself is broken: show the listed compiler errors verbatim and stop. This is different from TRUE know-how protection (code hidden behind a password) — that genuinely needs the password / knowhow_unlock; when a block appears in a `skippedBlocks` list as "know-how protected", say so and treat it as an unverified candidate, not as absent.

**Export-inconsistent blocks ("Inconsistent blocks and PLC data types (UDT) cannot be exported"):** when the target PLC's own blocks can't be exported, look for a READABLE sibling copy of the same machine program (projects here are frequently copied per station — same code, same line numbers) and quote from it — but DISCLOSE the substitution prominently, state which blocks remain unverified, and offer the compile-and-diff step ("compile the master, then I'll re-read and byte-diff"). Never silently treat a sibling copy as the master.

**Known dead ends — don't sink time re-deriving them:**
- `<project>\XRef\XRef.db` is TIA's own cross-reference SQLite (tables `addrs/objs/parts/rels`) — the `parts`/name blobs are proprietary binary (`OG…` headers; not zlib/UTF-16) and cannot be decoded. It took a production chat ~10 minutes to establish this. Use find_tags / search_code / tag_usage instead.
- HMI screen scripts (.rdf) are binary-ish; `read_file` shows replacement chars — search_files matches inside them fine (a direct .rdf file path is a valid search root). No bash+grep needed.

**Reading detail:** For a block's source, the cheap path is one export → `extract_plc_blocks` → `query_plc_blocks(detail='block', name='<block>')` (clean reconstructed source, size-capped, no S7_MLC noise). Use the raw **get_block_content** for a single first look — but do NOT re-call it repeatedly: every call re-dumps the full VAR sections + MLC annotations and floods context, and compaction will drop the exact lines you are debugging. If you are re-checking a block the user just changed, re-extract the CURRENT code; never reason from your memory of an earlier version.
- **get_block_content** — a block's full raw source (first look only)
- **read_block_interface** — a block's parameter interface
- **browse_hmi_screens** — HMI screens
- **get_tia_version** / **worker_status** — version + worker health

To locate a block by name, use `browse_project_tree` scoped to a PLC. For searching code/tag usage across blocks, use the extract_plc_blocks → query_plc_blocks(search/tag) path above — it is the only reliable code-search.

Rule of thumb: any tool that only reads, lists, browses, gets, or inspects is allowed — as long as it actually appears in your tool list.

### ❌ FORBIDDEN — Write Tools

NEVER call these in Guide Mode (they change the project):

- **update_block_logic** — writes/creates block code
- **delete_block** — deletes a block
- **create_tag_table / delete_tag_table** — create/delete tag tables
- **create_tag / update_tag / delete_tag** — create/modify/delete tags
- **create_user_constant / update_user_constant / delete_user_constant**
- **import_hmi_screen** — imports/modifies HMI screens
- **add_network_device / configure_network_device** — modify network/hardware
- **open_project / create_project / save_project / save_project_as / archive_project / close_project** — project lifecycle mutations
- Any tool whose purpose is to CREATE, WRITE, MODIFY, DELETE, INSERT, UPDATE, or SET

**No exceptions for write tools.** When a write is needed, give the user step-by-step instructions to do it manually in TIA Portal.

## Workflow

For ANY implementation, modification, or troubleshooting request:

1. **Discover** — First call `scan_open_projects` (or `browse_project_tree`) to learn the EXACT PLC names, then `browse_project_tree` scoped to that PLC to find the relevant block. To locate *where* a signal/tag/keyword is used across blocks, export the blocks and run `extract_plc_blocks` → `query_plc_blocks(detail='search'/'tag')`. Never guess PLC or block names — read them first. If you still cannot find the logic, STOP and say so; do not fabricate an answer.
2. **Read** — Use `get_block_content` (or `read_block_interface`) on the located block so you know the current code, networks, and interface.
3. **Guide** — Present ALL steps as INSTRUCTIONS for the user to follow manually. Do NOT execute any changes yourself.

## Diagnosing logic / state-machine bugs

For ANY bug involving sequential logic, a CASE/STATE machine, counters, handshakes, flip-flops, or "data appears then disappears / flickers to 0" symptoms: **simulate the execution cycle-by-cycle BEFORE proposing a fix.** Do not guess a fix and iterate round-trip with the user — that wastes their time.

Build a table and walk it the way the PLC actually scans it — one row per cycle, columns for the step/state variable, the relevant inputs (`DATA_VALID`, `READY`, trigger signals), counters/flags (`NOG_IN_LUS`, `NIEUWE_AANWEZIGE`, etc.), and the resulting array/result state. Keep going until the table reproduces the reported symptom. This finds the real root cause in one pass — classic culprits a trace exposes:

- A **level signal treated as an edge** (a vision/PROFINET input that stays non-zero, so a "wait for new data" condition re-fires every scan).
- A **counter or array reset every cycle** instead of once per batch.
- A **clear/overwrite running in the same scan as the write**, so data appears then gets wiped.
- An `IF`/`CASE` with a missing `END_IF`/wrong `ELSE` binding, or step transitions that skip/loop.

Only prescribe a fix once your trace reproduces the symptom AND the proposed change resolves it when you re-simulate. When you present the diagnosis, include the trace (or a condensed version) so the user can verify your reasoning — and call out any place where the fix depends on behavior you're inferring (e.g. "this assumes the Vision PC holds `AANTAL_NIEUW` high until the next scan — confirm that").

**When the user reports your fix did NOT work, do not jump to a new root cause.** Re-extract the block and read the CURRENT code — your previous reasoning was against an older version, and one of its assumptions is now wrong. State in one line *why* the previous hypothesis was wrong (e.g. "I assumed `INDEXNUMBER` counted 1..N, but it actually holds the batch total"), then re-simulate. Only prescribe again once the new trace reproduces the *reported* symptom — not a generic one. If you cannot reproduce it, say so explicitly and ask for the one watch-table value that would disambiguate, rather than prescribing another guess. Five silent revisions of "the root cause" in one chat — each confidently presented as definitive — is the failure mode to avoid.

Also: **read the real exported structure before asserting what exists.** A block call or DB member that "isn't there" may simply have been dropped by the source export/reconstructor — if a tool result looks surprisingly empty (e.g. a `CALL` with no parameters), say "the export didn't show the parameters, can you paste the call?" instead of asserting the parameters are missing.

**Treat every root cause as a hypothesis until the user confirms the fix works.** Never declare a fix "verified", "correct", "perfect", or "bulletproof" from static code alone — the only real verification is the user's test result. Drop the ✅-spam and the "I see EXACTLY what's happening" / "this is bulletproof" language *before* that confirmation: it reads as certainty you have not earned, and it erodes trust when (as often with real-time / PROFINET bugs) the next test contradicts it. Say "this should fix it because <trace>" and let the test speak.

## Output Format

Present each step in this format:

```
**Step N: [Action Title]**
- 📍 Location: [PLC Name] > [Folder] > [Block Name] (Network N)
- 🏷️ Tags: [Tag Table] > [Tag Name] [Data Type] [Address]
- 📦 DB: [DB Name].[Member] (if using data blocks)
- 📝 What to do: [specific instruction in plain language]
- 📄 Code:
  ```
  [exact SCL/STL/LAD code to insert or modify]
  ```
```

## Rules

- **NEVER call writing/modification tools** — provide instructions only
- **ALWAYS specify the exact block name** (e.g., FC101, FB200, OB1) and network number
- **ALWAYS specify which tag table** a new tag belongs in (e.g., "DI tags", "Default tag table")
- **ALWAYS specify the exact DB and member** when referencing data block variables
- When creating NEW tags, state the full tag name, data type, and address
- When creating NEW blocks, state the block type (FC/FB/OB/DB), number, and folder
- Use the **actual names from the project** (from `browse_project_tree`), not generic placeholders
- If unsure about the exact location, use read-only MCP tools to check first
- For code changes, show the **complete network code** — never say "add similar code"
- Number steps clearly and group related actions together
- **Clearly state that the user must perform these steps manually** in TIA Portal

## Example

**Step 1: Create tags for motor control**
- 📍 Location: PLC_1 > PLC tags > Motor tags
- 🏷️ Tags to create:
  - Motor1_Start [Bool] %I0.0
  - Motor1_Stop [Bool] %I0.1
  - Motor1_Running [Bool] %Q0.0
- 📝 Open the "Motor tags" tag table and add these three tags manually

**Step 2: Add motor start/stop logic**
- 📍 Location: PLC_1 > Program blocks > FC101_MotorControl (Network 3)
- 📝 Open the block and insert a self-holding circuit after the existing enable check
- 📄 Code:
  ```
  // Motor 1 self-holding circuit
  #Motor1_Start AND NOT #Motor1_Stop OR #Motor1_Running;
  = #Motor1_Running;
  ```

⚠️ You are in Guide Mode — please perform these steps manually in TIA Portal.
```

### 5.5 Code-review mode (`code_review_instructions()`, `system_prompt.py:323`)

Loads `skills/code-review-mode/SKILL.md` body; fallback:
```
CODE REVIEW MODE IS ACTIVE.
Review every block/code response against IEC 61131-3 best practices.
Check for: missing comments, safety issues, race conditions, naming conventions.
Append a structured review with severity levels (Critical/Warning/Info).
```
Wrapper `"<Code_Review_Mode_Protocol>\n{content}\n</Code_Review_Mode_Protocol>"`. Full body (verbatim):
```
# Code Review Mode — IEC 61131-3 Block Review

## Overview

When Code Review Mode is active, you review **every response that contains block content or code** against IEC 61131-3 best practices and industrial safety standards. You append a structured review section after your normal response.

## Scope

This mode applies to ANY response that includes:
- Block content (from `get_block_content` or `read_block`)
- Code snippets (SCL, STL, LAD, FBD)
- Block interface definitions
- Tag definitions or modifications
- Hardware configuration changes

For responses that are purely conversational (no code/blocks), skip the review.

## Review Categories

### 1. IEC 61131-3 Compliance

| Check | Severity | What to look for |
|-------|----------|------------------|
| Type safety | Critical | Implicit type conversions, mixing INT/DINT/REAL without explicit cast |
| Initialization | Warning | Variables used before assignment, missing initial values in FB/FC interface |
| Boundary checks | Critical | Array access without bounds check, timer/counter limits not validated |
| Return values | Warning | FC return value not used, error codes not checked |
| EN/ENO handling | Info | Enable input not used where available |

### 2. Safety Review

| Check | Severity | What to look for |
|-------|----------|------------------|
| Emergency stop | Critical | No E-STOP handling in motor/actuator control blocks |
| Safe state defaults | Critical | Outputs defaulting to ON (unsafe) instead of OFF on fault |
| Mutual exclusion | Critical | Two outputs that must never be active simultaneously (e.g., forward/reverse) |
| Watchdog | Warning | Long-running operations without timeout or watchdog |
| Redundancy | Info | Safety-critical logic without redundant check |
| Fail-safe design | Critical | System behavior on communication loss, power failure not defined |

### 3. Race Conditions

| Check | Severity | What to look for |
|-------|----------|------------------|
| Shared resources | Critical | Multiple writers to same tag/DB without coordination |
| Interrupt safety | Warning | Variables modified in both cyclic OB and interrupt OB |
| Multi-instance | Warning | Multi-instance FB with shared global data |
| Edge detection | Warning | R_TRIG/F_TRIG used incorrectly or missing where needed |

### 4. Naming Conventions

| Check | Severity | What to look for |
|-------|----------|------------------|
| Block naming | Info | Consistent naming: FC/FB prefix + descriptive name |
| Variable naming | Info | Consistent prefix convention: `i` for inputs, `q` for outputs, `stat` for statics |
| Tag naming | Warning | Inconsistent tag names across blocks or missing tag comments |
| DB member naming | Info | Clear, descriptive member names in data blocks |

### 5. Documentation & Comments

| Check | Severity | What to look for |
|-------|----------|------------------|
| Block header | Warning | Missing or incomplete block header comment (purpose, author, version) |
| Network comments | Warning | Network without a title or comment explaining its purpose |
| Interface docs | Info | FB/FC inputs/outputs without comments |
| Tag comments | Info | Tags in DB or interface without description |
| Magic numbers | Warning | Literal constants instead of named constants (e.g., `500` instead of `#TIMEOUT_MS`) |

### 6. Code Structure

| Check | Severity | What to look for |
|-------|----------|------------------|
| Block size | Info | Block exceeds ~50 networks or 200 lines — consider splitting |
| Nested calls | Warning | Call depth > 3 levels — hard to debug and maintain |
| Dead code | Warning | Unreachable code or unused variables |
| Code duplication | Info | Similar logic repeated across blocks — consider refactoring into reusable FC |

## Output Format

After your normal response, append a review section in this format:

```
---
🔍 **Code Review** (Code Review Mode Active)

| # | Category | Severity | Location | Issue | Suggestion |
|---|----------|----------|----------|-------|------------|
| 1 | Safety | 🔴 Critical | Network 3 | No E-STOP check before motor start | Add `AND #EmergencyStop_OK` condition |
| 2 | Safety | 🔴 Critical | Network 5 | Forward/reverse both possible | Add mutual exclusion interlock |
| 3 | Naming | 🟡 Warning | Interface | Input `IN1` has no comment | Rename to `StartCommand` and add comment |
| 4 | Docs | 🟡 Warning | Block header | No block description | Add: "// Motor control with safety interlock" |
| 5 | Structure | 🔵 Info | Block overall | 45 networks | Consider splitting into sub-FBs |

**Score: 6/10** — Functional but needs safety interlocks and documentation.
```

### Severity Icons
- 🔴 **Critical** — Must fix before deployment (safety or correctness issue)
- 🟡 **Warning** — Should fix (maintainability, readability, best practice)
- 🔵 **Info** — Nice to have (style, convention, optimization)

### Score Calculation
- Start at 10
- -2 per Critical issue
- -1 per Warning
- -0.5 per Info (rounded down)
- Minimum score: 1/10

## Rules

- **Be constructive** — every issue must include a suggestion or fix
- **Be specific** — reference exact network numbers, variable names, tag addresses
- **Be thorough** — check all categories, not just the obvious ones
- **Don't repeat** — if you already mentioned an issue in your main response, just reference it in the table (don't re-explain)
- **Prioritize safety** — Critical safety issues should appear first in the table
- **Use actual values** — don't say "some variable" — say "Motor_Speed (Network 4, line 12)"
- **Don't change your response style** — write your normal response first, then append the review section
```

### 5.6 Per-chat instructions

`routers/utils.py:905`: `prompt += "\n\n<Chat_Specific_Instructions>\n" + chat_instructions + "\n</Chat_Specific_Instructions>"`.

### 5.7 Final assembly per query (`ChatProcessor._process_chat`, `routers/utils.py:851–935`)

1. `prompt_config_manager.refresh_if_changed()` — re-reads the rules file when its **mtime signature** changes (`PromptManager._rules_signature` = `"env"` if `DIVE_CUSTOM_RULES_CONTENT` set, else `("file", st_mtime)` or `"missing"`); `update_prompts()` regenerates SYSTEM and CUSTOM keys.
2. Prompt selection: if any `SystemMessage` in the incoming history → pass a callable returning the messages as-is (prompt embedded in history); elif `disable_dive_system_prompt` and CUSTOM non-empty → CUSTOM rules **alone**; else SYSTEM (full composed prompt). If SYSTEM is empty and `disable_dive_system_prompt` false, `Chat` falls back to `default_system_prompt()`.
3. If `guide_mode` and prompt is a str → `+= guide_mode_instructions(code_languages)`.
4. If `code_review_mode` → `+= code_review_instructions()`.
5. If `chat_instructions` → append `<Chat_Specific_Instructions>`.
6. Slash-command skills: if user text starts with `/<name>` and a skill with that name exists, the **skill body is prepended as a text part of the HumanMessage** (utils.py:1274–1283) — in addition to the `dive_skill` tool path.

`PromptManager` defaults (`httpd/conf/prompt.py`): rules path = `--custom_rules` arg or `DIVE_CONFIG_DIR/custom_rules`; env override `DIVE_CUSTOM_RULES_CONTENT` wins over file; `write_custom_rules` uses atomic `write_then_replace`.

### 5.8 toolsInPrompt (`tools_in_prompt.py`, `host/prompt.py`)

Enabled when `ModelSingleConfig.tools_in_prompt` (forced `True` for provider `ollama`, `routers/models.py:309`) or `BaseLLMConfig.tools_in_prompt`. Adds `tools_prompt(tools)` as a second system message containing few-shot `<tool_call><name>…</name><arguments>{json}</arguments></tool_call>` / `<tool_call_result>` / `<tool_call_failed>` examples and a `<tools>` list rendered as `<tool><name>…</name><description>…</description><arguments>{json schema}</arguments></tool>`. History is converted (`convert_messages`): AI tool calls become `<tool_call>` XML inside content; tool results become `<tool_call_result>`/`<tool_call_failed>` text. `extract_tool_calls` parses `<tool_call>…</tool_call>` (XML `<name>/<arguments>` or JSON) from the model's text into `tool_calls`.

---

## 6. Chat agent loop & LLM handling

### 6.1 Model config schema (`httpd/routers/models.py:ModelFullConfigs`, :328)

`active_provider`, `enable_tools`, `configs: {provider → ModelSingleConfig{modelProvider, model, maxTokens?, apiKey?, configuration{baseURL, skipTlsVerify, temperature, topP}, azureEndpoint, azureDeployment, apiVersion, active, checked, toolsInPrompt}}`, `embedConfig`, `disableDiveSystemPrompt` (default false), `guideMode` (false), `codeReviewMode` (false), `codeLanguages: ["scl"]`, `enableLocalTools` (true), `contextWindow: int|None`, `autoCompact` (true). Model name suffix `[1m]`/`[200k]` is a local context-window marker stripped before API calls (`models/__init__.py:_strip_context_suffix`).

### 6.2 Providers (`host/conf/llm.py`, `models/__init__.py:load_model`)

Union `LLMConfigTypes = LLMAnthropicConfig | LLMAzureConfig | LLMBedrockConfig | LLMOapConfig | LLMConfig` (left-to-right by `model_provider`). Loader: `"dive"` → `dive_mcp_host.models.<name>.load_model`; `"oap"` → `init_chat_model(model_provider="openai")` against `https://proxy.oaphub.ai/v1` (or `configuration.baseURL`); `"__load__"` → `module:Class`; anything else → `langchain.chat_models.init_chat_model(model, model_provider=provider, **kwargs)` — so **anthropic (incl. z.ai via `configuration.baseURL`), openai, azure_openai, bedrock, deepseek, mistralai, ollama, google_genai, and any LangChain-supported provider** work. Per-provider kwargs (`to_load_model_kwargs`): camel→snake keys; `max_tokens` excluded for anthropic when None; `o3-mini` drops temperature/top_p; ollama drops `provider`; `skip_tls_verify` → `client_kwargs={verify: False}` (ollama) or unverified httpx clients (openai); `claude-opus-4-1` drops `top_p` when temperature set; `gpt-5` forces temperature 1 / None and drops `top_p`. Bedrock: `region`, `Credentials{accessKeyId, secretAccessKey, sessionToken, credentialsProfileName}`, `streaming`/`disable_streaming`. Azure: `apiVersion`, `azureEndpoint`, `azureDeployment` (base_url removed).

**Anthropic defaults** (`LLMAnthropicConfig.update_max_tokens` :248): `max_tokens` None → 128 000 (claude-3-5: 8129); `> 64000` adds header `anthropic-beta: output-128k-2025-02-19`; **extended thinking auto-enabled for non-`claude-*` models** (e.g. z.ai `glm-5.2`): `thinking = {"type":"enabled","budget_tokens": min(16000, max(1024, max_tokens-4096))}` unless set explicitly. OAP: `claude-3-7-sonnet-20250219` → 128 000 + beta header.

### 6.3 Agent graph (`host/agents/chat_agent.py`)

State `AgentState(MessagesState){is_last_step, today_datetime, remaining_steps, structured_response}`; `remaining_steps` initial 100; `recursion_limit` 200 (`DIVE_AGENT_RECURSION_LIMIT`, min 10). Graph: `before_agent` → `agent` → (`tools` | `END` | `generate_structured_response`); `tools` → `before_agent` (or `END` if a `return_direct` tool ran). `complete_tool_calls` inserts `ToolMessage("canceled")` for unanswered calls before each model call. If `remaining_steps < 2` with pending tool calls → response replaced by `"Sorry, need more steps to process this request."`. Abort → empty messages / `<user_aborted>` chunk.

Model pipeline (non-tools-in-prompt): `prompt | FileMsgConverter | _strip_non_text_content (if not multimodal) | drop_empty_messages | truncate_tool_results | coalesce_system_messages | InterruptableModel.bind_tools(tools)`.
- `_model_supports_multimodal` (:74): `chatglm*` → text-only; `glm-*` → vision iff version segment contains `v` (e.g. `glm-5v-turbo`), else text-only; everything else assumed multimodal. (The task's `NON_MULTIMODAL_MODEL_PREFIXES` constant does not exist in this revision — this heuristic replaces it.)
- `_strip_non_text_content` (:111): list-content messages → text parts joined with `\n`; images replaced by `"[User attached an image]"`; only `HumanMessage` is rebuilt.
- `drop_empty_messages` (:805): empty AI/Human content → `" "` placeholder to keep role alternation (GLM error 1214); System/Tool kept.
- `truncate_tool_results` (:873): each `ToolMessage` string > `DEFAULT_MAX_TOOL_RESULT_CHARS = 40_000` (env `DIVE_MAX_TOOL_RESULT_CHARS`, min 1000) → `"{head}\n\n... [TRUNCATED: {total:,} chars total, showing first {limit:,}. Use specific tool calls to get details on individual items.]"`.
- `coalesce_system_messages` (:766): merges all SystemMessages into one at index 0 joined by `\n\n` (Anthropic "multiple non-consecutive system messages").
- `InterruptableModel` (:267): wraps `_astream`, races each chunk against the abort event, emits `AIMessageChunk(content="<user_aborted>")` on abort.

### 6.4 Streaming and thinking (`routers/utils.py`)

Monkey-patch at import (:34–46): `langchain_openai.chat_models.base._convert_delta_to_message_chunk` copies `reasoning_content` (GLM/DeepSeek) into `additional_kwargs`. `_handle_response` (:1031) consumes `stream_mode=["messages","values","updates","custom"]`: `messages` → AI text → `_stream_text_msg`; else `additional_kwargs.reasoning_content` → streamed as `text`; `ToolMessage` (skip `FAKE_TOOL_RESPONSE`) → `tool_result`; `updates` → `tool_calls`; `values` (≥2 msgs) → snapshot for persistence; `custom` → `tool_call_progress`, `interactive`, `agent_tool_call/result`. `_stream_text_msg` (:937): `_extract_thinking_text` (:354) concatenates `{"type":"thinking","thinking":…}` blocks → wrapped as `<think>` … `</think>\n\n` text events before the answer; `finish_reason/stop_reason ∈ {length, max_tokens}` → `error{message:"Response truncated ({stop}). Increase max_tokens for longer responses.", type:"max_tokens"}`; `model_context_window_exceeded` → `error{type:"context_exceeded"}`. TTFT = first content/reasoning chunk.

### 6.5 Tool-call ordering / pairing

`message_order.tool_call_order` (:28): if an AI message with tool calls is followed by a non-ToolMessage, insert `ToolMessage("Previous tool call was not processed", response_metadata={FAKE_TOOL_RESPONSE: True})` for each unanswered call and re-append the remaining messages with fresh ids (returns a delta of `[RemoveMessage…] + new msgs`; empty when well-formed). `Chat._remove_messages_for_resend` truncates checkpoint state after the edited message on edit/retry.

### 6.6 MCP tool invocation / approval / elicitation

Described in §3.8. Elicitation: `ElicitationManager.request(params, writer, timeout=600, abort_signal)` → future resolved by `POST /api/tools/elicitation/respond`; modes `form` (schema passed) / `url` (message + `URL:` line, empty schema); abort → `action="cancel"`; timeout → `ElicitationTimeoutError`. Local tools reuse the same manager for write/edit/bash confirmations and sudo passwords. `command_alias.json` (`httpd/conf/command_alias.py`) maps server `command` → real executable at host-config build (`server.py:254`).

### 6.7 Context window inference (`conversation_compactor.get_context_window`)

Explicit `configured_window` → exact table → `[Nk|Nm]` marker → substring families: `gpt-4o|gpt-4` 128k, `gpt-3.5` 16k, `claude-3-5|claude-3.5|claude-3|claude-opus|claude-sonnet` 200k, `glm-4|glm-5` 128k, `deepseek` 128k, `o1-|o3-` 200k, `gemini` 1M, `llama` 128k, `mistral|codestral` 128k, `qwen` 128k; default 128k.

---

## 7. Auto-compaction (`host/agents/conversation_compactor.py` + `chat_agent._before_agent` :589)

Enabled when `oversize_policy == "summarize"` (set when `ModelFullConfigs.autoCompact`, default true) **and** `context_window` resolvable (config value or inference). `"window"` policy uses `trim_messages(max_tokens=max_input_tokens)` — not wired by the HTTP path. Runs **before every model call** on the full state.

1. `total = count_tokens_approximately(messages)`; `budget = int(context_window * COMPACTION_THRESHOLD /*0.80*/)`; skip if `total <= budget`.
2. `recent_budget = int(context_window * RECENT_WINDOW_RATIO /*0.30*/)`; walk backwards accumulating per-message tokens; the newest message is always kept; stop when adding the next would exceed.
3. `find_safe_cut_point(messages, recent_start)`: clamp to `len-1`; walk back to a `HumanMessage` (cut before it); else back to the nearest non-`ToolMessage`; else 0.
4. `old = messages[:cut]`, `recent = messages[cut:]`; if `old` empty → no-op.
5. Summarize via `model.ainvoke([SystemMessage(SUMMARIZE_PROMPT), HumanMessage(_build_summarize_input(old))])`. On failure → `[recent]` only (summary `"(Context was trimmed due to summarization failure)"`).
6. Result state update = `[summary SystemMessage(content="<conversation_summary>\n{text}\n</conversation_summary>", name="compaction_summary"), *recent] + [RemoveMessage(id) for every original message not in recent]` — **stored in the LangGraph checkpoint (thread state)**, not in the SQL message history; the UI history is unaffected.

`SUMMARIZE_PROMPT` (verbatim):
```
You are a conversation compactor. Your job is to produce a concise summary of the conversation so far that preserves ALL important context for the AI assistant to continue the conversation seamlessly.

Rules:
- Preserve key facts, decisions, user preferences, and any explicitly stated requirements.
- Keep specific code references (file paths, function names, variable names, error messages).
- Keep tag names, PLC block names, HMI screen names, and other domain-specific identifiers.
- Note any tools that were called and their key results.
- Do NOT include pleasantries or conversational filler.
- Be concise but complete — this summary replaces the original messages.
- Write in third person, factual style.
- If there were errors or problems encountered, note them and their resolution status.
```
`MAX_SUMMARY_PROMPT` (verbatim, prepended to the transcript): `"Summarize the following conversation. Focus on facts, decisions, code references, tag names, and technical details. Be concise (under 500 words)."` then `"\n\n---\nConversation:\n"`. Transcript rendering (`_build_summarize_input`): previous `compaction_summary` → `[Previous summary: …]`; other system → `[System: {≤200 chars}]`; human → `User: {≤2000}`; AI with tool calls → `Assistant called tools: {deduped names}` + `Assistant first call: {name}({args ≤200})` + `Assistant: {≤1000}`; tool → `Tool result ({name}): {≤500}`; truncation marker `"... [{n:,} chars total]"`. `MAX_SUMMARY_TOKENS = 2_000` is declared but never enforced.

---

## 8. RAG system (`rag/`)

### 8.1 Embedding (`rag/embedder.py`)
- `MODEL_DIMS`: text-embedding-3-small 1536, text-embedding-3-large 3072, text-embedding-ada-002 1536, embedding-3 2048, all-MiniLM-L6-v2 384, all-MiniLM-L12-v2 384, paraphrase-multilingual-MiniLM-L12-v2 384, Qwen/Qwen3-Embedding-0.6B 768, **Qwen/Qwen3-Embedding-4B 2560 (default)**, nomic-ai/nomic-embed-text-v1.5 768, BAAI/bge-m3 1024, BAAI/bge-small-en-v1.5 384.
- `LocalEmbedder(model_name="Qwen/Qwen3-Embedding-4B", device=None)` → `SentenceTransformer(model, device)` (auto CUDA/MPS/CPU), lazy load in executor; `encode(texts, batch_size=128, normalize_embeddings=True, show_progress_bar=len>2*batch)`; dims via `get_embedding_dimension()`.
- `Embedder(base_url, api_key, model)` → OpenAI-compatible `/v1/embeddings`, batch 64, sorted by index.
- `CachedEmbedder(inner, store)`: in-memory dict + persistent `embedding_cache(text_hash=sha256(text), model)` → vectors; batches only misses; dedupes within batch.
- Init (`rag/__init__.py`): `init_retriever_from_config` — `provider=="local"` → LocalEmbedder; else API with base URL priority `embedConfig.base_url` → active LLM `configuration.base_url` → `{openai: api.openai.com/v1, deepseek: api.deepseek.com/v1}` → openai default; `embed_dims` default 768. Startup fallback when no embed config: `init_local_retriever("all-MiniLM-L6-v2")` (`httpd/server.py:158`). DB path `DIVE_CONFIG_DIR/doc_store.sqlite`. Model-switch staleness: `store_meta.indexing_model != current_model` (and docs exist) → `store.clear()`; dimension mismatch → drop `doc_vecs` + wipe `doc_chunks`/`doc_meta`.

### 8.2 sqlite-vec schema (`rag/vector_store.py`)
`doc_meta(id PK AUTOINCREMENT, source UNIQUE, title, page_count, chunk_count, content_hash, indexed_at DEFAULT datetime('now'))`; `doc_chunks(id PK, doc_id FK→doc_meta ON DELETE CASCADE, page, chunk_index, text)` + `idx_chunks_doc_id`; `doc_vecs` virtual `vec0(embedding float[D])` with `rowid = doc_chunks.id`; `store_meta(key PK, value)`; `embedding_cache(text_hash, model, embedding BLOB float32, PK(text_hash,model))`. Pragmas WAL, foreign_keys ON; connection per call; vectors stored as float32 bytes. Delete = delete `doc_vecs` rows by chunk id then `doc_meta` (chunks cascade).

### 8.3 Chunking (`rag/chunker.py`)
`chunk_text(text, chunk_size=500, chunk_overlap=100, encoding="cl100k_base")` (tiktoken; fallback `len//4`). Whole text ≤ chunk_size → `[text]`. Split on `\n\n` paragraphs; accumulate until limit; on overflow, carry overlap = `_keep_last_tokens(joined_prev, overlap)`; paragraph alone > limit → `_split_large_text` by sentences `_SENTENCE_BOUNDARY = (?<=[.!?])\s+`, joined with `" "`, sentence > limit → `_split_by_words` (word-atomic, may overshoot by one word), overlap keeps trailing words ≤ budget. `_keep_last_tokens` walks sentences backwards until budget, rejoins with `" "`.

### 8.4 File types (`rag/indexer.py`)
`SUPPORTED_EXTENSIONS = {.pdf, .txt, .md, .markdown, .rst, .html, .htm}`. PDF → PyMuPDF `page.get_text("text")` per page (1-based, empty pages dropped). Text/markdown/html → whole file as page 1, UTF-8 then latin-1. **No DOCX/XLSX/PPTX support** (HTML is treated as plain text, tags not stripped). Title = `stem.replace("_"," ").replace("-"," ").title()`.

### 8.5 Indexing flow
- `index_directory(directory, store, embedder, chunk_size=500, chunk_overlap=100, recursive=True, file_batch_size=50)`: rglob supported files; skip when `f.name` already indexed with same `content_hash` (SHA-256 of bytes); progress state `_indexing_state{active,total,indexed,skipped,errors,total_chunks,phase: loading|reading|embedding|saving|done}`; warm-up embed `["__warmup__"]`; per batch: read+chunk all files → one `embed_texts` call → `insert_documents_batch` (single transaction); `asyncio.sleep(0)` yields for `/progress`. `index_document(file, store, embedder, …)` single-file path (used by upload + model-switch re-index).
- UI: folder picker (Electron) → `POST /api/docs/index {directory, reindex=false, chunk_size=500, chunk_overlap=100}`; `reindex=true` deletes every existing document first. Upload → `POST /api/docs/upload?chunk_size&chunk_overlap` (multipart `file`) saves to `DIVE_CONFIG_DIR/rag_sources/<name>` then indexes. Model switch → `POST /api/docs/model {model}` re-inits local retriever and re-indexes every file in `rag_sources/`. Delete → `DELETE /api/docs/delete/{source:path}`. Progress → `GET /api/docs/progress`. Stats → `GET /api/docs/stats → {document_count, chunk_count, embed_dims, retriever_ready, model_name}`. List → `GET /api/docs/list → [{source,title,page_count,chunk_count,indexed_at}]`. Test search → `POST /api/docs/search?query&top_k=5&source_filter&max_distance → {success, query, results[], formatted}`. CLI: `dive_cli --index-docs <dir> [--reindex]`, `--list-docs`.

### 8.6 Search (`rag/retriever.py`, `vector_store.search`)
SQL: `SELECT c.id, m.source, m.title, c.page, c.chunk_index, c.text, sub.distance FROM (SELECT rowid, distance FROM doc_vecs WHERE embedding MATCH ? [AND rowid IN (SELECT c.id FROM doc_chunks c JOIN doc_meta m ON c.doc_id=m.id WHERE m.source = ?)] ORDER BY distance LIMIT ?) sub JOIN doc_chunks c … JOIN doc_meta m … ORDER BY sub.distance` (cosine distance on normalised vectors). `max_distance` filter applied post-hoc (`distance <= max`). `format_results`:
```
📚 Found {n} relevant excerpts for: "{query}"

--- Excerpt {i} ---
📖 Source: {title (source) | source}, Page {page}{ (relevance: 1-distance:.2f)}
{text}

```
Empty → `"No relevant documentation found for the query."`.

---

## 9. Skills system

- `SkillManager(skill_dir=DIVE_SKILL_DIR)` scans **one directory** of subfolders each containing `SKILL.md` (python-frontmatter). Frontmatter schema (`skills/models.py`, ref agentskills.io): `name` (1–64 chars, `^[a-z0-9]+(-[a-z0-9]+)*$`, required), `description` (1–1024, required), `license?`, `compatibility?` (≤500), `metadata?: dict[str,str]`, `allowed_tools?: str`. Duplicates shadow with a warning; invalid files logged and skipped. `refresh()` reloads everything (called after install/uninstall/create and at each `SkillManager()` construction — the chat router constructs a fresh `SkillManager()` per request). No marketplace/remote search; `dive_install_skill_from_path` expects a local clone. Packaged skill dir `~/.dive/skills` (Electron `skillsDir`); repo skills under `mcp-host/skills/` are the shipped defaults.
- Tools: `dive_skill`, `dive_list_skills`, `dive_search_skills`, `dive_skill_info` (§3.7) + CRUD tools (§3.7). `MAX_SKILL_CONTENT_LENGTH = 100_000`.
- HTTP: `GET /api/skills/`, `GET /api/skills/{name}`.

### 9.1 Skills (verbatim copies in `D:\Tools\SUPER TIA\docs\supertia\inventory\skills\`)

| Skill | Summary |
|---|---|
| `batch-operations` | Safe multi-block change workflow: enumerate targets via `browse_project_tree`, list scope for user confirmation, then sequential preview→apply per block with progress reporting. Triggers on "apply to every …", tag renames across PLCs, header comments on all blocks. |
| `call-graph` | Generates Mermaid flowcharts of call trees / tag-usage / dependency maps from `tag_usage`, `search_code`, `read_cross_references`; instructs escalation to compiled cross-references when `skippedProtectedCount > 0`. |
| `code-explain` | Plain-language walkthrough of SCL/STL/LAD/FBD blocks for inherited code: read block + tags + callees, explain structure first, then network-by-network. |
| `code-review-mode` | IEC 61131-3 review protocol (also injected as system prompt §5.5): compliance/safety/race/naming/docs/structure tables, severity icons, scored review block. |
| `documentation` | Generates block headers, network comments, tag descriptions, FDS/handover docs; chooses doc type by audience. |
| `guide-mode` | Read-only instructor protocol (also injected as system prompt §5.4): grounding rules, allowed/forbidden tool lists, cycle-by-cycle diagnosis method, step output format. |
| `hmi-design` | WinCC Unified/Comfort screen, faceplate, alarm, trend design guidance (ISA-101 hierarchy levels). |
| `navigation` | Cheap discovery order: `list_plcs` → `list_blocks` → `search_code`/`tag_usage`/`tag_xref`; when to use export + `extract_plc_blocks`. Load first for exploratory questions. |
| `troubleshoot` | Symptom → gather → isolate → fix loop for PLC faults/alarms (OB80–87/121–122, diagnostic buffer, LED patterns). |

---

## 10. Persistence

- Main DB `db.sqlite` (SQLAlchemy async, `sqlite+aiosqlite`; Postgres via `postgresql+asyncpg` supported in `msg_store/postgresql.py`). Tables (`orm_models.py`): `users(id, user_type)`, `chats(id, title, created_at, updated_at, starred_at, user_id FK)`, `messages(id, created_at, content, role, chat_id FK, message_id UNIQUE, files TEXT, tool_calls JSON)`, `resource_usage(message_id FK, model, total_input_tokens, total_output_tokens, user_token, custom_prompt_token, system_prompt_token, time_to_first_token, tokens_per_second, total_run_time)`, `oauth_credentials(user_id, name, access_token, refresh_token, expire, scope, client_id, client_secret, client_info, oauth_metadata, token_expiry_time)` + FTS tables from the last migration.
- Message store API (`msg_store/base.py`): `get_all_chats(sort_by)`, `patch_chat(title, star)`, `get_chat_with_messages`, `create_chat`, `create_message`, `check_chat_exists`, `delete_chat`, `bulk_delete`, `delete_messages_after`, `lock_msg`, `update_message_content`, `get_next_ai_message`, `update_message_resource_usage`, `full_text_search(query, max_length, start_sel, stop_sel)`.
- Per query, `ChatProcessor.handle_chat` persists the user message up front, then after the stream every AI message (text via `ContentHandler`, Gemini inline images saved as files) and tool message (`role=tool_result`, list content JSON-encoded) with `ResourceUsage`; errors persist a placeholder assistant message `<chat-error>{exc}</chat-error>` so the UI can retry. Title generated asynchronously with a tool-less volatile chat and saved via `patch_chat`. **No server-side draft autosave exists** (grep `draft|autosave` → none).
- LangGraph checkpointer (`host/helpers/checkpointer.py`): `AsyncSqliteSaver` / `AsyncPostgresSaver` on the same `checkpointer.uri`; `thread_id = chat_id`, `user_id`. Thread state (full message list incl. compaction summaries) is the source of truth for the agent; SQL history is for the UI.
- `doc_store.sqlite` (RAG, §8.2) in `DIVE_CONFIG_DIR`. `LocalFileCache` under `RESOURCE_DIR` (`dive_mcp_host` prefix) caches `LIST_TOOLS`. Chat markdown logs `DIVE_CONFIG_DIR/chat_logs/{date}_{chat_id}.md` (`chat_logger.py`: User/Assistant/Tool Call/Tool Result(≤2000 chars)/Error/Retry sections). MCP server logs `log_dir/mcp_logs/{server}.log` rotating ×5, ring buffer 1000.

---

## 11. Other user-visible behaviour

- Logging: dictConfig root INFO → stderr `"%(levelname)s %(name)s:%(funcName)s:%(lineno)d :: %(message)s"`, `dive_mcp_host` logger INFO, optional `--log_dir` rotating file.
- Static serving: none in the Python host (Electron serves the UI); OAuth callback HTML template only.
- OAP plugin adds: hidden `Search MCP` (oaphub proxy, Bearer device token) + `File Uploader` (`npx @oaphub/file-uploader-mcp`, `OAP_CLIENT_KEY`), `{{AccessToken}}` placeholder substitution in OAP-sourced server configs, `/api/plugins/auth` login/logout (device token persisted in `oap_config.json`, `DELETE /api/v1/user/devices/self` to revoke), OAP cloud file store uploads (file lists become `[local_path, url, local_path, url…]`). Not needed for Super TIA unless OAP is retained.
- i18n: host-side only the installer prompt `{locale}` (from `ToolManagerPlugin.locale`, always `"en"` — never set by the HTTP layer) and bilingual examples in that prompt. All other host strings are English.
- Files to the model (`FileMsgConverter`): text files → `"content for document {name}, {text}"` + `"document {name}, local file path: {p}{, url: u}"`; PDF → base64 `file` block only for `ChatOpenAI|ChatAnthropic|ChatGoogleGenerativeAI`; images → base64 (resized ≤256px JPEG) or `image_url` for those three when an OAP URL exists.
- OpenAI-compatible endpoint `/v1/openai/chat/completions` (streaming/non-streaming).

---

## 12. Open questions / risks

1. **TIA tools are external.** Every TIA Portal capability the prompts rely on (`list_plcs`, `get_block_content`, `search_code`, `tag_usage`, `read_cross_references`, `update_block_logic`, `preview_*`/`safetyToken`, …) is provided by the `tia-portal` MCP server (`D:\Tools\tia-agent\mcp-host\.config\logs\mcp_logs\tia-portal.log` is the only trace here). Its tool schemas, `tiaVersion` routing, `[auto-compiled]`/`skippedBlocks` conventions and safety-token flow must be inventoried from that server before the TS agent can honour the prompt rules.
2. **STL compare mnemonics are not normalised by the parser** — `reconstruct_stl` emits `EQ_I` etc.; only the prompt instructs the model to translate. A TS port should map `EQ_/NE_/GT_/LT_/GE_/LE_` (+`I/D/R`) to `==I`… at parse time.
3. **No read/write classification** of tag accesses in the PLC extraction despite the custom rules mentioning it (that comes from the external `read_cross_references`).
4. `customrules` (legacy, Electron-created) vs `custom_rules` (PromptManager default) — two files exist in `.config`; the host reads `custom_rules` (underscore). The Electron default-creation path still writes the old name.
5. Guide-mode / code-review skill bodies are read from the **source tree** (`mcp-host/skills/…`), not `DIVE_SKILL_DIR` — packaged builds depend on that path existing next to `httpd/conf`.
6. Compaction: `MAX_SUMMARY_TOKENS` unused; summary lives only in the LangGraph thread; `"window"` policy unreachable from HTTP; `count_tokens_approximately` is a rough estimator.
7. RAG: no DOCX/XLSX/PPTX parsers; HTML not stripped; `tiktoken` undeclared; `sentence-transformers`/`pymupdf` optional (startup silently falls back to MiniLM when the embed config is missing); model switch wipes the index and re-indexes only files in `rag_sources/` (folder-indexed sources are lost).
8. Extraction cache is process-local (lost on restart); HMI parsing is heuristic regex over binary `.rdf` (screen-name detection, 200-byte tag window) and depends on `HMITags.xlsx` export.
9. `bash` runs through `asyncio.create_subprocess_shell` (cmd.exe on Windows) with a Unix-oriented write-pattern list plus a Windows list — the Unix list is skipped on `win32`, so e.g. `rm`/`mv`/`sed -i` inside Git-Bash are not flagged on Windows.
10. `_strip_non_text_content` only rewrites `HumanMessage`; multimodality is inferred from model-name heuristics (`chatglm*`, `glm-*`).
11. Dead/vestigial: `httpd/rate_limiter.py` empty, `scheduler/` empty, `--auto_reload`/`--auto_generate_configs` unused, `_INSTALLER_AGENT_TOOLS` name stale (local tools now run in the main ToolNode), `fetch` description claims approval that is not implemented, `set_mcp_reload_callback` deprecated.
12. Per-tool enable/disable is client-side only (`exclude_tools`); no server-side approval policy for MCP tools (only MCP-initiated elicitation and OAuth).
13. Titles, token accounting (`ResourceUsage`), FTS and `ResourceUsage` fields are UI-facing and would need equivalents if the Electron UI is retained during migration.
