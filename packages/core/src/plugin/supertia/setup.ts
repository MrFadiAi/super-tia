export * as SuperTiaSetupPlugin from "./setup.js"

import { ToolFailure } from "@opencode/ai/effect"
import type { Context } from "@opencode/plugin/effect/plugin"
import type { Imported } from "@opencode/supertia/import"
import { describeImport, importTiaAgent } from "@opencode/supertia/import"
import { MCP_PRESETS, SECRETS, glmPreset, mcpPreset, type GlmPreset } from "@opencode/supertia/presets"
import type { Mcp } from "@opencode/schema/mcp"
import { Effect, Schema } from "effect"
import { applyEdits, modify, parse } from "jsonc-parser"
import { existsSync } from "node:fs"
import { mkdir, readFile, writeFile } from "node:fs/promises"
import path from "node:path"
import { ruleFiles } from "./prompt.js"
import { KEYS, INITIAL, SuperTiaSettings } from "./settings.js"

const failure = (message: string, error?: unknown) => new ToolFailure({ message, error })

/** What a tool says when it refused; its own words, not the generic line for what went wrong otherwise. */
const refusal = (message: string) => Effect.fail(new ToolFailure({ message }))

/** A tool's effect: its own refusals stay as they are, anything else that fails gets the generic line. */
const tool = <A>(effect: Effect.Effect<A, unknown, never>, what: string) =>
  effect.pipe(
    Effect.mapError((error) => (Schema.is(ToolFailure)(error) ? error : failure(what, error))),
    Effect.catchDefect((defect) => failure(what, defect)),
  )

const text = (value: string) => ({ output: { text: value }, content: value })

/** A file's text; undefined when it is not there or cannot be read. */
const file = (name: string) => Effect.tryPromise(() => readFile(name, "utf8")).pipe(Effect.orElseSucceed(() => undefined))

const write = (name: string, content: string) =>
  Effect.tryPromise(async () => {
    await mkdir(path.dirname(name), { recursive: true })
    await writeFile(name, content, "utf8")
  })

// ------------------------------------------------------------------ the configuration file
// Everything a preset or the import adds is written to the global configuration file, where the settings pages
// and `supertia mcp add` put it too; the MCP servers are then read again (ctx.mcp.reload).

/** The files of the global configuration, in the order Super Tia reads them. */
export const CONFIG_FILES = ["supertia.json", "supertia.jsonc", "opencode.json", "opencode.jsonc"] as const

/** The global configuration file to write to: the first that exists, else supertia.json. */
export function configFile(config: string, exists: (name: string) => boolean = existsSync) {
  return CONFIG_FILES.map((name) => path.join(config, name)).find(exists) ?? path.join(config, CONFIG_FILES[0])
}

const FORMAT = { formattingOptions: { tabSize: 2, insertSpaces: true } }

/** The configuration read as JSON (comments allowed); an empty object when it is not one. */
const read = (configuration: string): Record<string, unknown> => {
  const parsed = parse(configuration, [], { allowTrailingComma: true }) as unknown
  return typeof parsed === "object" && parsed !== null ? (parsed as Record<string, unknown>) : {}
}

/** The names of the MCP servers the configuration file holds. */
export function mcpServers(configuration: string): string[] {
  const servers = read(configuration).mcp as { servers?: unknown } | undefined
  const named = servers?.servers
  return typeof named === "object" && named !== null ? Object.keys(named) : []
}

/** True when the configuration names the model in use. */
export function hasModel(configuration: string) {
  return typeof read(configuration).model === "string"
}

/** The configuration after `value` was put at the path (what was there at the path is replaced; comments stay). */
function put(configuration: string, at: readonly string[], value: unknown) {
  return applyEdits(configuration, modify(configuration, [...at], value, FORMAT))
}

/** The configuration after the MCP servers were added below `mcp.servers`; a server the file names already stays as it is. */
export function withMcpServers(configuration: string, servers: Readonly<Record<string, Mcp.ServerConfig>>): string {
  const known = new Set(mcpServers(configuration))
  let next = configuration
  for (const [name, config] of Object.entries(servers)) {
    if (!known.has(name)) next = put(next, ["mcp", "servers", name], config)
  }
  return next
}

/**
 * The configuration after a model's provider got its settings (the key, the address). The model in use is set only
 * when the configuration names none: what the user chose stays.
 */
export function withProvider(configuration: string, provider: string, settings: Readonly<Record<string, string>>, model: string) {
  let next = configuration
  for (const [key, value] of Object.entries(settings)) next = put(next, ["provider", provider, "settings", key], value)
  return hasModel(configuration) ? next : put(next, ["model"], model)
}

/** The configuration after a GLM preset was added: what the preset names below `provider.<id>`, and the model. */
export function withGlm(configuration: string, preset: GlmPreset) {
  let next = configuration
  for (const [key, value] of Object.entries(preset.config)) next = put(next, ["provider", preset.provider, key], value)
  return hasModel(configuration) ? next : put(next, ["model"], preset.model)
}

/** What of the presets the configuration already has: the MCP servers of the presets that are set up (the
 * configuration keeps them under `mcp.servers.<id>`), and whether a GLM provider of either road is there. Pure;
 * the caller reads the file. */
export function existingOf(configuration: string) {
  const parsed = read(configuration)
  const servers = ((parsed.mcp ?? {}) as Record<string, unknown>).servers as Record<string, unknown> | undefined
  const mcp = Object.keys(servers ?? {}).filter((id) => MCP_PRESETS.some((preset) => preset.id === id))
  const providers = (parsed.provider ?? {}) as Record<string, unknown>
  return {
    mcp,
    glmCatalogue: "zai" in providers,
    glmAnthropic: "zai-glm" in providers,
  }
}

/** The rules file after the instructions of TIA Agent came below what is there; the same text when they are in it already. */
export function withImportedRules(existing: string | undefined, imported: string): string {
  const own = existing ?? ""
  if (!imported || own.includes(imported)) return own
  const head = own.replace(/\s+$/, "")
  // An empty file gets the instructions alone; a file with rules gets them below a heading of their own.
  // The heading says where they came from, also in a file that was empty; no blank line comes first.
  return [head, "", "## From TIA Agent", "", imported.replace(/\s+$/, ""), ""].join("\n").replace(/^\n+/, "")
}

// ------------------------------------------------------------------ texts and places

/** What the presets are and what each one needs, for `tia_presets`. */
export function presetsText(): string {
  const lines = ["MCP server presets (add one with tia_add_preset):"]
  for (const preset of MCP_PRESETS)
    lines.push(
      `- ${preset.id}: ${preset.name}. ${preset.description}${preset.secret ? ` Needs: ${SECRETS[preset.secret].name}.` : " Needs nothing."}`,
    )
  lines.push(
    "Model presets:",
    "- glm: z.ai GLM-5.4 through the model catalogue: a million tokens of context, 128k output, thinking on. Needs: the z.ai API key.",
    "- glm-anthropic: the same models through z.ai's Anthropic-compatible endpoint, the way TIA Agent reached them. Needs: the z.ai API key.",
  )
  return lines.join("\n")
}

/** Where TIA Agent kept its settings, in the order they are tried. */
export function agentFolders(env: Readonly<Record<string, string | undefined>>, home: string): string[] {
  return [env.TIA_AGENT_CONFIG, "D:\\Tools\\tia-agent\\.config", path.join(home, "tia-agent", ".config"), path.join(home, ".config", "tia-agent")]
    .map((folder) => folder?.trim() ?? "")
    .filter((folder) => folder.length > 0)
}

const io = {
  readText: (name: string) => readFile(name, "utf8").catch(() => undefined),
  readJson: async (name: string) => JSON.parse(await readFile(name, "utf8")) as unknown,
}

/** TIA Agent's settings in the first of the folders that has them; undefined when none has. */
function agentSettings(folders: readonly string[]) {
  return Effect.gen(function* () {
    for (const folder of folders) {
      const found: Imported | undefined = yield* Effect.tryPromise(() => importTiaAgent(folder, io)).pipe(Effect.orElseSucceed(() => undefined))
      if (found?.found) return found
    }
    return undefined
  })
}

const noneFound = (folders: readonly string[], given: string | undefined) =>
  given
    ? `No settings of TIA Agent were found in ${given}.`
    : `TIA Agent's settings were not found. Looked in: ${folders.join(", ")}. Pass the folder (TIA Agent's .config) when it lies elsewhere.`

// ------------------------------------------------------------------ registration

const Text = Schema.Struct({ text: Schema.String })

/** Super Tia's setup tools: the presets, and the import of TIA Agent's settings. */
export const register = Effect.fn("SuperTia.setup")(function* (
  ctx: Context,
  options: { readonly config: string; readonly project: string; readonly home: string },
) {
  const folders = (given: string | undefined) => (given?.trim() ? [given.trim()] : agentFolders(process.env, options.home))

  /** Writes the MCP servers that neither the configuration file nor the running server has; says which are which. */
  const addServers = (servers: Readonly<Record<string, Mcp.ServerConfig>>) =>
    Effect.gen(function* () {
      const target = configFile(options.config)
      const current = (yield* file(target)) ?? "{\n}\n"
      const running = (yield* ctx.mcp.list()).data.map((server) => server.name)
      const known = new Set([...mcpServers(current), ...running])
      const added = Object.keys(servers).filter((name) => !known.has(name))
      if (added.length > 0) {
        yield* write(target, withMcpServers(current, servers))
        yield* ctx.mcp.reload()
      }
      return { added, kept: Object.keys(servers).filter((name) => known.has(name)) }
    })

  yield* ctx.tool.transform((editor) => {
    editor.add({
      name: "tia_presets",
      options: { codemode: false },
      description:
        "List Super Tia's presets: the MCP servers TIA Agent worked with (OAPHUB Search, Fetch and File Uploader; z.ai Web Search, Web Reader, zread and MCP Server) and the z.ai GLM model presets, with what each one needs. Read-only.",
      input: Schema.Struct({}),
      output: Text,
      execute: () => Effect.sync(() => text(presetsText())),
    })

    editor.add({
      name: "tia_add_preset",
      options: { codemode: false },
      description:
        "Add a preset from tia_presets: an MCP server (preset = its id, token = the access token or API key it needs) or a z.ai GLM model provider (preset = glm or glm-anthropic, token = the z.ai API key). Changes the configuration, so the user must have agreed and given the token or key. The model in use becomes GLM-5.4 with thinking only when no model was chosen yet.",
      input: Schema.Struct({ preset: Schema.String, token: Schema.optional(Schema.String) }),
      output: Text,
      execute: (input) =>
        Effect.gen(function* () {
          const preset = input.preset.trim().toLowerCase()
          const token = input.token?.trim()
          if (preset === "glm" || preset === "glm-anthropic") {
            if (!token) return yield* refusal(`The preset ${preset} needs the ${SECRETS["zai-key"].name} (token).`)
            const plan = glmPreset(token, preset === "glm" ? "catalogue" : "anthropic")
            const target = configFile(options.config)
            const current = (yield* file(target)) ?? "{\n}\n"
            yield* write(target, withGlm(current, plan))
            return text(
              [
                `Added the provider ${plan.provider} (${
                  preset === "glm" ? "z.ai GLM through the model catalogue" : "z.ai GLM through its Anthropic-compatible endpoint"
                }) to ${target}.`,
                hasModel(current) ? "The model in use was not changed." : `The model in use is now ${plan.model} (GLM-5.4 with thinking on).`,
                "Start a new session to use it; Settings > Providers shows the other GLM models.",
              ].join("\n"),
            )
          }

          const definition = MCP_PRESETS.find((item) => item.id === preset)
          if (!definition) return yield* refusal(`'${input.preset}' is no preset. ${presetsText()}`)
          const server = mcpPreset(preset, token && definition.secret ? { [definition.secret]: token } : {})
          if (!server) return yield* refusal(`The preset ${preset} needs the ${definition.secret ? SECRETS[definition.secret].name : "token"}.`)
          const result = yield* addServers({ [server.id]: server.config })
          return text(
            result.added.length
              ? `Added the MCP server ${server.id} to the configuration. Its tools are there once it connected; the MCP settings and tia_status show its state.`
              : `The MCP server ${server.id} exists already and was not changed.`,
          )
        }).pipe((effect) => tool(effect, "The preset could not be added")),
    })

    editor.add({
      name: "tia_import",
      options: { codemode: false },
      description:
        "Show what an import from TIA Agent would take over: the model with its key, the MCP servers with their tokens, the user's instructions, the default TIA Portal version and the Guide languages found in TIA Agent's settings folder. Shows no key or token and changes nothing. Take it over with tia_import_apply.",
      input: Schema.Struct({ folder: Schema.optional(Schema.String) }),
      output: Text,
      execute: (input) =>
        agentSettings(folders(input.folder)).pipe(
          Effect.map((found) => text(found ? describeImport(found) : noneFound(folders(input.folder), input.folder))),
          (effect) => tool(effect, "TIA Agent's settings could not be read"),
        ),
    })

    editor.add({
      name: "tia_import_apply",
      options: { codemode: false },
      description:
        "Take TIA Agent's settings over into Super Tia, after the user agreed with what tia_import showed: adds the MCP servers that are new (a server of the same name is not changed), the model's provider with its key (the model in use is set only when none was chosen), the user's instructions below the global rules, the default TIA Portal version and the Guide languages. Changes the configuration and the rules file.",
      input: Schema.Struct({ folder: Schema.optional(Schema.String), model: Schema.optional(Schema.Boolean), rules: Schema.optional(Schema.Boolean) }),
      output: Text,
      execute: (input) =>
        Effect.gen(function* () {
          const looked = folders(input.folder)
          const found = yield* agentSettings(looked)
          if (!found) return yield* refusal(noneFound(looked, input.folder))
          const lines: string[] = []

          // The MCP servers: the ones that are new.
          if (found.servers.length === 0) lines.push("MCP servers: none to take over.")
          else {
            const servers = yield* addServers(Object.fromEntries(found.servers.map((server) => [server.name, server.config])))
            lines.push(
              `MCP servers: ${servers.added.length ? `${servers.added.join(", ")} added` : "none added"}${
                servers.kept.length ? `; ${servers.kept.join(", ")} existed already and was not changed` : ""
              }.`,
            )
          }
          if (found.skipped.length) lines.push(`Left out: ${found.skipped.join("; ")}`)

          // The model: its provider with the key, in the global configuration.
          if ((input.model ?? true) && found.model) {
            const target = configFile(options.config)
            const current = (yield* file(target)) ?? "{\n}\n"
            const model = found.model
            const chosen = model.glm ? glmPreset(model.apiKey, model.glm).model : `${model.provider}/${model.model}`
            yield* write(
              target,
              model.glm
                ? withGlm(current, glmPreset(model.apiKey, model.glm))
                : withProvider(current, model.provider, { apiKey: model.apiKey, ...(model.baseURL ? { baseURL: model.baseURL } : {}) }, chosen),
            )
            lines.push(`Model: the key for ${model.model} is in ${target}; ${hasModel(current) ? "the model in use was not changed" : `the model in use is now ${chosen}`}.`)
          } else lines.push("Model: not taken over.")

          // The user's instructions, below the global rules.
          const rules = ruleFiles(options.config, options.project)[0]
          if ((input.rules ?? true) && found.rules) {
            const own = yield* file(rules)
            const next = withImportedRules(own, found.rules)
            if (next === own) lines.push(`Instructions: ${rules} holds them already.`)
            else {
              yield* write(rules, next)
              lines.push(`Instructions: added to ${rules}${own?.trim() ? ", below the rules that were there" : ""}.`)
            }
          } else lines.push("Instructions: none to add.")

          // The default TIA Portal version and the Guide languages.
          const settings = SuperTiaSettings.settings(yield* ctx.storage.get(KEYS.settings)) ?? INITIAL
          const next = SuperTiaSettings.Info.make({
            ...settings,
            ...(found.defaultVersion ? { defaultVersion: found.defaultVersion } : {}),
            ...(found.languages.length ? { languages: found.languages } : {}),
          })
          yield* ctx.storage.set(KEYS.settings, next)
          lines.push(
            `Default TIA Portal version: ${next.defaultVersion ? `V${next.defaultVersion}` : "none"}; Guide languages: ${next.languages.map((language) => language.toUpperCase()).join(", ")}.`,
          )
          return text(["Imported from TIA Agent.", ...lines].join("\n"))
        }).pipe((effect) => tool(effect, "The import failed")),
    })
  })
})
