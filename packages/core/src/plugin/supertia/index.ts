export * as SuperTiaPlugin from "./index.js"

import type { Context } from "@opencode/plugin/effect/plugin"
import { define } from "@opencode/plugin/effect/plugin"
import type { Plugin } from "@opencode/plugin/effect/plugin"
import { Scope } from "effect"
import { Global } from "@opencode/util/global"
import { Mcp } from "../../mcp/index.js"
import { Effect } from "effect"
import { SuperTiaAgentsPlugin } from "./agents.js"
import { SuperTiaCommandsPlugin } from "./commands.js"
import { SuperTiaDocsPlugin } from "./docs.js"
import { SuperTiaMcpPlugin } from "./mcp.js"
import { SuperTiaPromptPlugin } from "./prompt.js"
import { SuperTiaPolicyPlugin } from "./policy.js"
import { DEFAULT_POLICY, policy } from "@opencode/supertia/policy"
import { SuperTiaRpcPlugin } from "./rpc.js"
import { SuperTiaSkillsPlugin } from "./skills.js"
import { KEYS, INITIAL, SuperTiaSettings } from "./settings.js"
import { SuperTiaSetupPlugin } from "./setup.js"
import { SuperTiaToolsPlugin } from "./tools.js"

/** What the user set for Super Tia; the settings page of the app changes it while the server runs. */
export type Settings = SuperTiaSettings.Info

/**
 * Super Tia's TIA Portal integration inside the server: starts the worker as the MCP server
 * `tia-portal`, adds the Guide and Review agents, the nine skills, Super Tia's own tools (the binding of
 * the session, the documentation search, the presets and the import of TIA Agent) and commands, and puts its
 * instructions around OpenCode's prompt.
 */
export const Core = define({
  id: "supertia.core",
  effect: Effect.fn("SuperTia.plugin")(function* (ctx: Context) {
    const global = yield* Global.Service
    const settings: Settings = SuperTiaSettings.settings(yield* ctx.storage.get(KEYS.settings)) ?? INITIAL
    const policyConfig = policy(yield* ctx.storage.get(KEYS.policy)) ?? DEFAULT_POLICY
    const defaultVersion = () => settings.defaultVersion
    const worker = yield* SuperTiaMcpPlugin.register(ctx)
    yield* SuperTiaPolicyPlugin.register(ctx, policyConfig)
    yield* SuperTiaAgentsPlugin.register(ctx, settings.languages)
    yield* SuperTiaSkillsPlugin.register(ctx)
    yield* SuperTiaPromptPlugin.register(ctx, { defaultVersion })
    yield* SuperTiaToolsPlugin.register(ctx, {
      worker,
      project: ctx.location.directory,
      config: global.config,
      defaultVersion,
    })
    yield* SuperTiaCommandsPlugin.register(ctx)
    yield* SuperTiaSetupPlugin.register(ctx, { config: global.config, project: ctx.location.directory, home: global.home })
    const docs = yield* SuperTiaDocsPlugin.register(ctx, { data: global.data })
    yield* SuperTiaRpcPlugin.register(ctx, { worker, config: global.config, project: ctx.location.directory, docs })
  }),
})

/** The internal plugins Super Tia adds to the server, in the order they are registered. */
export const Plugins = [Core] as const satisfies readonly Plugin<Scope.Scope | Global.Service | Mcp.Service>[]

/** The names of the agents and tools Super Tia registers, for lists and tests. */
export const IDS = {
  plugin: "supertia.core",
  agents: ["guide", "review"] as const,
  tools: [
    "tia_status",
    "tia_bind",
    "tia_unbind",
    "skills",
    "tia_presets",
    "tia_add_preset",
    "tia_import",
    "tia_import_apply",
    "search_docs",
    "list_indexed_docs",
    "index_docs",
  ] as const,
  commands: ["tia-scan", "tia-guide", "tia-review", "tia-build", "tia-rollout", "tia-download"] as const,
}
