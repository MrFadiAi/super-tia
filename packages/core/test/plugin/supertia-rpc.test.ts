import { describe, expect } from "bun:test"
import { Effect } from "effect"
import fs from "node:fs/promises"
import os from "node:os"
import path from "node:path"
import type { Binding, DocsStats, Progress, Settings, Status } from "@opencode/schema/supertia"
import { it } from "../lib/effect"
import { area, run, stubs } from "./supertia-host"

/** This file's own folders. */
const place = area("rpc")

type Stubs = ReturnType<typeof stubs>

type Text = { text: string }

/** Calls one method of Super Tia's RPC as the app's TIA plugin does. */
const rpc = <A>(s: Stubs, method: string, input: unknown = {}) =>
  // The stubs keep the handlers untyped; the RPC's schemas type them for the app.
  // oxlint-disable-next-line typescript-eslint/no-unsafe-type-assertion
  Effect.map((s.rpc()![method] as unknown as (input: unknown) => Effect.Effect<A, never, never>)(input), (answer) => answer)

/** A folder with one page of documentation. */
async function manual(text: string) {
  const folder = await fs.mkdtemp(path.join(os.tmpdir(), "supertia-rpc-docs-"))
  await fs.writeFile(path.join(folder, "manual.txt"), text)
  return folder
}

/** The names of the MCP servers the stub knows besides the worker. */
const added = (s: Stubs) => [...s.servers.keys()].filter((name) => name !== "tia-portal")

describe("Super Tia's RPC for the app", () => {
  it.live("status tells the worker, the TIA Portal tools, the settings and the binding of a session", () =>
    Effect.gen(function* () {
      const s = yield* run({}, { area: place })
      const status = yield* rpc<Status>(s, "status")
      expect(status.worker.found).toBe(true)
      expect(status.worker.server).toContain("SuperTia.McpServer.exe")
      expect(status.server).toEqual({ name: "tia-portal", status: "connected" })
      expect(status.settings).toEqual({ languages: ["scl", "stl"], docs: { embedding: { type: "none" }, sources: [] } })
      expect(status.binding).toBeNull()

      const bound: Binding = { project: "Plant", tiaVersion: 18, plcDevices: ["PLC_1"] }
      expect(yield* rpc<{ binding: Binding | null }>(s, "binding", { sessionID: "ses_a", binding: bound })).toEqual({ binding: bound })
      expect((yield* rpc<Status>(s, "status", { sessionID: "ses_a" })).binding).toEqual(bound)
      // A session without its own binding works with the one the app remembers (connect once).
      expect((yield* rpc<Status>(s, "status", { sessionID: "ses_b" })).binding).toEqual(bound)
      // Unbinding the session leaves the remembered one in effect, and the answer says so.
      expect(yield* rpc<{ binding: Binding | null }>(s, "binding", { sessionID: "ses_a", binding: null })).toEqual({ binding: bound })
      expect((yield* rpc<Status>(s, "status", { sessionID: "ses_a" })).binding).toEqual(bound)
      // forget clears the memory too: no session steers from it any more (the disconnect of connect-once).
      expect(yield* rpc<{ binding: Binding | null }>(s, "binding", { sessionID: "ses_a", binding: null, forget: true })).toEqual({ binding: null })
      expect((yield* rpc<Status>(s, "status", { sessionID: "ses_b" })).binding).toBeNull()
      // The app follows the changes of a session's binding through the event.
      expect(s.events.map((event) => [event.name, event.payload])).toEqual([
        ["changed", { sessionID: "ses_a" }],
        ["changed", { sessionID: "ses_a" }],
        ["changed", { sessionID: "ses_a" }],
      ])
    }))

  it.live("tool reaches the worker's tools; one that writes is refused without the user's approval", () =>
    Effect.gen(function* () {
      const s = yield* run({}, { area: place })
      s.answer((name) => (name === "list_plcs" ? JSON.stringify([{ name: "PLC_1" }]) : name))

      const listed = yield* rpc<Text>(s, "tool", { tool: "list_plcs", args: { plcName: "PLC_1" }, sessionID: "ses_a" })
      expect(listed.text).toBe(JSON.stringify([{ name: "PLC_1" }]))
      expect(s.workerCalls).toEqual([{ server: "tia-portal", name: "list_plcs", args: { plcName: "PLC_1" }, sessionID: "ses_a" }])

      // A preview reads; the write itself waits for the app to say that the user agreed.
      expect((yield* rpc<Text>(s, "tool", { tool: "preview_create_tag" })).text).toBe("preview_create_tag")
      const refused = yield* rpc<Text>(s, "tool", { tool: "create_tag", args: { name: "x" } })
      expect(refused.text).toContain("Error: create_tag writes to TIA Portal")
      expect(refused.text).toContain("approve = true")
      expect(s.workerCalls.map((call) => call.name)).toEqual(["list_plcs", "preview_create_tag"])
      expect((yield* rpc<Text>(s, "tool", { tool: "create_tag", args: { name: "x" }, approve: true })).text).toBe("create_tag")
      expect((yield* rpc<Text>(s, "tool", { tool: "merge_copy", approve: false })).text).toContain("Error: merge_copy writes")
      // A tool without arguments is called with an empty object, as the agent's tools are.
      expect(yield* rpc<Text>(s, "tool", { tool: "merge_copy", approve: true })).toEqual({ text: "merge_copy" })
      expect(s.workerCalls.at(-1)?.args).toEqual({})
      // The readiness check of the batch download only looks at the PLCs and needs no approval; the download does.
      expect((yield* rpc<Text>(s, "tool", { tool: "download_plcs", args: { confirm: false } })).text).toBe("download_plcs")
      expect(s.workerCalls.at(-1)?.args).toEqual({ confirm: false })
      expect((yield* rpc<Text>(s, "tool", { tool: "download_plcs", args: { confirm: true } })).text).toContain("Error: download_plcs writes")
      expect((yield* rpc<Text>(s, "tool", { tool: "download_plcs" })).text).toContain("Error: download_plcs writes")
    }))

  it.live("a call that names no version gets that of the session's project, else the default", () =>
    Effect.gen(function* () {
      const s = yield* run({}, { area: place })
      // Nothing is bound and no default is set: the worker's own choice stands.
      expect(yield* rpc<Text>(s, "tool", { tool: "list_plcs", sessionID: "ses_a" })).toEqual({ text: "{}" })
      expect(s.workerCalls.at(-1)?.args).toEqual({})

      const next: Settings = { languages: ["scl", "stl"], defaultVersion: 16, docs: { embedding: { type: "none" }, sources: [] } }
      yield* rpc<{ settings: Settings }>(s, "settings", { settings: next })
      yield* rpc<Text>(s, "tool", { tool: "list_plcs", sessionID: "ses_a" })
      expect(s.workerCalls.at(-1)?.args).toEqual({ tiaVersion: 16 })

      yield* rpc<{ binding: Binding | null }>(s, "binding", { sessionID: "ses_a", binding: { project: "Plant", tiaVersion: 18 } })
      yield* rpc<Text>(s, "tool", { tool: "list_plcs", sessionID: "ses_a" })
      expect(s.workerCalls.at(-1)?.args).toEqual({ tiaVersion: 18 })
      // An UNBOUND session rides on the binding the app remembers (connect once).
      yield* rpc<Text>(s, "tool", { tool: "list_plcs", sessionID: "ses_b" })
      expect(s.workerCalls.at(-1)?.args).toEqual({ tiaVersion: 18 })
      // forget clears the memory: the unbound session falls to the default version again.
      yield* rpc<{ binding: Binding | null }>(s, "binding", { sessionID: "ses_a", binding: null, forget: true })
      yield* rpc<Text>(s, "tool", { tool: "list_plcs", sessionID: "ses_b" })
      expect(s.workerCalls.at(-1)?.args).toEqual({ tiaVersion: 16 })
      // What the call names stays; the tools that look at every version take none.
      yield* rpc<Text>(s, "tool", { tool: "list_plcs", sessionID: "ses_a", args: { tiaVersion: 21, plcName: "PLC_1" } })
      expect(s.workerCalls.at(-1)?.args).toEqual({ tiaVersion: 21, plcName: "PLC_1" })
      yield* rpc<Text>(s, "tool", { tool: "scan_open_projects", sessionID: "ses_a" })
      expect(s.workerCalls.at(-1)?.args).toEqual({})
    }))

  it.live("what the worker reports as an error comes back as an error text", () =>
    Effect.gen(function* () {
      const s = yield* run({}, { area: place })
      s.fail("list_plcs", "TIA Portal did not answer")
      expect(yield* rpc<Text>(s, "tool", { tool: "list_plcs" })).toEqual({
        text: "Error: TIA Portal did not answer",
      })
      // An unknown name is left to the worker, which knows the tools: the stub answers what it always answers.
      expect(yield* rpc<Text>(s, "tool", { tool: "no_such_tool" })).toEqual({ text: "{}" })
    }))

  it.live("tool reaches Super Tia's own tools, and refuses the ones that change files without approval", () =>
    Effect.gen(function* () {
      const s = yield* run({}, { area: place })
      expect((yield* rpc<Text>(s, "tool", { tool: "tia_presets" })).text).toContain("oaphub-search")
      expect((yield* rpc<Text>(s, "tool", { tool: "tia_add_preset", args: { preset: "zread", token: "k" } })).text).toContain(
        "Error: tia_add_preset writes",
      )
      expect(added(s)).toEqual([])
      expect((yield* rpc<Text>(s, "tool", { tool: "tia_add_preset", args: { preset: "zread", token: "k" }, approve: true })).text).toContain(
        "Added the MCP server zread",
      )
      expect(added(s)).toEqual(["zread"])
      // A tool that refused says what it needs.
      const unknown = yield* rpc<Text>(s, "tool", { tool: "tia_add_preset", args: { preset: "nope" }, approve: true })
      expect(unknown.text).toContain("Error: 'nope' is no preset.")
      expect(unknown.text).toContain("glm-anthropic")
      expect(yield* rpc<Text>(s, "tool", { tool: "tia_add_preset", args: { preset: "oaphub-fetch" }, approve: true })).toEqual({
        text: "Error: The preset oaphub-fetch needs the OAPHUB access token.",
      })
    }))

  it.live("settings are replaced and published, and the rules file is read and written", () =>
    Effect.gen(function* () {
      const s = yield* run({}, { area: place })
      const next: Settings = {
        languages: ["stl"],
        defaultVersion: 18,
        docs: { embedding: { type: "openai", baseUrl: "http://localhost:11434/v1", model: "nomic" }, sources: ["D:/manuals"] },
      }
      expect(yield* rpc<{ settings: Settings }>(s, "settings", { settings: next })).toEqual({ settings: next })
      expect((yield* rpc<Status>(s, "status")).settings).toEqual(next)
      expect(s.events.at(-1)).toEqual({ name: "changed", payload: {} })

      const file = path.join(place.config, "rules.md")
      expect(yield* rpc<Text & { file: string }>(s, "rules")).toEqual({ file, text: "" })
      expect(yield* rpc<Text & { file: string }>(s, "rules", { text: "Always ask first.\n" })).toEqual({ file, text: "Always ask first.\n" })
      expect(yield* Effect.promise(() => fs.readFile(file, "utf8"))).toBe("Always ask first.\n")
    }))

  it.live("the presets, the import and the documentation are one call each", () =>
    Effect.gen(function* () {
      const s = yield* run({}, { area: place })
      const presets = yield* rpc<{ mcp: { id: string; secret?: string }[]; secrets: { id: string }[] }>(s, "presets")
      expect(presets.mcp.map((preset) => preset.id)).toEqual([
        "oaphub-search",
        "oaphub-fetch",
        "oaphub-uploader",
        "zai-web-search",
        "zai-web-reader",
        "zread",
        "zai-mcp-server",
      ])
      expect(presets.mcp.find((preset) => preset.id === "oaphub-uploader")?.secret).toBeUndefined()
      expect(presets.secrets.map((secret) => secret.id)).toEqual(["oaphub-token", "zai-key"])

      expect((yield* rpc<Text>(s, "importPreview", { folder: path.join(place.data, "no-tia-agent") })).text).toContain("No settings of TIA Agent were found")
      expect((yield* rpc<Text>(s, "importApply", { folder: path.join(place.data, "no-tia-agent") })).text).toContain("Error: No settings of TIA Agent")

      type Docs = { progress: Progress; stats: DocsStats; documents: unknown[]; sources: string[] }
      expect(yield* rpc<Docs>(s, "docsStatus")).toEqual({
        progress: { active: false, phase: "done", total: 0, indexed: 0, skipped: 0, errors: 0, chunks: 0 },
        stats: { documents: 0, chunks: 0, dims: 512, model: "offline", stale: false },
        documents: [],
        sources: [],
      })
      const folder = yield* Effect.promise(() => manual("The device profile is assigned to the PLC interface."))
      expect((yield* rpc<Text>(s, "docsIndex", { paths: [folder] })).text).toContain("Indexing started: 1 files from " + folder)
      // The run goes on after the call returned; the app asks again until it is done.
      type State = { progress: { active: boolean }; documents: { source: string; chunks: number; pages: number }[]; sources: string[] }
      let state = yield* rpc<State>(s, "docsStatus")
      for (let i = 0; i < 400 && state.progress.active; i++) {
        yield* Effect.sleep("25 millis")
        state = yield* rpc<State>(s, "docsStatus")
      }
      expect(state.progress.active).toBe(false)
      expect(state.documents).toEqual([expect.objectContaining({ source: "manual.txt", chunks: 1, pages: 1 })])
      expect(state.sources).toEqual([folder])
      const found = yield* rpc<Text & { hits: { source: string; distance: number }[] }>(s, "docsSearch", { query: "device profile", max_distance: 0.9 })
      expect(found.hits).toEqual([expect.objectContaining({ source: "manual.txt" })])
      expect(found.text).toContain("📖 Source: Manual (manual.txt), Page 1")
    }))
})
