export * as SuperTiaMcpPlugin from "./mcp.js"

import type { Context } from "@opencode/plugin/effect/plugin"
import { TIA_SERVER, codemodeCallable } from "@opencode/supertia/prompt"
import type { WorkerLocation } from "@opencode/supertia/worker"
import { locateWorker, workerMcpConfig } from "@opencode/supertia/worker"
import { stableServer } from "@opencode/supertia/worker-stable"
import { Effect } from "effect"
import { existsSync } from "node:fs"
import path from "node:path"

/** Where this Super Tia finds its worker. */
export function locate(): WorkerLocation {
  return locateWorker({
    env: process.env,
    platform: process.platform,
    executablePath: process.execPath,
    resourcesPath: (process as NodeJS.Process & { resourcesPath?: string }).resourcesPath,
    sourceDirectory: import.meta.dir,
    exists: (file) => existsSync(file),
    resolve: path.resolve,
    join: path.join,
    dirname: path.dirname,
    basename: path.basename,
  })
}

/**
 * Starts Super Tia's TIA Portal worker as the MCP server `tia-portal`, so its tools are there without
 * any configuration. What the user configured for that name wins, including `disabled: true`.
 * Returns where the worker is, for the `tia_status` tool.
 */
export const register = Effect.fn("SuperTia.mcp")(function* (ctx: Context) {
  const result = locate()
  if (!result.found) {
    yield* Effect.logInfo("Super Tia: the TIA Portal tools are off, the worker was not found", {
      reason: result.reason,
    })
    return result
  }
  // What an installation bundled runs from its stable copy, so TIA Portal keeps trusting the starter across updates.
  const notes: { readonly message: string; readonly data: Readonly<Record<string, unknown>> }[] = []
  const server = stableServer(result.foundBy, result.server, (message, data) => notes.push({ message, data }))

  for (const note of notes) yield* Effect.logInfo(note.message, note.data)
  yield* ctx.mcp.transform((editor) => {
    if (editor.get(TIA_SERVER)) return
    // Reads, previews and status tools are Code Mode script-callable (automations run them);
    // the per-tool flip below keeps every write tool direct-only.
    editor.set(TIA_SERVER, { ...workerMcpConfig(server), codemode: true })
  })
  // One per-tool flip on every registry build: tia-portal_ tools get codemode from the same
  // lists the permission rules use, so the flag can never drift from them.
  yield* ctx.tool.transform((editor) => {
    for (const tool of editor.list()) {
      if (!tool.id.startsWith(`${TIA_SERVER}_`)) continue
      const callable = codemodeCallable(tool.id.slice(TIA_SERVER.length + 1))
      if (tool.options?.codemode === callable) continue
      editor.update(tool.id, (t) => {
        t.options = { ...t.options, codemode: callable }
      })
    }
  })
  return { ...result, server }
})
