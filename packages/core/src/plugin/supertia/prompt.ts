export * as SuperTiaPromptPlugin from "./prompt.js"

import type { Context } from "@opencode/plugin/effect/plugin"
import type { SessionHooks } from "@opencode/plugin/effect/session"
import { TIA_SERVER, merge, rulesBlock, rulesReminder, tiaGuidance } from "@opencode/supertia/prompt"
import type { TiaBinding } from "@opencode/supertia/prompt"
import { Global } from "@opencode/util/global"
import { isRecord } from "@opencode/util/record"
import { Effect } from "effect"
import { readFileSync, statSync } from "node:fs"
import path from "node:path"
import { KEYS, SuperTiaSettings } from "./settings.js"

/** The files that hold the user's rules, in the order they are read: every project, then this project. */
export function ruleFiles(config: string, directory: string) {
  return [path.join(config, "rules.md"), path.join(directory, ".supertia", "rules.md")]
}

type Text = { readonly modified: number; readonly text: string }

/** The rules of the files joined; a file that does not exist or cannot be read adds nothing. A file is read again only when it changed. */
export function readRules(files: readonly string[], cache: Map<string, Text> = new Map()) {
  return Effect.fn("SuperTia.readRules")(function* () {
    const texts: string[] = []
    for (const file of files) {
      const read = yield* Effect.try(() => {
        const modified = statSync(file).mtimeMs
        const known = cache.get(file)
        if (known && known.modified === modified) return known
        const text = { modified, text: readFileSync(file, "utf8") }
        cache.set(file, text)
        return text
      }).pipe(Effect.orElseSucceed(() => undefined))
      if (read?.text.trim()) texts.push(read.text)
    }
    return merge(texts, "\n\n")
  })()
}

/** The input with the TIA Portal version added; the same input when it names one, is no object, or there is no default. */
export function withVersion(input: unknown, version: number | undefined) {
  if (version === undefined || !isRecord(input) || input.tiaVersion !== undefined) return input
  return { ...input, tiaVersion: version }
}

/** Tools whose input schema has no projectPath parameter: the hook must not add one. */
const PATHLESS_TOOLS = new Set(["tia-portal_scan_open_projects", "tia-portal_get_tia_version"])

/**
 * Injects the session's own bound projectPath on TIA tool calls that name none, so each chat's
 * calls carry their own project and the worker's host binding follows the caller instead of
 * staying with whoever bound first (the shared-binding wedge the user-sim swarm measured: one user
 * logged 31 refused reads while other chats moved the pointer).
 */
export function withOwnProjectPath(input: unknown, tool: string, binding: TiaBinding | undefined) {
  if (!binding?.projectPath || !isRecord(input)) return input
  if (input.projectPath !== undefined) return input
  if (PATHLESS_TOOLS.has(tool)) return input
  return { ...input, projectPath: binding.projectPath }
}

/** The device a TIA tool call names, when it names one: the plcName, the deviceName, or the first
 * path segment of blockPath (paths look like "PLC/Blocks/Folder/Name"). */
export function namedDevice(input: unknown): string | undefined {
  if (!isRecord(input)) return undefined
  const name = input.plcName ?? input.deviceName
  if (typeof name === "string" && name.trim()) return name.trim()
  const blockPath = input.blockPath
  if (typeof blockPath === "string" && blockPath.trim()) {
    const first = blockPath.trim().split("/")[0]?.trim()
    if (first) return first
  }
  return undefined
}

/**
 * The focus violation of a TIA tool call against the session's focused devices: the out-of-focus
 * device plus the focus. A violation exists when the binding focuses devices and the call names a
 * device outside them, or sweeps the whole project (extract_plc_blocks naming no plcName) while a
 * PLC focus exists. Undefined when there is nothing to warn about — the session is unbound, the
 * binding focuses no devices, or the call names only focused devices. Warn-only by design: the
 * guard never blocks, never defaults or injects plcName, and unbound chats keep full cross-PLC
 * reads (a bound chat legitimately reads same-station companion PLCs).
 */
export function outOfFocus(
  input: unknown,
  tool: string,
  binding: TiaBinding | undefined,
): { device: string; focus: readonly string[] } | undefined {
  if (!binding) return undefined
  const focus = [...(binding.plcDevices ?? []), ...(binding.hmiDevices ?? [])]
  if (focus.length === 0) return undefined
  if (tool.endsWith("_extract_plc_blocks") && namedDevice(input) === undefined) {
    return { device: "(the whole project)", focus }
  }
  const device = namedDevice(input)
  if (device === undefined) return undefined
  if (focus.some((focused) => focused === device)) return undefined
  return { device, focus }
}

/** The model-visible warning for a focus violation, delivered once through the context hook. */
export function focusWarning(note: { device: string; focus: readonly string[] }): string {
  return `<focus_warning>
The last TIA Portal call reached outside this session's focused devices: it targeted ${note.device}, while this session focuses ${note.focus.join(", ")}.
Stay inside the focus unless the user asks for more; ask before widening the scope, or rebind with tia_bind (plcDevices/hmiDevices).
</focus_warning>`
}

/**
 * Super Tia's parts around OpenCode's own: the user's rules before everything and again as the last
 * thing the model reads, the TIA Portal guidance after the prompt.
 */
export function arrange(system: { type: "text"; text: string }[], rules: string, binding: TiaBinding | undefined) {
  if (rules) system.unshift({ type: "text", text: rulesBlock(rules) })
  system.push({ type: "text", text: tiaGuidance(binding) })
  if (rules) system.push({ type: "text", text: rulesReminder(rules) })
}

/**
 * On every model call: puts Super Tia's instructions around OpenCode's prompt (see `arrange`), and
 * gives a TIA Portal tool call the version of the session's project when it names none.
 */
export const register = Effect.fn("SuperTia.prompt")(function* (
  ctx: Context,
  settings: { readonly defaultVersion: () => number | undefined },
) {
  const global = yield* Global.Service
  const files = ruleFiles(global.config, ctx.location.directory)
  const cache = new Map<string, Text>()
  const binding = (sessionID: string) =>
    Effect.map(ctx.storage.get(KEYS.binding(sessionID)), SuperTiaSettings.binding)

  yield* ctx.session.hook("context", (event: SessionHooks["context"]) =>
    Effect.gen(function* () {
      const rules = yield* readRules(files, cache)
      arrange(event.system, rules, yield* binding(event.sessionID))
      // A focus violation noted by the guard is delivered once, model-visibly, here: content parts
      // on inner tool results are invisible to Code Mode scripts, so the next model step is the
      // reliable surface. Each new violation re-arms the note.
      const note = yield* Effect.map(ctx.storage.get(KEYS.focusNote(event.sessionID)), (value) =>
        isRecord(value) && typeof value.device === "string" && Array.isArray(value.focus)
          ? { device: value.device, focus: value.focus.filter((f): f is string => typeof f === "string") }
          : undefined,
      )
      if (note) {
        event.system.push({ type: "text", text: focusWarning(note) })
        yield* ctx.storage.remove(KEYS.focusNote(event.sessionID))
      }
    }).pipe(Effect.catch(() => Effect.void)),
  )

  yield* ctx.tool.hook("execute.before", (event) =>
    Effect.gen(function* () {
      // Code Mode scripts get the same binding injection as chat calls: a scripted read names no
      // version/path and must land on the session's project, exactly like a chat tool call.
      if (!event.tool.startsWith(`${TIA_SERVER}_`)) return
      const bound = yield* binding(event.sessionID)
      // A session with no binding of its own reads the project the app remembers, as the app's calls do (parity).
      const last = yield* Effect.map(ctx.storage.get(KEYS.lastBinding), SuperTiaSettings.binding)
      const version = bound?.tiaVersion ?? last?.tiaVersion ?? settings.defaultVersion()
      const input = withVersion(event.input, version)
      const next = withOwnProjectPath(input, event.tool, bound)
      // The audit actor is the session id, injected here so the model cannot spoof it
      // (a hand-crafted MCP client still can - a documented trust level, not a guarantee).
      const actorInput: Record<string, unknown> = { ...(next as Record<string, unknown>), actor: event.sessionID }
      event.input = actorInput as typeof event.input
    }).pipe(Effect.catch(() => Effect.void)),
  )

  // The warn-only focus guard: a call that reaches outside the session's focused devices arms a
  // one-shot note the next model step reads (see the context hook). It never blocks, never
  // defaults or injects plcName, and never fires for unbound or unfocused sessions.
  yield* ctx.tool.hook("execute.after", (event) =>
    Effect.gen(function* () {
      const bound = yield* binding(event.sessionID)
      if (!bound) return
      const violation = outOfFocus(event.input, event.tool, bound)
      if (!violation) return
      // Each new violation re-arms the note: the model reads the latest one.
      yield* ctx.storage.set(KEYS.focusNote(event.sessionID), violation)
    }).pipe(Effect.catch(() => Effect.void)),
  )
})
