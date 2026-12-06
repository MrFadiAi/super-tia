// "Import from TIA Agent": what TIA Agent kept in its `.config` folder, read for Super Tia. Pure: everything is
// read through the functions given, so nothing of the user's files reaches a test.
//
// TIA Agent (the Electron app) kept its settings in `<its folder>\.config`:
//   model_config.json    the model in use (provider, model, key, address) and the modes
//   model_settings.json  every model the user added, per provider
//   mcp_config.json      its MCP servers with their tokens
//   customrules          the user's own instructions for the agent
//   custom_rules         written by the app from the TIA version and the devices of a chat (not the user's)
//   tia_default_version  the TIA Portal version the tools used

import type { Mcp } from "@opencode/schema/mcp"
import { glmEndpointOf, type GlmEndpoint } from "./presets.js"

/** Reading the folder; every function answers undefined or an empty list for what is not there. */
export type ImportIO = {
  readonly readText: (file: string) => Promise<string | undefined>
  readonly readJson: (file: string) => Promise<unknown>
}

/** A model provider of TIA Agent with the key the user gave for it. */
export type ImportedModel = {
  /** `anthropic`, `openai`, `azure`, `bedrock`, ...: as TIA Agent named it. */
  readonly provider: string
  readonly model: string
  readonly apiKey: string
  /** The address when the provider was reached through another one; z.ai's GLM came through the Anthropic protocol. */
  readonly baseURL?: string
  /** Set when the model is a GLM of z.ai. */
  readonly glm?: GlmEndpoint
}

export type Imported = {
  readonly folder: string
  /** True when the folder is TIA Agent's: `model_config.json` or `mcp_config.json` is there. */
  readonly found: boolean
  /** The model TIA Agent used. */
  readonly model?: ImportedModel
  /** Every model the user had added. */
  readonly models: readonly string[]
  /** The MCP servers as Super Tia configures them, under names of their own. */
  readonly servers: readonly { readonly name: string; readonly config: Mcp.ServerConfig; readonly was: string }[]
  /** What was left out, and why. */
  readonly skipped: readonly string[]
  /** The user's instructions, as text; empty when there were none. */
  readonly rules: string
  readonly defaultVersion?: number
  /** The PLC languages of Guide mode (SCL and STL). */
  readonly languages: readonly ("scl" | "stl")[]
}

/** A settings file as an object; an empty object when the file is missing, unreadable or no object. */
const json = async <T>(io: ImportIO, file: string): Promise<Partial<T>> => {
  const value = await io.readJson(file).catch(() => undefined)
  return typeof value === "object" && value !== null ? (value as Partial<T>) : {}
}

const text = (value: unknown) => (typeof value === "string" ? value.trim() : "")

/** The name of a server in Super Tia's configuration: small letters, digits and dashes. */
export function serverName(name: string) {
  const cleaned = name.normalize("NFKD").replace(/[^a-zA-Z0-9]+/g, "-").replace(/^-+|-+$/g, "").toLowerCase()
  return cleaned || "server"
}

/** One MCP server of TIA Agent as Super Tia takes it; a string when it is not taken. */
export function importedServer(name: string, server: unknown): { config: Mcp.ServerConfig } | string {
  if (typeof server !== "object" || server === null) return `${name}: no settings`
  const source = server as {
    transport?: unknown
    enabled?: unknown
    url?: unknown
    headers?: unknown
    command?: unknown
    args?: unknown
    env?: unknown
    extraData?: unknown
  }
  const name_ = name.trim().toLowerCase()
  if (name_ === "tia-portal" || name_.startsWith("tia-portal")) return "tia-portal: Super Tia starts its own worker"
  // The app's own hidden entries: the guest search and the file uploader belong to its OAPHUB account.
  const hidden = typeof source.extraData === "object" && source.extraData !== null && "hide" in source.extraData
  const transport = text(source.transport).toLowerCase()
  const enabled = source.enabled !== false
  const headers: Record<string, string> = {}
  if (typeof source.headers === "object" && source.headers !== null)
    for (const [key, value] of Object.entries(source.headers)) if (typeof value === "string") headers[key] = value

  if (transport === "stdio") {
    const command = text(source.command)
    if (!command) return `${name}: no command`
    const args = Array.isArray(source.args) ? source.args.filter((a): a is string => typeof a === "string") : []
    const environment: Record<string, string> = {}
    if (typeof source.env === "object" && source.env !== null)
      for (const [key, value] of Object.entries(source.env)) if (typeof value === "string") environment[key] = value
    // The version file was TIA Agent's way to choose the TIA Portal version.
    delete environment.TIA_VERSION_FILE
    return { config: { type: "local", command: [command, ...args], ...(Object.keys(environment).length ? { environment } : {}), ...(!enabled ? { disabled: true } : {}) } }
  }

  const url = text(source.url)
  if (!url) return `${name}: neither a command nor an address`
  if (hidden) return `${name}: one of TIA Agent's own hidden entries (the signed-in variant is imported)`
  return { config: { type: "remote", url, ...(Object.keys(headers).length ? { headers } : {}), ...(!enabled ? { disabled: true } : {}) } }
}

/** Reads TIA Agent's settings folder. Nothing is changed anywhere. */
export async function importTiaAgent(folder: string, io: ImportIO): Promise<Imported> {
  const modelConfig = await json<{
    activeProvider: string
    configs: Record<string, { modelProvider: string; model: string; apiKey: string; configuration?: { baseURL?: string } }>
    codeLanguages: string[]
  }>(io, `${folder}/model_config.json`)
  const settings = await json<{
    groups: { modelProvider: string; models: { model: string }[]; baseURL?: string }[]
  }>(io, `${folder}/model_settings.json`)
  const mcp = await json<{ mcpServers: Record<string, unknown> }>(io, `${folder}/mcp_config.json`)
  const version = await io.readText(`${folder}/tia_default_version`)
  const rules = (await io.readText(`${folder}/customrules`))?.trim() ?? ""

  const servers: Imported["servers"][number][] = []
  const skipped: string[] = []
  for (const [name, server] of Object.entries(mcp.mcpServers ?? {})) {
    const taken = importedServer(name, server)
    if (typeof taken === "string") skipped.push(taken)
    else servers.push({ name: serverName(name), config: taken.config, was: name })
  }

  // The model in use; without one (only the model list) the first GLM the user added.
  const active = modelConfig.configs?.[modelConfig.activeProvider ?? ""]
  const models = [...new Set([...(settings.groups ?? []).flatMap((group) => group.models.map((m) => m.model)), ...(active ? [active.model] : [])])].filter(
    (m) => m.length > 0,
  )
  let model: ImportedModel | undefined
  const baseURL = active?.configuration?.baseURL ? text(active.configuration.baseURL) : undefined
  const glm = glmEndpointOf(baseURL)
  if (active?.model && active.apiKey)
    model = {
      provider: text(active.modelProvider).toLowerCase(),
      model: text(active.model),
      apiKey: active.apiKey,
      ...(baseURL ? { baseURL } : {}),
      ...(glm ? { glm } : {}),
    }

  const defaultVersion = Number.parseInt((version ?? "").trim(), 10)
  return {
    folder,
    found: Object.keys(modelConfig).length > 0 || Object.keys(mcp).length > 0,
    ...(model ? { model } : {}),
    models,
    servers,
    skipped,
    // The instructions were written for TIA Agent; they are Super Tia's now.
    rules: rules.replace(/\bTIA Agent\b/g, "Super Tia"),
    ...(defaultVersion >= 10 && defaultVersion <= 99 ? { defaultVersion } : {}),
    languages: (modelConfig.codeLanguages ?? []).map((language) => text(language).toLowerCase()).filter((language) => language === "scl" || language === "stl"),
  }
}

/** What the import found, for the person who decides whether to take it over: no key, no token. */
export function describeImport(result: Imported) {
  if (!result.found) return `No settings of TIA Agent were found in ${result.folder}.`
  const lines = [`TIA Agent's settings in ${result.folder}:`]
  lines.push(
    result.model
      ? `Model: ${result.model.model} at ${result.model.provider}${result.model.baseURL ? ` (${result.model.baseURL})` : ""}, with its API key`
      : "Model: none in use",
  )
  if (result.models.length > 1) lines.push(`Other models: ${result.models.filter((m) => m !== result.model?.model).join(", ")}`)
  lines.push(
    result.servers.length
      ? `MCP servers: ${result.servers.map((server) => `${server.was} as ${server.name}`).join(", ")}`
      : "MCP servers: none to take over",
  )
  if (result.skipped.length) lines.push(`Left out: ${result.skipped.join("; ")}`)
  lines.push(result.rules ? `Instructions: ${result.rules.length} characters` : "Instructions: none")
  if (result.defaultVersion) lines.push(`Default TIA Portal version: V${result.defaultVersion}`)
  if (result.languages.length) lines.push(`Guide languages: ${result.languages.join(", ").toUpperCase()}`)
  return lines.join("\n")
}
