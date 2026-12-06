// The worker of an installation on the real disk, copied to the folder that stays (see `stableWorker` in
// worker.ts): what the server plugin and the commands of the command line share.

import { createHash } from "node:crypto"
import { copyFileSync, existsSync, mkdirSync, readdirSync, readFileSync } from "node:fs"
import os from "node:os"
import path from "node:path"
import { type StableWorker, stableWorker } from "./worker.js"

/** Where the copies of the worker builds live: with Super Tia's other state of this user. */
export function stableHome(env: Readonly<Record<string, string | undefined>> = process.env): string {
  return path.join(env.LOCALAPPDATA ?? path.join(os.homedir(), ".local", "share"), "SuperTia", "worker")
}

/**
 * Copies the worker build of an installation to the stable folder when it is not there yet, and says from where
 * the worker is started. Throws when a file cannot be read or written: the caller then starts the installation's
 * own worker.
 */
export function stable(source: string, home = stableHome()): StableWorker {
  return stableWorker({
    source,
    home,
    list: (directory) =>
      existsSync(directory)
        ? readdirSync(directory, { recursive: true, withFileTypes: true })
            .filter((entry) => entry.isFile())
            .map((entry) => path.relative(directory, path.join(entry.parentPath, entry.name)))
        : [],
    read: (file) => readFileSync(file),
    // A copy keeps the modification date of the starter, which is what TIA Portal trusts.
    copy: (from, to) => copyFileSync(from, to),
    makeDirectory: (directory) => mkdirSync(directory, { recursive: true }),
    exists: existsSync,
    join: path.join,
    dirname: path.dirname,
    sha256: (content) => createHash("sha256").update(content).digest("hex"),
    encode: (text) => new TextEncoder().encode(text),
  })
}

/**
 * Where the worker is started from: what an installation or a packaged desktop app bundled runs from its stable
 * copy; what the user named, and a source checkout, run where they are. `log` hears what was done. When the copy
 * fails, the installation's own worker is started and `log` hears why.
 */
export function stableServer(
  foundBy: string,
  server: string,
  log: (message: string, data: Readonly<Record<string, unknown>>) => void = () => {},
): string {
  if (foundBy !== "bundled" && foundBy !== "resources" && foundBy !== "program") return server
  try {
    const copy = stable(path.dirname(server))

    log("Super Tia: the TIA Portal worker runs from its stable copy", {
      state: copy.state,
      server: copy.server,
      starter: copy.starter,
    })
    return copy.server
  } catch (cause) {
    log("Super Tia: the worker could not be copied to its stable folder, so the installation's own is started", {
      error: String(cause),
    })
    return server
  }
}
