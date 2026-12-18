import type { ServerRef } from "@opencode/plugin/gui"
import type { Binding, Settings } from "@opencode/schema/supertia"

/** What `get_project_status` tells of the project a TIA Portal version has open; undefined when it could not be read. */
export type ProjectStatus = { isOpen?: boolean; name?: string; path?: string; isModified?: boolean | null }

import { Supertia } from "@opencode/schema/supertia"

/** What a tool's arguments are made of: JSON, and `undefined` for what is left out. */
export type Argument = string | number | boolean | null | undefined | readonly Argument[] | { readonly [name: string]: Argument }

/** The arguments of a call into the worker, each named as its tool takes it. */
export type Args = Readonly<Record<string, Argument>>

/**
 * Super Tia's RPC on a server, called in a directory (a session's workspace; the local server's own when none is
 * given). The signal ends a call when its caller goes away. Read `server` from the live ref on every call: a
 * restarted server gets a new client under the same id.
 *
 * A directory the server has never served loads its plugin in the background, and the first call into it answers
 * "RPC unavailable". Every call here waits for that load once and retries, so a brand-new project folder works on
 * the first click — the binding of a chat that was just started in it, for example.
 */
export function api(server: ServerRef, directory: string | undefined, signal?: AbortSignal) {
  const options = { location: directory ? { directory } : undefined, signal }
  const rpc = server.client.rpc(Supertia.Definition)

  const once = async <T>(run: () => Promise<T>): Promise<T> => {
    try {
      return await run()
    } catch (cause) {
      if (!unloaded(cause)) throw cause

      await ready(server, directory)

      return await run()
    }
  }

  return {
    /** The worker, the TIA Portal tools, the settings and the binding of a session. */
    status: (sessionID?: string) => once(() => rpc.status({ sessionID }, options)),
    /** One call into the worker; `approve` is given only after the user answered the tool's question. */
    tool: (tool: string, args?: Args, more: { sessionID?: string; approve?: boolean } = {}) => once(() => rpc.tool({ tool, args, ...more }, options)),
    /** The project a TIA Portal version has open: its name, its file and whether it has unsaved changes. */
    projectStatus: (tiaVersion: number) =>
      once(() => rpc.tool({ tool: "get_project_status", args: { tiaVersion } }, options)).then((answer) => data<{ project?: ProjectStatus }>(answer.text)?.project),
    settings: (settings: Settings) => once(() => rpc.settings({ settings }, options)),
    binding: (sessionID: string, binding: Binding | null, forget?: boolean) => once(() => rpc.binding({ sessionID, binding, forget }, options)),
    /** The global rules file; with `text`, that becomes its content. */
    rules: (text?: string) => once(() => rpc.rules(text === undefined ? {} : { text }, options)),
    presets: () => once(() => rpc.presets({}, options)),
    presetAdd: (preset: string, token?: string) => once(() => rpc.presetAdd({ preset, token }, options)),
    importPreview: (folder?: string) => once(() => rpc.importPreview(folder ? { folder } : {}, options)),
    importApply: (input: { folder?: string; model?: boolean; rules?: boolean }) => once(() => rpc.importApply(input, options)),
    docsStatus: () => once(() => rpc.docsStatus({}, options)),
    /** Starts indexing; without paths, the sources of the last run. */
    docsIndex: (paths?: readonly string[], reindex?: boolean) =>
      once(() => rpc.docsIndex(paths ? { paths: [...paths], reindex } : { reindex }, options)),
    docsSearch: (input: { query: string; top_k?: number; source_filter?: string; max_distance?: number }) =>
      once(() => rpc.docsSearch(input, options)),
    /** Follows the changes of the settings and of the sessions' bindings of this directory; the answer ends it. */
    changes: (onEvent: (event: { sessionID?: string }) => void) => rpc.events.on("changed", (event) => onEvent(event.data)),
  }
}

/** The answer of a worker tool that gives data: its JSON, parsed; `undefined` for an error text or anything else. */
export function data<T = unknown>(text: string): T | undefined {
  const trimmed = text.trim()

  if (!trimmed.startsWith("{") && !trimmed.startsWith("[")) return undefined

  try {
    // SAFETY: every caller names the type its tool answers with, and the worker answers that tool as JSON of it.
    return JSON.parse(trimmed) as T
  } catch {
    return undefined
  }
}


/**
 * What went wrong in a call, as one line: the message of an Error, or that of a plain object a client rejected with
 * (a request made before the app was connected, for example), else the value as text.
 */
export const message = (cause: unknown) => {
  if (cause instanceof Error) return cause.message
  const detail = cause instanceof Object && "message" in cause ? String(cause.message) : ""

  return detail && detail !== "[object Object]" ? detail : String(cause)
}

/** True when a call failed because the server's Super Tia plugin is not loaded yet: a server that just started loads its plugins in the background. */
export const unloaded = (cause: unknown) => cause instanceof Object && "type" in cause && cause.type === "rpc.unavailable"

/**
 * Lets the server's Super Tia plugin finish loading, by asking for its status until a call gets through (or fails for
 * another reason). Ends after twenty seconds at the latest, so nothing waits forever.
 */
export async function ready(server: ServerRef, directory: string | undefined): Promise<void> {
  // The probe goes straight through the raw client: through api().status() it would recurse — every
  // failed probe is "unloaded", and once() would answer that with ready() again — which is how one
  // waiting call turned into hundreds of thousands of status calls.
  const probe = server.client.rpc(Supertia.Definition)
  const options = { location: directory ? { directory } : undefined }

  for (let tries = 0; tries < 100; tries++) {
    const waiting = await probe.status({ sessionID: undefined }, options).then(
      () => false,
      (cause: unknown) => unloaded(cause),
    )

    if (!waiting) return
    await new Promise((resolve) => setTimeout(resolve, 200))
  }
}

/** The reason a tool or the RPC gives with its "Error: ..."; undefined when the text is an answer. */
export const failure = (text: string) =>
  text.trimStart().startsWith("Error:") ? text.trimStart().slice("Error:".length).trim() : undefined


/** One project TIA Portal has open, as `scan_open_projects` lists it. */
export type OpenProject = {
  name: string
  version?: number
  displayName?: string
  plcNames?: string[]
  deviceNames?: string[]
  plcDevices?: { deviceName: string; softwareName: string }[]
  /** Additive (newer worker): device↔software pairs of the project's HMI panels. Absent on an older worker's payload. */
  hmiDevices?: { deviceName: string; softwareName: string }[]
  blockCount?: number
  tagTableCount?: number
  error?: string
  /** True when the TIA Portal of the version does not trust the worker yet: nothing was read from it. */
  needsApproval?: boolean
  /** The open project itself, read with the scan; absent when the worker gave none (the caller then asks for it). */
  projectName?: string
  projectPath?: string
  isModified?: boolean
}

/** One PLC of the bound project, as `list_plcs` lists the PLCs. */
export type Plc = { deviceName: string; plcName: string; blockCount: number; tagTableCount: number; typeCount: number }

/** One block of a PLC, as `list_blocks` lists them. */
export type Block = {
  name: string
  blockType: string
  number: number
  programmingLanguage: string
  path: string
  isConsistent?: boolean
  isKnowHowProtected?: boolean
  isStale?: boolean
}

/** One tag table with its tags, as `list_tag_tables` gives it. */
export type TagTable = {
  name: string
  folderPath: string
  isDefault: boolean
  tags: { name: string; dataType: string; logicalAddress: string; comment?: string | null }[]
  userConstants: { name: string; dataType?: string; value?: string }[]
}

/** The name of a project file: `Plant.ap18` of `D:\Proj\Plant.ap18`; the whole text when there is no separator. */
export function baseName(file: string | undefined) {
  if (!file) return ""
  const cut = Math.max(file.lastIndexOf("\\"), file.lastIndexOf("/"))

  return cut === -1 ? file : file.slice(cut + 1)
}
