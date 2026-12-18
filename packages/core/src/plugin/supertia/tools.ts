export * as SuperTiaToolsPlugin from "./tools.js"

import { ToolFailure } from "@opencode/ai/effect"
import type { Context } from "@opencode/plugin/effect/plugin"
import type { WorkerLocation } from "@opencode/supertia/worker"
import type { Mcp as McpSchema } from "@opencode/schema/mcp"
import { TIA_SERVER, agentDescription } from "@opencode/supertia/prompt"
import {
  NAME as SKILL_NAME,
  SKILL_ERRORS,
  SKILL_FILE,
  availableSkills,
  formatSkillInfo,
  formatSkillList,
  formatSkillSearch,
  parseSkillDocument,
  searchSkills,
  skillDocument,
  validNewName,
  type SkillSummary,
} from "@opencode/supertia/skills"
import { workerMissingHelp } from "@opencode/supertia/worker"
import { Effect, Schema } from "effect"
import { cp, mkdir, readFile, readdir, rm, writeFile } from "node:fs/promises"
import path from "node:path"
import { Mcp } from "../../mcp/index.js"
import { SuperTiaSettings } from "./settings.js"

const failure = (message: string, error?: unknown) => new ToolFailure({ message, error })

const text = (value: string) => ({ output: { text: value }, content: value })

/** As the server sees it: the status, with the reason when it failed. */
const serverStatus = (status: McpSchema.Status) =>
  status.status === "failed" ? `failed (${status.error ?? "no reason given"})` : status.status

// ---------------------------------------------------------------- tia_status

/** What Super Tia knows about the worker, the TIA Portal tools and the session's binding. */
export function statusText(input: {
  readonly worker: WorkerLocation
  /** The MCP server's status; undefined when it is not registered. */
  readonly server: McpSchema.Server | undefined
  readonly binding: SuperTiaSettings.Binding | undefined
  readonly defaultVersion: number | undefined
}) {
  const lines = [
    agentDescription,
    input.worker.found
      ? `TIA Portal worker: ${input.worker.server}`
      : "TIA Portal worker: not found, so the TIA Portal tools are not available.",
  ]
  if (!input.worker.found) lines.push(workerMissingHelp(input.worker))
  if (input.server) lines.push(`TIA Portal tools (MCP server ${TIA_SERVER}): ${serverStatus(input.server.status)}`)
  if (input.binding)
    lines.push(
      `This session is bound to TIA Portal V${input.binding.tiaVersion} project "${input.binding.project}"${
        input.binding.plcDevices?.length ? `, PLC devices: ${input.binding.plcDevices.join(", ")}` : ""
      }${input.binding.hmiDevices?.length ? `, HMI devices: ${input.binding.hmiDevices.join(", ")}` : ""}.`,
    )
  else if (input.defaultVersion !== undefined)
    lines.push(`TIA Portal tool calls that name no version use tiaVersion=${input.defaultVersion}.`)
  else
    lines.push(
      "This session is bound to no TIA Portal project: pass tiaVersion (tia-portal_scan_open_projects returns it) or bind one with tia_bind.",
    )
  return lines.join("\n")
}

// ---------------------------------------------------------------- tia_bind / tia_unbind

const BindInput = Schema.Struct({
  projectName: Schema.String,
  projectPath: Schema.optional(Schema.String),
  tiaVersion: Schema.Union([Schema.Number, Schema.String]),
  plcDevices: Schema.optional(Schema.Array(Schema.String)),
  hmiDevices: Schema.optional(Schema.Array(Schema.String)),
  plcNameMap: Schema.optional(Schema.Record(Schema.String, Schema.String)),
})

/** The binding a tia_bind call asks for; a message instead when the version is not one. */
export function bindingOf(input: { tiaVersion: number | string; projectName: string; projectPath?: string; plcDevices?: readonly string[]; hmiDevices?: readonly string[]; plcNameMap?: Readonly<Record<string, string>> }): SuperTiaSettings.Binding | string {
  const raw = input.tiaVersion
  const parsed = typeof raw === "string" ? Number(raw.trim()) : raw
  const version = Math.trunc(parsed)
  if (!Number.isInteger(parsed) || version < 10 || version > 99)
    return "tiaVersion must be a TIA Portal version such as 16, 18 or 21 (as a number; a quoted \"" + String(raw) + "\" will be accepted only if it holds a whole number)."
  if (!input.projectName.trim()) return "projectName must not be empty."
  return {
    project: input.projectName.trim(),
    tiaVersion: version,
    ...(input.projectPath?.trim() ? { projectPath: input.projectPath.trim() } : {}),
    ...(input.plcDevices?.length ? { plcDevices: input.plcDevices } : {}),
    ...(input.hmiDevices?.length ? { hmiDevices: input.hmiDevices } : {}),
    ...(input.plcNameMap && Object.keys(input.plcNameMap).length > 0 ? { plcNameMap: input.plcNameMap } : {}),
  }
}

export function boundText(binding: SuperTiaSettings.Binding) {
  return [
    `This session is now bound to TIA Portal V${binding.tiaVersion} project "${binding.project}".`,
    `Every TIA Portal tool call that names no version now gets tiaVersion=${binding.tiaVersion}.`,
    binding.plcDevices?.length
      ? `Work only on these PLC devices: ${binding.plcDevices.join(", ")}.`
      : "No PLC device focus: all PLCs of the project may be used.",
    ...(binding.hmiDevices?.length ? [`Work only on these HMI devices: ${binding.hmiDevices.join(", ")}.`] : []),
  ].join("\n")
}

export function unboundText(known: SuperTiaSettings.Binding | undefined) {
  if (!known) return "This session was not bound to a TIA Portal project."
  return `The binding to TIA Portal V${known.tiaVersion} project "${known.project}" is removed. Pass tiaVersion on TIA Portal tool calls, or bind another project with tia_bind.`
}

// ---------------------------------------------------------------- live check

/**
 * The live line for a fresh tia_bind: whether the project is actually open in the bound TIA
 * version right now. `answer` is the probe tool's text, or undefined when the probe did not
 * answer within its deadline - a busy or wedged worker must never fail the bind, so the line
 * then says the check was skipped and tells the model how to verify itself.
 */
export function liveCheckLine(probe: { tool: "get_project_status" | "tia-portal_scan_open_projects"; answer: string | undefined }, projectName: string): string {
  if (probe.answer === undefined)
    return "Live check skipped: the TIA Portal worker did not answer within 25 s (busy?). Call get_project_status to check the open state yourself."
  if (probe.tool === "get_project_status") {
    const match = probe.answer.match(/"isOpen"\s*:\s*(true|false)/i)
    if (!match) return "Live check could not be read (no isOpen in the answer) - call get_project_status to check the open state yourself."
    if (match[1] === "true") return "✓ Live check: the project is open in TIA Portal."
    return "⚠ Live check: the project is NOT open in TIA Portal. Open it with preview_open_project + open_project (confirm=true and the safetyToken) before any project tool call."
  }
  const mentioned = probe.answer.toLowerCase().includes(projectName.toLowerCase())
  if (mentioned) return "✓ Live check: the project appears among the open projects of the bound TIA version (scan answered)."
  return "⚠ Live check: the scan found no project with this name - the project is probably not open. Open it with preview_open_project + open_project before any project tool call."
}

// ---------------------------------------------------------------- skills

const SkillsInput = Schema.Struct({
  action: Schema.Literals(["list", "search", "info", "create", "install", "uninstall"]),
  id: Schema.optional(Schema.String),
  query: Schema.optional(Schema.String),
  description: Schema.optional(Schema.String),
  body: Schema.optional(Schema.String),
  path: Schema.optional(Schema.String),
  /** `project` keeps the skill in this project's `.supertia/skills` (the default); `global` in the user's config folder. */
  scope: Schema.optional(Schema.Literals(["project", "global"])),
  overwrite: Schema.optional(Schema.Boolean),
})
type SkillsInput = typeof SkillsInput.Type

/** Where the skills of a scope live. */
export function skillsDirectory(scope: "project" | "global" | undefined, project: string, config: string) {
  return path.join(scope === "global" ? config : path.join(project, ".supertia"), "skills")
}

/** Reads a file; undefined when there is none. */
const read = (file: string) => Effect.tryPromise(() => readFile(file, "utf8")).pipe(Effect.orElseSucceed(() => undefined))

const skills = Effect.fn("SuperTia.skills")(function* (
  ctx: Context,
  input: SkillsInput,
  options: { readonly directory: string; readonly skills: () => Effect.Effect<SkillSummary[], ToolFailure> },
) {
  if (input.action === "list") return text(formatSkillList(yield* options.skills()))

  if (input.action === "search") {
    const query = input.query?.trim() ?? ""
    if (!query) return yield* failure(SKILL_ERRORS.emptyQuery)
    return text(formatSkillSearch(query, searchSkills(yield* options.skills(), query)))
  }

  if (input.action === "info") {
    const found = (yield* options.skills()).find((skill) => skill.id === input.id || skill.name === input.id)
    if (!found) return yield* failure(`Skill '${input.id}' not found. ${availableSkills(yield* options.skills())}`)
    return text(formatSkillInfo(found))
  }

  if (input.action === "create") {
    const name = input.id?.trim() ?? ""
    const invalid = validNewName(name)
    if (invalid) return yield* failure(invalid)
    const description = input.description?.trim() ?? ""
    if (!description) return yield* failure(SKILL_ERRORS.emptyDescription)
    const target = path.join(options.directory, name)
    if ((yield* read(path.join(target, SKILL_FILE))) !== undefined && !input.overwrite)
      return yield* failure(SKILL_ERRORS.exists(name))
    const document = skillDocument({ name, description, body: input.body ?? "" })
    yield* Effect.tryPromise(async () => {
      await mkdir(target, { recursive: true })
      await writeFile(path.join(target, SKILL_FILE), document, "utf8")
    })
    yield* ctx.skill.reload()
    return text(`Successfully created skill '${name}'.`)
  }

  if (input.action === "install") {
    const source = input.path?.trim() ?? ""
    if (!source) return yield* failure("Error: path is required: the folder that holds the skill, or its SKILL.md.")
    const folder = path.extname(source).toLowerCase() === ".md" ? path.dirname(source) : source
    const document = yield* read(path.join(folder, SKILL_FILE))
    if (document === undefined) return yield* failure(`Error: No ${SKILL_FILE} found in '${folder}'.`)
    const parsed = parseSkillDocument(document)
    if (!parsed) return yield* failure(`Error: '${SKILL_FILE}' in '${folder}' has no name and description in its front matter.`)
    const invalid = validNewName(parsed.name)
    if (invalid) return yield* failure(invalid)
    const target = path.join(options.directory, parsed.name)
    const exists = (yield* read(path.join(target, SKILL_FILE))) !== undefined
    if (exists && !input.overwrite) return yield* failure(SKILL_ERRORS.exists(parsed.name))
    yield* Effect.tryPromise(async () => {
      await mkdir(options.directory, { recursive: true })
      if (exists) await rm(target, { recursive: true, force: true })
      await cp(folder, target, { recursive: true })
    })
    yield* ctx.skill.reload()
    return text(`Successfully installed skill '${parsed.name}' from '${folder}'.`)
  }

  const name = input.id?.trim() ?? ""
  if (!SKILL_NAME.test(name)) return yield* failure(SKILL_ERRORS.invalidName)
  const target = path.join(options.directory, name)
  if ((yield* Effect.tryPromise(() => readdir(target)).pipe(Effect.orElseSucceed(() => undefined))) === undefined)
    return yield* failure(SKILL_ERRORS.missingSkill(name))
  yield* Effect.tryPromise(() => rm(target, { recursive: true, force: true }))
  yield* ctx.skill.reload()
  return text(`Successfully uninstalled skill '${name}'.`)
})

// ---------------------------------------------------------------- registration

const Text = Schema.Struct({ text: Schema.String })

/** Super Tia's own tools: the worker's state, the session's TIA binding, and the skill tools. */
export const register = Effect.fn("SuperTia.tools")(function* (
  ctx: Context,
  options: {
    readonly worker: WorkerLocation
    readonly project: string
    readonly config: string
    readonly defaultVersion: () => number | undefined
  },
) {
  const mcpSvc = yield* Mcp.Service
  yield* ctx.tool.transform((editor) => {
    editor.add({
      name: "tia_status",
      options: { codemode: false },
      description:
        "Show whether Super Tia's TIA Portal worker is installed and connected, which TIA Portal project this session is bound to, and how to fix a missing worker. Read-only; call it first when a TIA Portal tool fails or is missing.",
      input: Schema.Struct({}),
      output: Text,
      execute: (_input, context) =>
        Effect.gen(function* () {
          const binding = SuperTiaSettings.binding(yield* ctx.storage.get(SuperTiaSettings.KEYS.binding(context.sessionID)))
          const server = (yield* ctx.mcp.list()).data.find((item) => item.name === TIA_SERVER)
          return text(statusText({ worker: options.worker, server, binding, defaultVersion: options.defaultVersion() }))
        }).pipe(Effect.mapError((error) => failure("Could not read the TIA Portal status", error))),
    })
    editor.add({
      name: "tia_bind",
      options: { codemode: false },
      description:
        "Bind this session to a TIA Portal project: every tia-portal tool call that names no version then gets its tiaVersion, and the model is told which project and devices to work on. Call it after tia-portal_scan_open_projects when the user wants to work on a project, optionally with a device scope.",
      input: BindInput,
      output: Text,
      execute: (input, context) =>
        Effect.gen(function* () {
          const binding = bindingOf(input)
          if (typeof binding === "string") return text("Error: " + binding)
          yield* ctx.storage.set(SuperTiaSettings.KEYS.binding(context.sessionID), binding)
          // The binding becomes what the app remembers too, as the picker's binding does: a session with none
          // of its own reads this project (connect once), until the user forgets it.
          yield* ctx.storage.set(SuperTiaSettings.KEYS.lastBinding, binding)
          // A fresh binding is a new scope: a stale focus warning must never contradict it.
          yield* ctx.storage.remove(SuperTiaSettings.KEYS.focusNote(context.sessionID))
          const probe = binding.projectPath
            ? { tool: "get_project_status" as const, args: { projectPath: binding.projectPath, tiaVersion: binding.tiaVersion } }
            : { tool: "tia-portal_scan_open_projects" as const, args: { tiaVersion: binding.tiaVersion } }
          const raw = yield* mcpSvc
            .callTool({ server: TIA_SERVER, name: probe.tool, args: probe.args })
            .pipe(
              Effect.timeout("25 seconds"),
              Effect.catchCause((_) => Effect.succeed(undefined)),
            )
          const probed = raw && !raw.isError ? raw.content.flatMap((part) => (part.type === "text" ? [part.text] : [])).join("\n") : undefined
          return text(boundText(binding) + "\n" + liveCheckLine({ tool: probe.tool, answer: probed }, binding.project))
        }).pipe(Effect.mapError((error) => failure("Could not bind the session", error))),
    })
    editor.add({
      name: "tia_unbind",
      options: { codemode: false },
      description: "Remove this session's binding to a TIA Portal project.",
      input: Schema.Struct({}),
      output: Text,
      execute: (_input, context) =>
        Effect.gen(function* () {
          const key = SuperTiaSettings.KEYS.binding(context.sessionID)
          const known = SuperTiaSettings.binding(yield* ctx.storage.get(key))
          yield* ctx.storage.remove(key)
          // forget: the app-wide memory goes too, so nothing steers new sessions (as the panel's Unbind does).
          yield* ctx.storage.remove(SuperTiaSettings.KEYS.lastBinding)
          yield* ctx.storage.remove(SuperTiaSettings.KEYS.focusNote(context.sessionID))
          return text(unboundText(known))
        }).pipe(Effect.mapError((error) => failure("Could not remove the binding", error))),
    })
    editor.add({
      name: "skills",
      options: { codemode: false },
      description: [
        "Manage Super Tia's skills (SKILL.md playbooks the agent loads with the skill tool):",
        "list them, search them by keyword, read a skill's description, create a new skill, install one from a folder on this computer, or uninstall one.",
        "New skills go to this project's .supertia/skills unless scope is global.",
      ].join(" "),
      input: SkillsInput,
      output: Text,
      execute: (input) =>
        skills(ctx, input, {
          directory: skillsDirectory(input.scope, options.project, options.config),
          skills: () =>
            ctx.skill.list().pipe(
              Effect.mapError((error) => failure("Could not list the skills", error)),
              Effect.map(
                (result) =>
                  result.data.map((item) => ({
                    id: item.id,
                    name: item.name,
                    description: item.description ?? "",
                    location: item.path,
                  })),
              ),
            ),
        }).pipe(Effect.mapError((error) => failure("The skills tool failed", error))),
    })
  })
})
