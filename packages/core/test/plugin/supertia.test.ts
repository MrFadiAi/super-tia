import { describe, expect } from "bun:test"
import type { SessionHooks } from "@opencode/plugin/effect/session"
import { Effect } from "effect"
import type { ToolHooks } from "@opencode/plugin/effect/tool"
import { SuperTiaPlugin } from "@opencode/core/plugin/supertia/index"
import { SuperTiaMcpPlugin } from "@opencode/core/plugin/supertia/mcp"
import { Agent } from "@opencode/core/agent"
import { arrange, readRules, ruleFiles, withVersion } from "@opencode/core/plugin/supertia/prompt"
import { SuperTiaSkillsPlugin } from "@opencode/core/plugin/supertia/skills"
import { bindingOf, boundText, skillsDirectory, statusText, unboundText } from "@opencode/core/plugin/supertia/tools"
import { SuperTiaSettings } from "@opencode/core/plugin/supertia/settings"
import { Permission } from "@opencode/core/permission"
import { TIA_SERVER, TIA_WRITE_TOOLS, MERGE_WRITE_TOOLS, tia } from "@opencode/supertia/prompt"
import { GUIDE, GUIDE_NAME, REVIEW, REVIEW_NAME } from "@opencode/supertia/agents"
import fs from "node:fs/promises"
import os from "node:os"
import path from "node:path"
import { it } from "../lib/effect"
import { fakeWorker, place, project, run } from "./supertia-host"

type SessionContextHook = (event: SessionHooks["context"]) => Effect.Effect<void>
type ToolBeforeHook = (event: ToolHooks["execute.before"]) => Effect.Effect<void>
type ToolAfterHook = (event: ToolHooks["execute.after"]) => Effect.Effect<void>

describe("Super Tia plugin", () => {
  it.live("registers the worker, the agents, the skills, the tools and the commands", () =>
    run().pipe(
      Effect.map((s) => {
        expect(s.commands).toEqual([...SuperTiaPlugin.IDS.commands])
        expect(s.tools.map((tool) => tool.name).toSorted()).toEqual([...SuperTiaPlugin.IDS.tools].toSorted())
        expect(s.skills.map((skill) => String(skill.id)).toSorted()).toEqual(Object.keys(SuperTiaSkillsPlugin.SKILLS).toSorted())
        for (const skill of s.skills) {
          expect(skill.description?.length).toBeGreaterThan(40)
          expect(skill.content.length).toBeGreaterThan(200)
          // The worker's tools carry the server name, so the model calls what exists.
          expect(skill.content).not.toMatch(/(?<!tia-portal_)\b(list_plcs|get_block_content|search_code|tag_usage)\b/)
        }
        return s
      }),
    ))

  it.live("starts the worker as the MCP server tia-portal, unless the user configured that name", () =>
    Effect.gen(function* () {
      const fresh = yield* run()
      const server = fresh.servers.get(TIA_SERVER)
      expect(server?.type).toBe("local")
      if (server?.type !== "local") throw new Error("local server expected")
      expect(server.command).toEqual([yield* Effect.promise(() => fakeWorker)])
      expect(server.protocol).toBe("legacy")
      expect(server.codemode).toBe(true)
      expect(server.timeout?.execution).toBe(1_800_000)

      const configured = yield* run({ configured: { type: "local", command: ["my-own-worker.exe"], disabled: true } })
      expect(configured.servers.get(TIA_SERVER)).toEqual({ type: "local", command: ["my-own-worker.exe"], disabled: true })
    }))

  it.live("adds the Guide and Review agents and makes every agent ask before a write", () =>
    run().pipe(
      Effect.map((s) => {
        const guide = s.agents.get(GUIDE)
        const review = s.agents.get(REVIEW)
        expect(guide?.mode).toBe("primary")
        expect(guide?.name).toBe(Agent.Name.make(GUIDE_NAME))
        expect(typeof guide?.instructions === "object" && guide.instructions.selected).toContain("READ-ONLY")
        expect(review?.name).toBe(Agent.Name.make(REVIEW_NAME))
        expect(review?.instructions).toContain("Code_Review_Mode_Protocol")

        const rules = (id: string) => Permission.Policy.fromRules(s.agents.get(id)?.permissions ?? [])
        for (const tool of [...TIA_WRITE_TOOLS.map(tia), ...MERGE_WRITE_TOOLS]) {
          expect(Permission.Policy.evaluate(rules("build"), tool, "*").effect, tool).toBe("ask")
          expect(Permission.Policy.evaluate(rules("plan"), tool, "*").effect, tool).toBe("ask")
          expect(Permission.Policy.evaluate(rules(GUIDE), tool, "*").effect, tool).toBe("deny")
          expect(Permission.Policy.evaluate(rules(REVIEW), tool, "*").effect, tool).toBe("ask")
        }
        // Reads stay as they were.
        expect(Permission.Policy.evaluate(rules("build"), tia("list_plcs"), "*").effect).toBe("allow")
        expect(Permission.Policy.evaluate(rules(GUIDE), tia("list_plcs"), "*").effect).toBe("allow")
        // compile_check left the write list: it is a consistency read, allowed everywhere.
        expect(Permission.Policy.evaluate(rules(GUIDE), tia("compile_check"), "*").effect).toBe("allow")
        expect(Permission.Policy.evaluate(rules("build"), tia("compile_check"), "*").effect).toBe("allow")
        expect(Permission.Policy.evaluate(rules(GUIDE), "edit", "*").effect).toBe("deny")
        expect(Permission.Policy.evaluate(rules("build"), "edit", "/workspace/x.ts").effect).toBe("allow")
      }),
    ))

  it.live("puts the rules first and last and the TIA guidance after the prompt", () =>
    Effect.gen(function* () {
      yield* Effect.promise(() => fs.mkdir(place.config, { recursive: true }))
      yield* Effect.promise(() => fs.mkdir(path.join(project, ".supertia"), { recursive: true }))
      yield* Effect.promise(() => fs.writeFile(path.join(place.config, "rules.md"), "Always ask before downloading."))
      yield* Effect.promise(() => fs.writeFile(path.join(project, ".supertia", "rules.md"), "Tags start with i_, q_ or m_."))
      const s = yield* run({
        stored: {
          [SuperTiaSettings.KEYS.binding("ses_1")]: { project: "Plant", tiaVersion: 18, plcDevices: ["PLC_1"] },
          // The rules files were written above: the folders are kept.
          [SuperTiaSettings.KEYS.settings]: { ...SuperTiaSettings.INITIAL, defaultVersion: 21 },
        },
      }, { fresh: false })
      const hook = s.context()
      if (!hook) return yield* Effect.die("no context hook")
      const event = { sessionID: "ses_1", system: [{ type: "text", text: "OpenCode's prompt" }] } as unknown as Parameters<SessionContextHook>[0]
      yield* hook(event)
      const texts = event.system.map((part) => part.text)
      expect(texts).toHaveLength(4)
      expect(texts[0]).toContain("<MANDATORY_USER_RULES>")
      expect(texts[0]).toContain("Always ask before downloading.")
      expect(texts[0]).toContain("Tags start with i_, q_ or m_.")
      expect(texts[0]).not.toContain("REMINDER")
      expect(texts[1]).toBe("OpenCode's prompt")
      expect(texts[2]).toContain('<tia_context>')
      expect(texts[2]).toContain('**Project**: Plant')
      expect(texts[2]).toContain("Focused PLC devices**: PLC_1")
      expect(texts[2]).toContain("<TIA_Portal_Tools>")
      expect(texts[2]).toContain("<Grounding_No_Fabrication>")
      expect(texts[3]).toContain("MANDATORY_USER_RULES_REMINDER")
      expect(texts[3]).toContain("REMINDER: Re-read the rules above before every response.")

      // Without a binding the guidance has no context part; without rules nothing is added around the prompt.
      // The rules go around every session's prompt; only the context needs a binding.
      const other = { sessionID: "ses_2", system: [{ type: "text", text: "prompt" }] } as unknown as Parameters<SessionContextHook>[0]
      yield* hook(other)
      expect(other.system).toHaveLength(4)
      expect(other.system[0]!.text).toContain("<MANDATORY_USER_RULES>")
      expect(other.system[2]!.text).not.toContain("<tia_context>")
    }))

  it.live("gives TIA Portal tool calls the version of the binding, else the default", () =>
    run({
      stored: {
        [SuperTiaSettings.KEYS.binding("ses_1")]: { project: "Plant", tiaVersion: 16, projectPath: "D:/Test/Plant.ap18" },
        [SuperTiaSettings.KEYS.settings]: { ...SuperTiaSettings.INITIAL, defaultVersion: 21 },
      },
    }).pipe(
      Effect.map((s) => s.before()),
      Effect.flatMap((hook) =>
        Effect.gen(function* () {
          if (!hook) return yield* Effect.die("no execute.before hook")
          const call = { tool: tia("list_plcs"), input: { plcName: "PLC_1" }, codemode: false, sessionID: "ses_1" } as unknown as Parameters<ToolBeforeHook>[0]
          yield* hook(call)
          expect(call.input).toEqual({ plcName: "PLC_1", tiaVersion: 16, projectPath: "D:/Test/Plant.ap18", actor: "ses_1" })
          const other = { tool: tia("list_plcs"), input: {}, codemode: false, sessionID: "ses_9" } as unknown as Parameters<ToolBeforeHook>[0]
          yield* hook(other)
          expect(other.input).toEqual({ tiaVersion: 21, actor: "ses_9" })
          const pathless = { tool: tia("scan_open_projects"), input: {}, codemode: false, sessionID: "ses_1" } as unknown as Parameters<ToolBeforeHook>[0]
          yield* hook(pathless)
          expect(pathless.input).toEqual({ tiaVersion: 16, actor: "ses_1" })
          const named = { tool: tia("list_plcs"), input: { tiaVersion: 18 }, codemode: false, sessionID: "ses_1" } as unknown as Parameters<ToolBeforeHook>[0]
          yield* hook(named)
          expect(named.input).toEqual({ tiaVersion: 18, projectPath: "D:/Test/Plant.ap18", actor: "ses_1" })
          const batch = { tool: tia("read_batch"), input: { operations: [{ operationId: "a", operation: "list_blocks" }] }, codemode: false, sessionID: "ses_1" } as unknown as Parameters<ToolBeforeHook>[0]
          yield* hook(batch)
          expect(batch.input).toEqual({ operations: [{ operationId: "a", operation: "list_blocks" }], tiaVersion: 16, projectPath: "D:/Test/Plant.ap18", actor: "ses_1" })
          const ownPath = { tool: tia("list_plcs"), input: { projectPath: "D:/Test/Other.ap21" }, codemode: false, sessionID: "ses_1" } as unknown as Parameters<ToolBeforeHook>[0]
          yield* hook(ownPath)
          expect(ownPath.input).toEqual({ tiaVersion: 16, projectPath: "D:/Test/Other.ap21", actor: "ses_1" })
          const untouched = { tool: "read", input: { filePath: "x" }, codemode: false, sessionID: "ses_1" } as unknown as Parameters<ToolBeforeHook>[0]
          yield* hook(untouched)
          expect(untouched.input).toEqual({ filePath: "x" })
        }),
      ),
    ))

  it.live("binds and unbinds the session with its tools", () =>
    Effect.gen(function* () {
      const s = yield* run()
      const bind = s.tools.find((tool) => tool.name === "tia_bind")!
      const unbind = s.tools.find((tool) => tool.name === "tia_unbind")!
      const status = s.tools.find((tool) => tool.name === "tia_status")!
      const context = { sessionID: "ses_1" }
      const bound = (yield* bind.execute!(
        { projectName: " Plant ", tiaVersion: 18, plcDevices: ["PLC_1", "PLC_2"], plcNameMap: { PLC_1: "PLC_1_dev" } },
        context,
      ).pipe(Effect.provide(s.mcp))) as { content: string }
      expect(bound.content).toContain('bound to TIA Portal V18 project "Plant"')
      expect(bound.content).toContain("Work only on these PLC devices: PLC_1, PLC_2.")
      expect(s.storage.get(SuperTiaSettings.KEYS.binding("ses_1"))).toEqual({
        project: "Plant",
        tiaVersion: 18,
        plcDevices: ["PLC_1", "PLC_2"],
        plcNameMap: { PLC_1: "PLC_1_dev" },
      })
      const shown = (yield* status.execute!({}, context)) as { content: string }
      expect(shown.content).toContain("This session is bound to TIA Portal V18 project \"Plant\"")
      expect(shown.content).toContain(`TIA Portal tools (MCP server ${TIA_SERVER}): connected`)
      const removed = (yield* unbind.execute!({}, context)) as { content: string }
      expect(removed.content).toContain("is removed")
      expect(s.storage.has(SuperTiaSettings.KEYS.binding("ses_1"))).toBe(false)
    }))

  it.live("tia_bind probes the live open state and reports it honestly", () =>
    Effect.gen(function* () {
      const s = yield* run()
      const bind = s.tools.find((tool) => tool.name === "tia_bind")!
      const context = { sessionID: "ses_probe" }
      s.answer((name) => (name === "get_project_status" ? '{"isOpen": false, "version": 18}' : "{}"))
      const notOpen = (yield* bind.execute!(
        { projectName: "Other", projectPath: "D:/y.ap18", tiaVersion: 18 },
        { sessionID: "ses_probe2" },
      ).pipe(Effect.provide(s.mcp))) as { content: string }
      expect(notOpen.content).toContain("NOT open")
      expect(notOpen.content).toContain("preview_open_project")

      s.answer((name) =>
        name === "get_project_status"
          ? '{"isOpen": true, "version": 18}'
          : name === "tia-portal_scan_open_projects"
            ? '{"projects":[{"name":"Plant","version":16,"path":"D:/x.ap16"}]}'
            : "{}",
      )
      const withPath = (yield* bind.execute!(
        { projectName: "Plant", projectPath: "D:/x.ap18", tiaVersion: 18 },
        context,
      ).pipe(Effect.provide(s.mcp))) as { content: string }
      expect(withPath.content).toContain("✓ Live check: the project is open in TIA Portal.")
      expect(s.workerCalls.some((c) => c.name === "get_project_status" && c.args?.projectPath === "D:/x.ap18")).toBe(true)

      const scanOnly = (yield* bind.execute!(
        { projectName: "Plant", tiaVersion: 16 },
        { sessionID: "ses_probe3" },
      ).pipe(Effect.provide(s.mcp))) as { content: string }
      expect(scanOnly.content).toContain("appears among the open projects")

            const absent = (yield* bind.execute!(
        { projectName: "Ghost", tiaVersion: 16 },
        { sessionID: "ses_probe4" },
      ).pipe(Effect.provide(s.mcp))) as { content: string }
      expect(absent.content).toContain("probably not open")
    }))

  it.live("the focus guard arms a one-shot note, the context delivers it once, and scope changes clear it", () =>
    Effect.gen(function* () {
      const s = yield* run({
        stored: {
          [SuperTiaSettings.KEYS.binding("ses_f")]: {
            project: "PLATFORMEN",
            tiaVersion: 18,
            projectPath: "D:/x.ap18",
            plcDevices: ["PLF-02A-PLC"],
            hmiDevices: ["PLF-02A-HMI_MTP700"],
          },
          [SuperTiaSettings.KEYS.binding("ses_nf")]: { project: "PLATFORMEN", tiaVersion: 18 },
        },
      })
      const after = s.after()
      if (!after) return yield* Effect.die("no execute.after hook")
      const call = (sessionID: string, input: Record<string, unknown>, tool = "tia-portal_get_block_content") =>
        after({
          tool,
          input,
          codemode: false,
          sessionID: sessionID,
          agent: "build" as never,
          messageID: "msg_1" as never,
          id: "call_1" as never,
        } as unknown as Parameters<ToolAfterHook>[0])

      // An out-of-focus device arms the note.
      yield* call("ses_f", { plcName: "PLF-01A-PLC" })
      expect(s.storage.get(SuperTiaSettings.KEYS.focusNote("ses_f"))).toEqual({
        device: "PLF-01A-PLC",
        focus: ["PLF-02A-PLC", "PLF-02A-HMI_MTP700"],
      })
      // A focused device and an unbound session never arm or overwrite it.
      yield* call("ses_f", { plcName: "PLF-02A-PLC" })
      yield* call("ses_u", { plcName: "PLF-01A-PLC" })
      expect(s.storage.get(SuperTiaSettings.KEYS.focusNote("ses_f"))).toEqual({
        device: "PLF-01A-PLC",
        focus: ["PLF-02A-PLC", "PLF-02A-HMI_MTP700"],
      })
      expect(s.storage.has(SuperTiaSettings.KEYS.focusNote("ses_u"))).toBe(false)
      // An unfocused binding never arms one either.
      yield* call("ses_nf", { plcName: "PLF-01A-PLC" })
      expect(s.storage.has(SuperTiaSettings.KEYS.focusNote("ses_nf"))).toBe(false)
      // A whole-project sweep with a PLC focus is a violation.
      yield* call("ses_f", {}, "tia-portal_extract_plc_blocks")
      expect(s.storage.get(SuperTiaSettings.KEYS.focusNote("ses_f"))).toEqual({
        device: "(the whole project)",
        focus: ["PLF-02A-PLC", "PLF-02A-HMI_MTP700"],
      })

      // The context hook delivers the note once, model-visibly, and clears it.
      const context = s.context()
      if (!context) return yield* Effect.die("no context hook")
      const event = { sessionID: "ses_f", system: [{ type: "text", text: "prompt" }] } as unknown as Parameters<SessionContextHook>[0]
      yield* context(event)
      const last = event.system[event.system.length - 1] as { type: string; text: string }
      expect(last.type).toBe("text")
      expect(last.text).toContain("<focus_warning>")
      // The sweep was the latest violation, so the delivered note names it (re-arm semantics).
      expect(last.text).toContain("(the whole project)")
      expect(last.text).toContain("PLF-02A-PLC")
      expect(s.storage.has(SuperTiaSettings.KEYS.focusNote("ses_f"))).toBe(false)
      const second = { sessionID: "ses_f", system: [{ type: "text", text: "prompt" }] } as unknown as Parameters<SessionContextHook>[0]
      yield* context(second)
      expect(second.system.some((part) => (part as { text: string }).text.includes("<focus_warning>"))).toBe(false)

      // tia_bind clears a stale note with the fresh scope.
      yield* call("ses_f", { plcName: "PLF-09Z-PLC" })
      expect(s.storage.has(SuperTiaSettings.KEYS.focusNote("ses_f"))).toBe(true)
      const bind = s.tools.find((tool) => tool.name === "tia_bind")!
      yield* bind.execute({ projectName: "PLATFORMEN", tiaVersion: 18 }, { sessionID: "ses_f" }).pipe(
        Effect.provide(s.mcp),
      )
      expect(s.storage.has(SuperTiaSettings.KEYS.focusNote("ses_f"))).toBe(false)
   }))

  it.live("block paths count their first segment as the named device", () =>
    Effect.gen(function* () {
      const s = yield* run({
        stored: {
          [SuperTiaSettings.KEYS.binding("ses_p")]: {
            project: "P",
            tiaVersion: 16,
            plcDevices: ["PLF-01A-PLC"],
          },
        },
      })
      const after = s.after()
      if (!after) return yield* Effect.die("no execute.after hook")
      yield* after({
        tool: "tia-portal_get_block_content",
        input: { blockPath: "PLF-02A-PLC/Blocks/DB_X" },
        codemode: false,
        sessionID: "ses_p",
        agent: "build" as never,
        messageID: "msg_1" as never,
        id: "call_1" as never,
      } as unknown as Parameters<ToolAfterHook>[0])
      expect(s.storage.get(SuperTiaSettings.KEYS.focusNote("ses_p"))).toEqual({
        device: "PLF-02A-PLC",
        focus: ["PLF-01A-PLC"],
      })
    }))
})

  it.live("flips Code Mode per tool: TIA reads script-callable, writes direct-only", () =>
    run({
      seedTools: [
        { id: "tia-portal_list_plcs", name: "tia-portal_list_plcs", options: { codemode: false } },
        { id: "tia-portal_worker_status", name: "tia-portal_worker_status", options: { codemode: false } },
        { id: "tia-portal_update_block_logic", name: "tia-portal_update_block_logic", options: { codemode: false } },
        { id: "tia-portal_merge_sync", name: "tia-portal_merge_sync", options: { codemode: false } },
        { id: "read", name: "read", options: { codemode: false } },
      ],
    }).pipe(
      Effect.map((s) => s.tools),
      Effect.map((tools) => {
        const flag = (id: string) => tools.find((t) => t.id === id)?.options?.codemode
        expect(flag("tia-portal_list_plcs")).toBe(true)
        expect(flag("tia-portal_worker_status")).toBe(true)
        expect(flag("tia-portal_update_block_logic")).toBe(false)
        expect(flag("tia-portal_merge_sync")).toBe(false)
        // non-TIA tools are untouched
        expect(flag("read")).toBe(false)
      }),
    ))

  it.live("injects the session binding into Code Mode TIA tool calls too", () =>
    run({
      stored: {
        [SuperTiaSettings.KEYS.binding("ses_cm")]: { project: "Plant", tiaVersion: 16, projectPath: "D:/Test/Plant.ap16" },
      },
    }).pipe(
      Effect.map((s) => s.before()),
      Effect.flatMap((hook) =>
        Effect.gen(function* () {
          if (!hook) return yield* Effect.die("no execute.before hook")
          const call = { tool: tia("list_plcs"), input: {}, codemode: true, sessionID: "ses_cm" } as unknown as Parameters<ToolBeforeHook>[0]
          yield* hook(call)
          expect(call.input).toEqual({ tiaVersion: 16, projectPath: "D:/Test/Plant.ap16", actor: "ses_cm" })
        }),
      ),
    ))

describe("Super Tia's pure pieces", () => {
  it.live("reads the rules of both files, skips what is missing, and reads a file again only when it changed", () =>
    Effect.gen(function* () {
      const root = yield* Effect.promise(() => fs.mkdtemp(path.join(os.tmpdir(), "supertia-rules-")))
      const globalFile = path.join(root, "rules.md")
      const projectFile = path.join(root, "project", ".supertia", "rules.md")
      yield* Effect.promise(() => fs.mkdir(path.dirname(projectFile), { recursive: true }))
      const files = ruleFiles(root, path.join(root, "project"))
      expect(files).toEqual([globalFile, projectFile])

      expect(yield* readRules(files)).toBe("")
      yield* Effect.promise(() => fs.writeFile(globalFile, "Rule one."))
      expect(yield* readRules(files)).toBe("Rule one.")
      yield* Effect.promise(() => fs.writeFile(projectFile, "Rule two."))
      const cache = new Map()
      expect(yield* readRules(files, cache)).toBe("Rule one.\n\nRule two.")
      expect(cache.size).toBe(2)
      // A file is read again only when its modification time changed.
      yield* Effect.sleep("1100 millis")
      yield* Effect.promise(() => fs.writeFile(globalFile, "Rule one changed."))
      expect(yield* readRules(files, cache)).toBe("Rule one changed.\n\nRule two.")
      yield* Effect.promise(() => fs.writeFile(projectFile, "   \n"))
      expect(yield* readRules(files, cache)).toBe("Rule one changed.")
    }))

  it.live("adds the version only where none is given", () =>
    Effect.sync(() => {
      expect(withVersion({ a: 1 }, 18)).toEqual({ a: 1, tiaVersion: 18 })
      expect(withVersion({ a: 1, tiaVersion: 16 }, 18)).toEqual({ a: 1, tiaVersion: 16 })
      expect(withVersion({ a: 1 }, undefined)).toEqual({ a: 1 })
      expect(withVersion("a string", 18)).toBe("a string")
    }))

  it.live("places the parts around the prompt", () =>
    Effect.sync(() => {
      const plain = [{ type: "text" as const, text: "prompt" }]
      arrange(plain, "", undefined)
      expect(plain.map((part) => part.text)).toEqual(["prompt", expect.stringContaining("<TIA_Portal_Tools>")])
      const system = [{ type: "text" as const, text: "prompt" }]
      arrange(system, "Rule.", undefined)
      expect(system).toHaveLength(4)
      expect(system[0]!.text).toContain("<MANDATORY_USER_RULES>")
      expect(system[1]!.text).toBe("prompt")
      expect(system.at(-1)!.text).toContain("MANDATORY_USER_RULES_REMINDER")
    }))

  it.live("writes the texts of the binding tools", () =>
    Effect.sync(() => {
    expect(bindingOf({ projectName: "P", tiaVersion: 18.9 })).toMatch(/must be a TIA Portal version/)
    expect(bindingOf({ projectName: " ", tiaVersion: 18 })).toContain("must not be empty")
    expect(bindingOf({ projectName: "P", tiaVersion: 21 })).toEqual({ project: "P", tiaVersion: 21 })
    expect(boundText({ project: "P", tiaVersion: 21 })).toContain("No PLC device focus")
    expect(unboundText(undefined)).toContain("was not bound")
    expect(statusText({ worker: { found: false, reason: "not-windows", searched: [] }, server: undefined, binding: undefined, defaultVersion: undefined })).toContain(
      "Windows only",
    )
    expect(
      statusText({
        worker: { found: true, server: "w.exe", foundBy: "program" },
        server: { name: TIA_SERVER, status: { status: "failed", error: "no TIA Portal" } },
        binding: undefined,
        defaultVersion: undefined,
      }),
    ).toContain("failed (no TIA Portal)")
    expect(skillsDirectory(undefined, "/p", "/c")).toBe(path.join("/p", ".supertia", "skills"))
    expect(skillsDirectory("global", "/p", "/c")).toBe(path.join("/c", "skills"))
    }))

  it.live("finds the worker this test names, and nothing when the setting names nothing", () =>
    Effect.sync(() => {
    const previous = process.env.SUPERTIA_WORKER
    try {
      process.env.SUPERTIA_WORKER = import.meta.filename
      // A file with another name is not the worker, and the setting leaves no fallback.
      if (process.platform === "win32") expect(SuperTiaMcpPlugin.locate().found).toBe(false)
      process.env.SUPERTIA_WORKER = path.join(os.tmpdir(), "no-such-worker-dir", "nope.exe")
      const missing = SuperTiaMcpPlugin.locate()
      expect(missing.found).toBe(false)
    } finally {
      if (previous === undefined) delete process.env.SUPERTIA_WORKER
      else process.env.SUPERTIA_WORKER = previous
    }
    }))
})
