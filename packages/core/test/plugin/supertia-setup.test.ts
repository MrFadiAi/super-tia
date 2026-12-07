import { describe, expect } from "bun:test"
import { parse } from "jsonc-parser"
import { Effect } from "effect"
import fs from "node:fs/promises"
import os from "node:os"
import path from "node:path"
import {
  SuperTiaSetupPlugin,
  agentFolders,
  configFile,
  hasModel,
  mcpServers,
  presetsText,
  withGlm,
  withImportedRules,
  withMcpServers,
  withProvider,
} from "@opencode/core/plugin/supertia/setup"
import { progressText, statsText, SuperTiaDocsPlugin } from "@opencode/core/plugin/supertia/docs"
import { SuperTiaSettings } from "@opencode/core/plugin/supertia/settings"
import { glmPreset } from "@opencode/supertia/presets"
import { it } from "../lib/effect"
import { area, project, run, stubs } from "./supertia-host"

/** This file's own folders. */
const place = area("setup")

/** A file's text. */
const read = (file: string) => Effect.tryPromise(() => fs.readFile(file, "utf8"))

type Server = { type: string; url?: string; headers?: Record<string, string>; command?: string[] }
type Stubs = ReturnType<typeof stubs>

/** Calls one of Super Tia's tools as the server does; the text it answers. */
const call = (s: Stubs, tool: string, input: Record<string, unknown>) =>
  Effect.map(
    // The stubs type the tool's effect loosely; a tool needs nothing beyond the server.
    // oxlint-disable-next-line typescript-eslint/no-unsafe-type-assertion
    s.tools.find((item) => item.name === tool)!.execute!(input, { sessionID: "ses_setup" }) as Effect.Effect<unknown, never, never>,
    (result) => (result as { content: string }).content,
  )

/** What a tool that refused says. */
const refusal = (s: Stubs, tool: string, input: Record<string, unknown>) =>
  Effect.map(Effect.flip(call(s, tool, input)), (error) => (error as { message: string }).message)

/** A folder with TIA Agent's settings, as this PC has them (other keys). */
async function tiaAgent() {
  const folder = await fs.mkdtemp(path.join(os.tmpdir(), "supertia-tia-agent-"))
  await fs.writeFile(
    path.join(folder, "model_config.json"),
    JSON.stringify({
      activeProvider: "act",
      configs: { act: { modelProvider: "anthropic", model: "glm-5.4", apiKey: "zai-test-key", configuration: { baseURL: "https://api.z.ai/api/anthropic/v1" } } },
      codeLanguages: ["scl"],
    }),
  )
  await fs.writeFile(
    path.join(folder, "mcp_config.json"),
    JSON.stringify({
      mcpServers: {
        Search_MCP: { transport: "streamable", enabled: true, url: "https://proxy.oaphub.ai/v1/mcp/246152813338427392", headers: { Authorization: "oap-test-token" } },
        "tia-portal": { transport: "stdio", enabled: true, command: "dotnet", args: [] },
      },
    }),
  )
  await fs.writeFile(path.join(folder, "customrules"), "You are TIA Agent.\n\nAlways ask before a download.")
  await fs.writeFile(path.join(folder, "tia_default_version"), "21")
  return folder
}

/** A folder with two pages of documentation. */
async function manuals() {
  const folder = await fs.mkdtemp(path.join(os.tmpdir(), "supertia-manuals-"))
  await fs.mkdir(path.join(folder, "deep"))
  await fs.writeFile(path.join(folder, "s7-1500_manual.txt"), "PROFINET communication is configured in the hardware catalog. The PLC device profile is assigned to the interface.")
  await fs.writeFile(path.join(folder, "deep", "scl_notes.md"), "# SCL\n\nA FOR loop runs a statement list several times. The END_FOR keyword closes the loop body.")
  await fs.writeFile(path.join(folder, "picture.png"), "not a document")
  return folder
}

describe("Super Tia's setup and documentation tools", () => {
  it.live("the presets are listed, and an MCP preset goes into the global configuration", () =>
    Effect.gen(function* () {
      const s = yield* run({}, { area: place })
      const list = yield* call(s, "tia_presets", {})
      expect(list).toBe(presetsText())
      expect(list).toContain("oaphub-search")
      expect(list).toContain("glm-anthropic")

      // Without the token the preset says what it needs and writes nothing.
      const missing = yield* refusal(s, "tia_add_preset", { preset: "oaphub-fetch" })
      expect(missing).toContain("needs the OAPHUB access token")
      const unknown = yield* refusal(s, "tia_add_preset", { preset: "nope" })
      expect(unknown).toContain("'nope' is no preset")
      expect(yield* Effect.orElseSucceed(read(configFile(place.config)), () => "")).toBe("")

      const added = yield* call(s, "tia_add_preset", { preset: "zread", token: " zai-key-1 " })
      expect(added).toContain("Added the MCP server zread")
      expect(mcpServers(yield* read(configFile(place.config)))).toEqual(["zread"])
      expect(serverOf(serversOf(yield* read(configFile(place.config))), "zread")).toEqual({
        type: "remote",
        url: "https://api.z.ai/api/mcp/zread/mcp",
        headers: { Authorization: "Bearer zai-key-1" },
      })
      // The server reads the configuration again: the server is there now.
      expect([...s.servers.keys()]).toContain("zread")

      // A second time changes nothing.
      const again = yield* call(s, "tia_add_preset", { preset: "zread", token: "another" })
      expect(again).toContain("exists already and was not changed")
      expect(serverOf(serversOf(yield* read(configFile(place.config))), "zread").headers?.Authorization).toBe("Bearer zai-key-1")

      const uploader = yield* call(s, "tia_add_preset", { preset: "oaphub-uploader" })
      expect(uploader).toContain("Added the MCP server oaphub-uploader")
      expect(serverOf(serversOf(yield* read(configFile(place.config))), "oaphub-uploader")).toEqual({ type: "local", command: ["npx", "@oaphub/file-uploader-mcp"] })
    }))

  it.live("the GLM presets write the provider and, with no model chosen, the model to start with", () =>
    Effect.gen(function* () {
      const s = yield* run({}, { area: place })
      const target = configFile(place.config)

      const noKey = yield* refusal(s, "tia_add_preset", { preset: "glm" })
      expect(noKey).toContain("needs the z.ai API key")

      const anthropic = yield* call(s, "tia_add_preset", { preset: "glm-anthropic", token: "k" })
      expect(anthropic).toContain("Added the provider zai-glm")
      expect(anthropic).toContain("The model in use is now zai-glm/glm-5.4#high")
      let configuration = yield* read(target)
      expect(JSON.parse(configuration)).toEqual({
        provider: { "zai-glm": glmPreset("k", "anthropic").config },
        model: "zai-glm/glm-5.4#high",
      })

      // The catalogue preset keeps the model that was chosen (the one of the preset before).
      const catalogue = yield* call(s, "tia_add_preset", { preset: "GLM", token: "k2" })
      expect(catalogue).toContain("The model in use was not changed.")
      configuration = yield* read(target)
      expect(JSON.parse(configuration).provider).toEqual({ "zai-glm": glmPreset("k", "anthropic").config, zai: { settings: { apiKey: "k2" } } })
      expect(JSON.parse(configuration).model).toBe("zai-glm/glm-5.4#high")
    }))

  it.live("the import shows what it found without keys, and takes it over on request", () =>
    Effect.gen(function* () {
      const s = yield* run({}, { area: place })
      const folder = yield* Effect.promise(() => tiaAgent())
      const target = configFile(place.config)

      const shown = yield* call(s, "tia_import", { folder })
      expect(shown).toContain("Model: glm-5.4 at anthropic (https://api.z.ai/api/anthropic/v1), with its API key")
      expect(shown).toContain("MCP servers: Search_MCP as search-mcp")
      expect(shown).not.toContain("zai-test-key")
      expect(shown).not.toContain("oap-test-token")
      expect(yield* Effect.orElseSucceed(read(target), () => "")).toBe("")

      const nowhere = yield* call(s, "tia_import", { folder: path.join(folder, "nowhere") })
      expect(nowhere).toBe("No settings of TIA Agent were found in " + path.join(folder, "nowhere") + ".")

      // Take everything over.
      const report = yield* call(s, "tia_import_apply", { folder })
      expect(report).toContain("Imported from TIA Agent.")
      expect(report).toContain("MCP servers: search-mcp added.")
      expect(report).toContain("Left out: tia-portal: Super Tia starts its own worker")
      expect(report).toContain("the model in use is now zai-glm/glm-5.4#high")
      expect(report).toContain("Instructions: added to " + path.join(place.config, "rules.md") + ".")
      expect(report).toContain("Default TIA Portal version: V21; Guide languages: SCL.")
      expect(report).not.toContain("zai-test-key")

      const configuration = JSON.parse(yield* read(target))
      expect(configuration.model).toBe("zai-glm/glm-5.4#high")
      expect(configuration.provider["zai-glm"].settings.apiKey).toBe("zai-test-key")
      expect(serverOf(serversOf(JSON.stringify(configuration)), "search-mcp").headers?.Authorization).toBe("oap-test-token")
      expect([...s.servers.keys()]).toContain("search-mcp")
      expect(yield* read(path.join(place.config, "rules.md"))).toBe("## From TIA Agent\n\nYou are Super Tia.\n\nAlways ask before a download.\n")
      const settings = SuperTiaSettings.settings(s.storage.get(SuperTiaSettings.KEYS.settings))
      expect(settings?.defaultVersion).toBe(21)
      expect(settings?.languages).toEqual(["scl"])

      // Again: nothing is doubled, and what the user chose stays.
      const twice = yield* call(s, "tia_import_apply", { folder })
      expect(twice).toContain("MCP servers: none added; search-mcp existed already and was not changed.")
      expect(twice).toContain("the model in use was not changed")
      expect(twice).toContain("holds them already")
      expect(yield* read(path.join(place.config, "rules.md"))).toBe("## From TIA Agent\n\nYou are Super Tia.\n\nAlways ask before a download.\n")
    }))

  it.live("documentation is indexed, listed and searched without any configuration", () =>
    Effect.gen(function* () {
      const s = yield* run({}, { area: place })
      const folder = yield* Effect.promise(() => manuals())

      const nothing = yield* call(s, "search_docs", { query: "PROFINET" })
      expect(nothing).toContain("No relevant documentation found")
      expect(nothing).toContain("Nothing is indexed yet")
      const noSources = yield* call(s, "index_docs", {})
      expect(noSources).toContain("No documentation to index")

      // Without waiting the run starts and the answer comes at once.
      const started = yield* call(s, "index_docs", { paths: [folder] })
      expect(started).toContain("Indexing started: 2 files from " + folder)
      // list_indexed_docs reads the index while the run goes on, and after it.
      let listed = yield* call(s, "list_indexed_docs", {})
      for (let i = 0; i < 400 && !listed.includes("Indexed documents (2)"); i++) {
        yield* Effect.sleep("25 millis")
        listed = yield* call(s, "list_indexed_docs", {})
      }
      expect(listed).toContain("Indexed documents (2):")
      expect(listed).toContain("- s7-1500_manual.txt (S7 1500 Manual)")
      expect(listed).toContain("- scl_notes.md (Scl Notes) —")
      expect(listed).toContain("Index: 2 documents,")
      expect(listed).toContain("Index: 2 documents, 2 chunks; embedding: offline.")
      expect(listed).toContain("Sources for index_docs: " + folder)
      expect(SuperTiaSettings.settings(s.storage.get(SuperTiaSettings.KEYS.settings))?.docs.sources).toEqual([folder])

      // With waiting the run is done when the answer comes; the sources of the last run are used again.
      const again = yield* call(s, "index_docs", { wait: true })
      expect(again).toContain("Indexed 2 files from " + folder + ": Index: 2 documents,")
      const noFiles = yield* call(s, "index_docs", { paths: [path.join(folder, "picture.png")] })
      expect(noFiles).toContain("No PDF, TXT, MD, RST or HTML files were found")

      // Without a ceiling every excerpt comes back, the weak ones too; a relevance ceiling keeps the one that matters.
      const all = yield* call(s, "search_docs", { query: "How does a FOR loop run in SCL?" })
      expect(all).toContain('📚 Found 2 relevant excerpts for: "How does a FOR loop run in SCL?"')
      const found = yield* call(s, "search_docs", { query: "How does a FOR loop run in SCL?", max_distance: 0.9 })
      expect(found).toContain('📚 Found 1 relevant excerpts for: "How does a FOR loop run in SCL?"')
      expect(found).toContain("📖 Source: Scl Notes (scl_notes.md), Page 1")
      expect(found).toContain("A FOR loop runs a statement list several times.")
      const filtered = yield* call(s, "search_docs", { query: "FOR loop", source_filter: "s7-1500_manual.txt", max_distance: 0.9 })
      expect(filtered).toBe("No relevant documentation found for the query.")
      const few = yield* call(s, "search_docs", { query: "PLC device profile PROFINET", max_distance: 0.9 })
      expect(few).toContain("S7 1500 Manual (s7-1500_manual.txt)")
    }))

  it.live("the documentation search works on files, keeps comments of the configuration and names its places", () =>
    Effect.sync(() => {
      expect(progressText({ active: false, phase: "done", total: 0, indexed: 0, skipped: 0, errors: 0, chunks: 0 })).toBe("")
      expect(
        progressText({ active: true, phase: "reading", total: 9, indexed: 2, skipped: 1, errors: 1, chunks: 40 }),
      ).toBe("Indexing: reading file 5 of 9; 2 of 9 files indexed, 1 unchanged, 1 failed, 40 chunks.")
      expect(
        progressText({ active: true, phase: "embedding", total: 3, indexed: 0, skipped: 0, errors: 0, chunks: 12 }),
      ).toBe("Indexing: embedding (0 files read); 0 of 3 files indexed, 0 unchanged, 0 failed, 12 chunks.")
      expect(statsText({ documents: 4, chunks: 50, dims: 512, model: "offline", stale: false }, { type: "none" })).toBe(
        "Index: 4 documents, 50 chunks; embedding: offline.",
      )
      expect(
        statsText({ documents: 4, chunks: 50, dims: 8, model: "old", stale: true }, { type: "openai", baseUrl: "http://x", model: "new" }),
      ).toBe("Index: 4 documents, 50 chunks; embedding: old. The embedding changed since the last indexing: search finds nothing until index_docs runs again.")
      expect(statsText({ documents: 0, chunks: 0, dims: 0, model: "", stale: false }, { type: "openai", baseUrl: "http://x", model: "m" })).toBe(
        "Index: 0 documents, 0 chunks; embedding: m at http://x.",
      )

      // The configuration file: the first that exists, else supertia.json.
      expect(configFile("C:/cfg", () => false)).toBe(path.join("C:/cfg", "supertia.json"))
      expect(configFile("C:/cfg", (name) => name.endsWith("opencode.jsonc"))).toBe(path.join("C:/cfg", "opencode.jsonc"))
      // TIA Agent's folder: the setting first, then the places of this PC.
      expect(agentFolders({ TIA_AGENT_CONFIG: " X " }, "C:/Users/e")).toEqual(["X", "D:\\Tools\\tia-agent\\.config", path.join("C:/Users/e", "tia-agent", ".config"), path.join("C:/Users/e", ".config", "tia-agent")])
      expect(agentFolders({}, "C:/Users/e")[0]).toBe("D:\\Tools\\tia-agent\\.config")

      // Writing into a configuration with comments keeps them, and what the user has.
      const text = [
        "{",
        "  // my model",
        '  "model": "anthropic/claude-sonnet-4-6",',
        '  "provider": { "anthropic": { "settings": { "apiKey": "old" } } },',
        '  "mcp": { "servers": { "mine": { "type": "local", "command": ["x"] } } },',
        "}",
      ].join("\n")
      expect(hasModel(text)).toBe(true)
      expect(mcpServers(text)).toEqual(["mine"])
      expect(mcpServers("{ not json")).toEqual([])
      const next = withMcpServers(text, { mine: { type: "remote", url: "http://keep" }, new: { type: "remote", url: "http://new" } })
      expect(next).toContain("// my model")
      const parsed = parse(next, [], { allowTrailingComma: true }) as { mcp: { servers: Record<string, unknown> }; provider: Record<string, { settings: Record<string, string> }> }
      expect(parsed.mcp.servers.mine).toEqual({ type: "local", command: ["x"] })
      expect(parsed.mcp.servers.new).toEqual({ type: "remote", url: "http://new" })
      const keyed = withProvider(next, "anthropic", { apiKey: "new", baseURL: "http://a" }, "anthropic/other")
      expect((parse(keyed, [], { allowTrailingComma: true }) as typeof parsed).provider.anthropic.settings).toEqual({ apiKey: "new", baseURL: "http://a" })
      expect(hasModel(keyed)).toBe(true)
      expect((parse(keyed, [], { allowTrailingComma: true }) as { model: string }).model).toBe("anthropic/claude-sonnet-4-6")
      const fresh = withProvider("{}", "openai", { apiKey: "k" }, "openai/gpt")
      expect(JSON.parse(fresh)).toEqual({ provider: { openai: { settings: { apiKey: "k" } } }, model: "openai/gpt" })
      expect(JSON.parse(withGlm("{}", glmPreset("k")))).toEqual({ provider: { zai: { settings: { apiKey: "k" } } }, model: "zai/glm-5.4#high" })

      // The rules file: below what is there, with a heading of their own; never doubled. Also in a file that was
      // empty the heading says where the instructions came from, and no blank line comes first.
      expect(withImportedRules(undefined, "Rule one.")).toBe("## From TIA Agent\n\nRule one.\n")
      expect(withImportedRules("Always ask first.\n\n\n", "Rule one.\n")).toBe("Always ask first.\n\n## From TIA Agent\n\nRule one.\n")
      expect(withImportedRules("Always ask first.\n\n## From TIA Agent\n\nRule one.\n", "Rule one.")).toBe("Always ask first.\n\n## From TIA Agent\n\nRule one.\n")
      expect(withImportedRules("Mine.", "")).toBe("Mine.")

      // The tools are the ones the prompt and the permission rules name.
      expect(SuperTiaSetupPlugin.register).toBeTypeOf("function")
      expect(SuperTiaDocsPlugin.register).toBeTypeOf("function")
      expect(place.home).not.toBe(place.data)
      expect(project).not.toBe(place.config)
    }))
})

/** The MCP servers of a configuration file, by name. */
function serversOf(text: string): Record<string, Server> {
  const parsed = parse(text, [], { allowTrailingComma: true }) as { mcp: { servers: Record<string, Server> } }
  return parsed.mcp.servers
}

/** One MCP server of a configuration file; the test fails here when it is missing. */
function serverOf(servers: Record<string, Server>, name: string): Server {
  const server = servers[name]
  if (!server) throw new Error(`no MCP server ${name} in the configuration`)
  return server
}
