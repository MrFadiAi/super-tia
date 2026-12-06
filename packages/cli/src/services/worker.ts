// Super Tia's worker host (SuperTia.McpServer.exe): where it is, and how the command line runs it for the
// commands that are the worker's own (`merge`, `tia approve`, `tia doctor`).

import { locateWorker, workerMissingHelp, type WorkerLocation } from "@opencode/supertia/worker"
import { stableServer } from "@opencode/supertia/worker-stable"
import { Effect } from "effect"
import { spawn } from "node:child_process"
import { existsSync } from "node:fs"
import path from "node:path"

/** Where this Super Tia finds its worker host: the setting, the folder of the program, or the checkout. */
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

/** The options of a command as the words the worker host takes: `--name value`, or `--name` alone. */
export function options(input: Record<string, unknown>, names: readonly string[]): string[] {
  const words: string[] = []
  for (const name of names) {
    const value = input[name]
    if (value === true) words.push("--" + name)
    else if (typeof value === "string" || typeof value === "number") words.push("--" + name, String(value))
    else if (Array.isArray(value)) for (const item of value) words.push("--" + name, String(item))
  }
  return words
}

/**
 * Runs the worker host with the words, showing what it prints, and ends this process with its exit code.
 * The effect never ends: the exit code of TiaMerge's commands (0 to 4) becomes the exit code of `supertia merge`.
 */
export function run(args: readonly string[]): Effect.Effect<never, Error> {
  const location = locate()
  if (!location.found) return Effect.fail(new Error(workerMissingHelp(location)))
  // The same worker the server starts: what an installation bundled runs from its stable copy.
  const server = stableServer(location.foundBy, location.server, (message) => console.error(message))
  return Effect.callback<never, Error>((resume) => {
    const child = spawn(server, args, { stdio: "inherit" })
    child.once("error", (error) => resume(Effect.fail(error)))
    child.once("exit", (code) => {
      // What the command printed is on its way out; let it leave before the process ends.
      process.stdout.write("", () => process.exit(code ?? 1))
    })
  })
}
