import type { SessionHooks } from "@opencode/plugin/effect/session"
import { Effect, Layer, Types } from "effect"
import type { ToolHooks } from "@opencode/plugin/effect/tool"
import { Agent } from "@opencode/core/agent"
import { Location } from "@opencode/core/location"
import { Project } from "@opencode/core/project"
import { Global } from "@opencode/util/global"
import { SuperTiaPlugin } from "@opencode/core/plugin/supertia/index"
import { TIA_SERVER } from "@opencode/supertia/prompt"
import { AbsolutePath } from "@opencode/core/schema"
import { Skill } from "@opencode/core/skill"
import { Mcp } from "@opencode/core/mcp/index"
import { ServerConfig } from "@opencode/schema/mcp"
import { parse } from "jsonc-parser"
import fs from "node:fs/promises"
import os from "node:os"
import path from "node:path"
import { emptyMcp } from "../fixture/mcp"
import { host } from "./host"

/**
 * The host of Super Tia's plugin tests: the stubs the plugin registers things in, and `run`, which runs the
 * whole plugin against them with a worker that exists. `home`, `config`, `data` and `project` are folders under
 * the temp folder: `run` empties `home` and `data` first, so a test finds only what it and the plugin wrote.
 */
type SessionContextHook = (event: SessionHooks["context"]) => Effect.Effect<void>
type ToolBeforeHook = (event: ToolHooks["execute.before"]) => Effect.Effect<void>
type ToolAfterHook = (event: ToolHooks["execute.after"]) => Effect.Effect<void>

/** Where the stubs say the agents and skills of a list live. */
const workspace = { directory: AbsolutePath.make("/workspace") }

/** The stubs the Super Tia plugin registers things in. */
export function stubs(input: { configured?: ServerConfig; stored?: Record<string, unknown>; seedTools?: { id: string; name: string; options?: Record<string, unknown> }[] } = {}, folders: Area = area("project")) {
  const agents = new Map<string, Types.DeepMutable<Agent.Info>>()
  for (const id of ["build", "plan"]) {
    const info = Agent.Info.default(Agent.ID.make(id))
    agents.set(id, { ...info, permissions: [...info.permissions] })
  }
  const skills: Skill.Info[] = []
  const tools: { id?: string; name: string; options?: Record<string, unknown>; execute: (input: unknown, context: { sessionID: string }) => Effect.Effect<unknown> }[] = [
    // oxlint-disable-next-line typescript-eslint/no-unsafe-type-assertion
    ...(input.seedTools ?? []) as never,
  ]
  const servers = new Map<string, Types.DeepMutable<ServerConfig>>()
  if (input.configured) servers.set(TIA_SERVER, structuredClone(input.configured) as Types.DeepMutable<ServerConfig>)
  const storage = new Map<string, unknown>(Object.entries(input.stored ?? {}))
  const commands: string[] = []
  let contextHook: SessionContextHook | undefined
  let before: ToolBeforeHook | undefined
  let after: ToolAfterHook | undefined
  // oxlint-disable-next-line typescript-eslint/no-unsafe-type-assertion
  let rpc = undefined as Record<string, (input: never) => Effect.Effect<unknown>> | undefined
  const events: { name: string; payload: unknown }[] = []
  const ctx = host({
    agent: {
      get: (input) => Effect.succeed({ location: workspace, data: agents.get(input.agentID) ?? Agent.Info.default(input.agentID) }),
      list: () => Effect.succeed({ location: workspace, data: [...agents.values()] }),
      reload: () => Effect.void,
      transform: (callback) => {
        callback({
          list: () => [...agents.values()],
          get: (id) => agents.get(id),
          default: () => {},
          update: (id, update) => {
            const current = agents.get(id) ?? (Agent.Info.default(Agent.ID.make(id)) as Types.DeepMutable<Agent.Info>)
            if (!agents.has(id)) agents.set(id, current)
            update(current)
          },
          remove: (id) => {
            agents.delete(id)
          },
        })
        return Effect.succeed({ dispose: Effect.void })
      },
    },
    skill: {
      list: () => Effect.succeed({ location: workspace, data: skills }),
      transform: (callback) => {
        callback({
          list: () => skills as Types.DeepMutable<Skill.Info>[],
          get: () => undefined,
          add: (skill) => skills.push(skill),
          update: () => {},
          remove: () => {},
        })
        return Effect.succeed({ dispose: Effect.void })
      },
      reload: () => Effect.void,
    },
    tool: {
      list: () =>
        // Super Tia's own tools, as the RPC of the app finds them.
        // oxlint-disable-next-line typescript-eslint/no-unsafe-type-assertion
        Effect.succeed(tools as never),
      transform: (callback) => {
        callback({
          // oxlint-disable-next-line typescript-eslint/no-unsafe-type-assertion
          list: () => tools as never,
          // oxlint-disable-next-line typescript-eslint/no-unsafe-type-assertion
          get: () => undefined as never,
          namespace: () => {},
          add: (tool) => {
            // oxlint-disable-next-line typescript-eslint/no-unsafe-type-assertion
            tools.push({ ...tool, id: tool.name } as unknown as (typeof tools)[number])
          },
          update: (id, fn) => {
            // oxlint-disable-next-line typescript-eslint/no-unsafe-type-assertion
            const entry = tools.find((t) => (t as { id?: string }).id === id)
            if (entry) fn(entry as never)
          },
          remove: () => {},
        })
        return Effect.succeed({ dispose: Effect.void })
      },
      reload: () => Effect.void,
      hook: (name, callback) => {
        if (name === "execute.before") {
          // oxlint-disable-next-line typescript-eslint/no-unsafe-type-assertion
          before = callback as unknown as ToolBeforeHook
        }
        if (name === "execute.after") {
          // oxlint-disable-next-line typescript-eslint/no-unsafe-type-assertion
          after = callback as unknown as ToolAfterHook
        }
        return Effect.succeed({ dispose: Effect.void })
      },
    },
    mcp: {
      list: () =>
        Effect.succeed({
          location: workspace,
          data: [...servers].map(([name, config]) => ({
            name,
            status: { status: config.disabled ? "disabled" : "connected" } as Mcp.Status,
          })),
        }),
      transform: (callback) => {
        callback({
          list: () => [...servers],
          get: (name) => servers.get(name),
          set: (name, config) => servers.set(name, structuredClone(config) as Types.DeepMutable<ServerConfig>),
          update: () => {},
          remove: (name) => servers.delete(name),
        })
        return Effect.succeed({ dispose: Effect.void })
      },
      reload: () =>
        Effect.promise(async () => {
          // As the server does: the global configuration file is read again, and its servers are the ones there.
          const parsed = parse(await fs.readFile(path.join(folders.config, "supertia.json"), "utf8").catch(() => "{}"), [], {
            allowTrailingComma: true,
          }) as { mcp?: { servers?: Record<string, ServerConfig> } }
          for (const [name, server] of Object.entries(parsed.mcp?.servers ?? {}))
            servers.set(name, structuredClone(server) as Types.DeepMutable<ServerConfig>)
        }),
    },
    permission: {
      hook: () => Effect.succeed({ dispose: Effect.void }),
      list: () => Effect.die("unused permission.list"),
      get: () => Effect.die("unused permission.get"),
      reply: () => Effect.die("unused permission.reply"),
      assert: () => Effect.die("unused permission.assert"),
    },
    command: {
      list: () => Effect.die("unused command.list"),
      reload: () => Effect.void,
      transform: (callback) => {
        callback({
          add: (definition) => {
            commands.push(definition.name)
          },
        })
        return Effect.succeed({ dispose: Effect.void })
      },
    },
    session: {
      hook: (name, callback) => {
        if (name === "context") {
          // Hook names and callbacks are correlated, but TypeScript does not narrow this generic registration API.
          // oxlint-disable-next-line typescript-eslint/no-unsafe-type-assertion
          contextHook = callback as unknown as SessionContextHook
        }
        return Effect.succeed({ dispose: Effect.void })
      },
    },
    storage: {
      get: (key) => Effect.succeed(storage.get(key) as never),
      set: (key, value) =>
        Effect.sync(() => {
          storage.set(key, value)
        }),
      remove: (key) =>
        Effect.sync(() => {
          storage.delete(key)
        }),
      scan: () => Effect.die("unused storage.scan"),
    },
    // The RPC of the app: the handlers are kept, and every event the plugin publishes is listed.
    rpc: Object.assign(() => {
      throw new Error("unused rpc.client")
    }, {
      register: (_definition: unknown, handlers: unknown) => {
        // The handlers of Super Tia's RPC, as the app's TIA plugin calls them.
        // oxlint-disable-next-line typescript-eslint/no-unsafe-type-assertion
        rpc = handlers as Record<string, (input: never) => Effect.Effect<unknown>>
        return Effect.succeed({
          dispose: Effect.void,
          events: {
            emit: (name: string, payload: unknown) => {
              events.push({ name, payload })
              return Effect.void
            },
          },
        })
      },
    }),
  })

  // The worker as the MCP service shows it: every call is listed, and a test says what each tool answers.
  const workerCalls: { server: string; name: string; args?: Record<string, unknown>; sessionID?: string }[] = []
  let workerAnswer: (name: string) => string = () => "{}"
  // A tool the worker fails on, as the MCP service reports it; undefined when every tool answers.
  let workerFailure: { tool: string; message: string } | undefined
  const mcp = Layer.succeed(
    Mcp.Service,
    Mcp.Service.of({
      ...emptyMcp,
    callTool: (input: { server: string; name: string; args?: Record<string, unknown>; sessionID?: string }) => {
      workerCalls.push(input)
      if (workerFailure?.tool === input.name)
        return Effect.fail(new Mcp.ToolCallError({ server: Mcp.ServerName.make(input.server), tool: input.name, message: workerFailure.message }))
      return Effect.succeed({ isError: false, content: [{ type: "text" as const, text: workerAnswer(input.name) }] })
    },
    }),
  )
  return {
    agents,
    skills,
    tools,
    servers,
    storage,
    commands,
    mcp,
    workerCalls,
    answer: (by: (name: string) => string) => {
      workerAnswer = by
    },
    fail: (tool: string, message: string) => {
      workerFailure = { tool, message }
    },
    events,
    rpc: () => rpc,
    context: () => contextHook,
    before: () => before,
    after: () => after,
    ctx,
  }
}

/** A folder that holds a file with the worker's name, so that the setting finds a worker. */
export const fakeWorker = fs.mkdtemp(path.join(os.tmpdir(), "supertia-worker-")).then(async (folder) => {
  await fs.writeFile(path.join(folder, "SuperTia.McpServer.exe"), "not a real worker")
  return path.join(folder, "SuperTia.McpServer.exe")
})

export const project = path.resolve(os.tmpdir(), "supertia-project")

/** The folders one test file uses; every file gets its own, so files that run at the same time never meet. */
export type Area = { readonly home: string; readonly config: string; readonly data: string }

export function area(name: string): Area {
  const home = path.resolve(os.tmpdir(), `supertia-${name}-home`)
  return { home, config: path.join(home, ".config", "supertia"), data: path.resolve(os.tmpdir(), `supertia-${name}-data`) }
}

/** The default area, for a test file that has none of its own. */
export const place = area("project")

/** Empties a folder: what a test or the plugin wrote before is gone, the folder itself stays. */
export async function fresh(folder: string) {
  await fs.rm(folder, { recursive: true, force: true })
  await fs.mkdir(folder, { recursive: true })
}

/**
 * Runs the whole Super Tia plugin against the stubs, with a worker that exists, on fresh home and data folders
 * (kept with `fresh: false`, for a test that wrote something there first).
 */
export const run = Effect.fnUntraced(function* (
  input: Parameters<typeof stubs>[0] = {},
  options: { readonly fresh?: boolean; readonly area?: Area } = {},
) {
  const folders = options.area ?? place
  const s = stubs(input, folders)
  if (options.fresh !== false) {
    yield* Effect.promise(() => fresh(folders.home))
    yield* Effect.promise(() => fresh(folders.data))
  }
  const previous = process.env.SUPERTIA_WORKER
  process.env.SUPERTIA_WORKER = yield* Effect.promise(() => fakeWorker)
  try {
    yield* SuperTiaPlugin.Core.effect({
      ...s.ctx,
      location: new Location.Info({
        directory: AbsolutePath.make(project),
        project: { id: Project.ID.make("prj_supertia"), directory: AbsolutePath.make(project), canonical: AbsolutePath.make(project) },
      }),
    }).pipe(
      Effect.provideService(Global.Service, Global.Service.of({ ...Global.make(), ...folders })),
      Effect.provide(s.mcp),
    )
  } finally {
    if (previous === undefined) delete process.env.SUPERTIA_WORKER
    else process.env.SUPERTIA_WORKER = previous
  }
  return s
})
