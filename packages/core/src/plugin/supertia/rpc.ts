export * as SuperTiaRpcPlugin from "./rpc.js"

import type { Context } from "@opencode/plugin/effect/plugin"
import { SETUP_WRITE_TOOLS } from "@opencode/supertia/agents"
import { TIA_SERVER, TIA_WRITE_TOOLS, MERGE_WRITE_TOOLS } from "@opencode/supertia/prompt"
import { MCP_PRESETS, SECRETS } from "@opencode/supertia/presets"
import type { WorkerLocation } from "@opencode/supertia/worker"
import { SessionMessage } from "@opencode/schema/session-message"
import { Supertia } from "@opencode/schema/supertia"
import { Cause, Effect } from "effect"
import { mkdir, readFile, writeFile } from "node:fs/promises"
import { Agent } from "../../agent.js"
import { Mcp } from "../../mcp/index.js"
import { Session } from "../../session.js"
import { Tool } from "../../tool.js"
import type { Docs } from "./docs.js"
import { IDS } from "./index.js"
import { ruleFiles, withVersion } from "./prompt.js"
import { configFile, existingOf } from "./setup.js"
import { KEYS, INITIAL, SuperTiaSettings } from "./settings.js"

/** The tools of the worker that write, by the name the RPC takes (without the server's prefix): the app may
 * call them only with the user's approval. */
const WORKER_WRITE_TOOLS: ReadonlySet<string> = new Set([...TIA_WRITE_TOOLS, ...MERGE_WRITE_TOOLS])


/** Whether a call writes, and so waits for the app to say that the user agreed: `download_plcs` only asks whether
 * the PLCs are ready when it has confirm = false; that reads. */
const writes = (input: { tool: string; args?: Record<string, unknown> }) =>
  WORKER_WRITE_TOOLS.has(input.tool) && !(input.tool === "download_plcs" && input.args?.confirm === false)

/** The error text of a refused call. */
const refused = (tool: string) =>
  `Error: ${tool} writes to TIA Portal, a PLC or HMI panel, or the configuration. Ask the user first, then call again with approve = true.`

/** The worker's tools that look at every TIA Portal version at once and take no version. */
const EVERY_VERSION: ReadonlySet<string> = new Set(["scan_open_projects", "get_tia_version", "worker_status", "doctor"])

/** The message of what went wrong in a cause. */
const messageOf = (cause: Cause.Cause<unknown>) => {
  const error = Cause.squash(cause)
  return error instanceof Error ? error.message : String(error)
}

/** A handler always answers what it promises; what fails in spite of that is a fault of the server, not of the app. */
const guarded =
  <A, I>(handler: (input: I) => Effect.Effect<A, unknown, never>): ((input: I) => Effect.Effect<A, never, never>) =>
  (input) =>
    handler(input).pipe(Effect.orDie)

const answer = (text: string) => ({ text })

type Call = { tool: string; args?: Record<string, unknown>; sessionID?: string; approve?: boolean }

/**
 * Super Tia's RPC for the TIA plugin of the app: the screens of the app read and act through the server plugin, as
 * the agent does through its tools. `tool` reaches the worker's tools; a tool that writes is refused without
 * `approve`, which the app gives only after the user answered its question.
 */
export const register = Effect.fn("SuperTia.rpc")(function* (
  ctx: Context,
  options: { readonly worker: WorkerLocation; readonly project: string; readonly config: string; readonly docs: Docs },
) {
  const mcp = yield* Mcp.Service
  // Read here, not where the module loads: index.ts, which lists the tools, loads this module.
  const own = new Set<string>(IDS.tools)

  const settings = () =>
    Effect.gen(function* () {
      const stored = yield* ctx.storage.get(KEYS.settings)
      return SuperTiaSettings.settings(stored) ?? INITIAL
    })

  /** Super Tia's own tool as the server registered it; undefined for any other name. */
  const ownTool = (name: string) =>
    own.has(name) ? Effect.map(ctx.tool.list(), (tools) => tools.find((tool) => tool.name === name)) : Effect.succeed(undefined)

  // The session the app names, as the server brands it; a session id that names none of the user's sessions
  // when the app names none, so a tool that stores per session never touches a user's binding. A malformed
  // id (not ses_...) is treated as no session instead of an opaque internal error from the branding.
  const session = (sessionID: string | undefined) =>
    Session.ID.make(/^ses_[A-Za-z0-9]+$/.test(sessionID ?? "") ? sessionID! : "ses_supertia_app")

  // An own tool is called as the server calls a tool for the build agent; nothing follows its progress here.
  const context = (sessionID: string | undefined): Tool.Context => ({
    sessionID: session(sessionID),
    agent: Agent.ID.make("build"),
    messageID: SessionMessage.ID.make("msg_supertia_app"),
    id: Tool.CallID.make("call_supertia_app"),
    progress: () => Effect.void,
    tool: { call: () => Effect.die("A tool of Super Tia's app does not call other tools") },
  })

  /**
   * The TIA Portal version a call of the app works with: the one it names, else that of the session's project, else
   * the default. As for the agent's calls, so the app and the agent read the same project when several TIA Portal
   * versions have one open. The tools that look at every version at once take none.
   */
  const versioned = (input: Call) =>
    Effect.gen(function* () {
      if (input.args?.tiaVersion !== undefined || EVERY_VERSION.has(input.tool)) return input.args ?? {}
      const bound = input.sessionID ? SuperTiaSettings.binding(yield* ctx.storage.get(KEYS.binding(input.sessionID))) : undefined
      // A session with no binding of its own works with the one the app remembers, until it is forgotten.
      const last = SuperTiaSettings.binding(yield* ctx.storage.get(KEYS.lastBinding))
      return withVersion(input.args ?? {}, bound?.tiaVersion ?? last?.tiaVersion ?? (yield* settings()).defaultVersion)
    })

  /** What a call answered; "Error: ..." when it was refused or failed, as the agent reads that too. */
  const call = (input: Call) =>
    Effect.gen(function* () {
      const tool = yield* ownTool(input.tool)
      if (!tool) {
        if (writes(input) && input.approve !== true) return refused(input.tool)
        const result = yield* mcp
          .callTool({
            server: TIA_SERVER,
            name: input.tool,
            args: (yield* versioned(input)) as Record<string, unknown>,
            sessionID: input.sessionID ? Session.ID.make(input.sessionID) : undefined,
          })
          .pipe(
            Effect.catchTags({
              "MCP.NotFoundError": (error) =>
                Effect.succeed({
                  isError: true,
                  content: [{ type: "text" as const, text: `MCP server "${error.server}" is not available` }],
                }),
              "MCP.ToolCallError": (error) => Effect.succeed({ isError: true, content: [{ type: "text" as const, text: error.message }] }),
            }),
          )
        const text = result.content.flatMap((part) => (part.type === "text" ? [part.text] : [])).join("\n").trim()
        return result.isError ? `Error: ${text || "The TIA Portal tool returned an error"}` : text
      }
      if (SETUP_WRITE_TOOLS.includes(input.tool as (typeof SETUP_WRITE_TOOLS)[number]) && input.approve !== true) return refused(input.tool)
      // What the tool refused or how it failed becomes the text.
      const result = yield* tool
        .execute(input.args ?? {}, context(input.sessionID))
        .pipe(Effect.map((value: Tool.Result) => ({ value })), Effect.catchCause((cause) => Effect.succeed({ failed: messageOf(cause) })))
      if ("failed" in result) return `Error: ${result.failed}`
      if (typeof result.value.content === "string") return result.value.content
      const output = result.value.output as { text?: string } | string | undefined
      return typeof output === "string" ? output : (output?.text ?? JSON.stringify(output))
    })

  // The handlers publish through the registration, which exists once they are registered.
  const events = { publish: (_what: { sessionID?: string }): Effect.Effect<void> => Effect.void }

  const rpc = yield* ctx.rpc
    .register(Supertia.Definition, {
      status: guarded((input: { sessionID?: string }) =>
        Effect.gen(function* () {
          const server = (yield* ctx.mcp.list()).data.find((item) => item.name === TIA_SERVER)
          return {
            worker: options.worker.found
              ? { found: true, server: options.worker.server }
              : { found: false, reason: options.worker.reason, searched: [...options.worker.searched] },
            ...(server
              ? {
                  server: {
                    name: server.name,
                    status: server.status.status,
                    ...("error" in server.status && server.status.error ? { error: server.status.error } : {}),
                  },
                }
              : {}),
            settings: yield* settings(),
            binding:
              (input.sessionID ? SuperTiaSettings.binding(yield* ctx.storage.get(KEYS.binding(input.sessionID))) : undefined)
              ?? SuperTiaSettings.binding(yield* ctx.storage.get(KEYS.lastBinding))
              ?? null,
          }
        }),
      ),
      tool: (input) => Effect.map(call(input), answer),
      settings: guarded((input: { settings: Supertia.Settings }) =>
        Effect.gen(function* () {
          yield* ctx.storage.set(KEYS.settings, input.settings)
          yield* events.publish({})
          return { settings: yield* settings() }
        }),
      ),
      binding: guarded((input: { sessionID: string; binding: Supertia.Binding | null; forget?: boolean }) =>
        Effect.gen(function* () {
          // A malformed id is refused like the branding of session() treats one, so a caller cannot reach a
          // reserved key: "binding:last" is the app's own memory, never a session's.
          if (!/^ses_[A-Za-z0-9]+$/.test(input.sessionID))
          {
            return yield* Effect.fail(new Error("The session id must look like ses_ plus letters and digits."))
          }
          // The app names the project and devices itself, so this path validates like tia_bind does:
          // a version that is not a TIA Portal version or an empty project name must be refused, or a
          // binding that the tools would reject sits in storage steering tool calls.
          if (input.binding && (input.binding.tiaVersion < 10 || input.binding.tiaVersion > 99 || !input.binding.project.trim()))
          {
            return yield* Effect.fail(new Error("The binding needs a TIA Portal version such as 16, 18 or 21 and a project name that is not empty."))
          }
          const key = KEYS.binding(input.sessionID)
          if (input.binding) {
            yield* ctx.storage.set(key, input.binding)
            // The binding becomes what the app remembers: new sessions continue with it, until forgotten.
            yield* ctx.storage.set(KEYS.lastBinding, input.binding)
          } else {
            yield* ctx.storage.remove(key)
            // forget is the "disconnect it" of the user: the memory goes too, so nothing steers new sessions.
            if (input.forget === true) yield* ctx.storage.remove(KEYS.lastBinding)
          }
          // A fresh binding (or none) is a new scope: a stale focus warning must never contradict it.
          yield* ctx.storage.remove(KEYS.focusNote(input.sessionID))
          yield* events.publish({ sessionID: input.sessionID })
          return {
            binding:
              (SuperTiaSettings.binding(yield* ctx.storage.get(key)) ?? (input.forget !== true ? SuperTiaSettings.binding(yield* ctx.storage.get(KEYS.lastBinding)) : undefined)) ?? null,
          }
        }),
      ),
      rules: guarded((input: { text?: string }) =>
        Effect.gen(function* () {
          const file = ruleFiles(options.config, options.project)[0]
          if (input.text !== undefined)
            yield* Effect.tryPromise(async () => {
              await mkdir(options.config, { recursive: true })
              await writeFile(file, input.text!, "utf8")
            })
          return { file, text: yield* Effect.tryPromise(() => readFile(file, "utf8")).pipe(Effect.orElseSucceed(() => "")) }
        }),
      ),
      presets: () =>
        Effect.gen(function* () {
          const file = configFile(options.config)
          const have = yield* Effect.tryPromise({
            try: () => readFile(file, "utf8"),
            catch: () => "",
          }).pipe(Effect.map((text) => existingOf(text)), Effect.orElseSucceed(() => ({ mcp: [] as string[], glmCatalogue: false, glmAnthropic: false })))
          return {
            mcp: MCP_PRESETS.map((preset) => ({
              id: preset.id,
              name: preset.name,
              description: preset.description,
              ...(preset.secret ? { secret: preset.secret } : {}),
              ...(have.mcp.includes(preset.id) ? { added: true } : {}),
            })),
            secrets: Object.entries(SECRETS).map(([id, secret]) => ({ id, name: secret.name, help: secret.help })),
            glm: { catalogue: have.glmCatalogue, anthropic: have.glmAnthropic },
          }
        }),
      // The app asked the user itself before these: adding a preset or taking settings over changes files.
      presetAdd: (input) =>
        call({ tool: "tia_add_preset", args: { preset: input.preset, token: input.token }, approve: true }).pipe(Effect.map(answer)),
      importPreview: (input) => call({ tool: "tia_import", args: input.folder ? { folder: input.folder } : {} }).pipe(Effect.map(answer)),
      importApply: (input) =>
        call({
          tool: "tia_import_apply",
          args: { ...(input.folder ? { folder: input.folder } : {}), model: input.model, rules: input.rules },
          approve: true,
        }).pipe(Effect.map(answer)),
      docsStatus: () =>
        options.docs.status().pipe(
          Effect.map((state) => ({ progress: state.progress, stats: state.stats, documents: state.documents, sources: [...state.sources] })),
          Effect.catchCause(() =>
            Effect.succeed({
              progress: { active: false, phase: "done", total: 0, indexed: 0, skipped: 0, errors: 0, chunks: 0 },
              stats: { documents: 0, chunks: 0, dims: 0, model: "", stale: false },
              documents: [],
              sources: [],
            }),
          ),
        ),
      docsIndex: (input) =>
        options.docs
          .start(input.paths, input.reindex === true)
          .pipe(Effect.map(answer), Effect.catchCause((cause) => Effect.succeed(answer(`Error: ${messageOf(cause)}`)))),
      docsSearch: (input) =>
        options.docs.search(input).pipe(
          Effect.map((result) => ({ text: result.text, hits: [...result.hits] })),
          Effect.catchCause((cause) => Effect.succeed({ text: `Error: ${messageOf(cause)}`, hits: [] })),
        ),
    })
    .pipe(Effect.orDie)

  events.publish = (what) => rpc.events.emit("changed", what).pipe(Effect.catchCause(() => Effect.void))
})
