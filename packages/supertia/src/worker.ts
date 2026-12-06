// Where Super Tia finds its TIA Portal worker (the C# program that talks to TIA Portal over Openness)
// and how it is started as an MCP server. Pure: everything it looks at is passed in, so it is tested
// with a fake file system.

import type { Mcp } from "@opencode/schema/mcp"

export const SERVER = "SuperTia.McpServer.exe"

export type WorkerLocationInput = {
  /** The environment; `SUPERTIA_WORKER` names the worker explicitly and `SUPERTIA_WORKER_FOLDER` the folder a desktop app bundles. */
  readonly env: Readonly<Record<string, string | undefined>>
  readonly platform: string
  /** The running program (the `supertia` executable, or bun in a source checkout). */
  readonly executablePath: string
  /** Electron's `process.resourcesPath` in a packaged desktop app. */
  readonly resourcesPath?: string
  /** This package's folder in a source checkout. */
  readonly sourceDirectory: string
  readonly exists: (path: string) => boolean
  readonly resolve: (path: string) => string
  readonly join: (...parts: string[]) => string
  readonly dirname: (path: string) => string
  readonly basename: (path: string) => string
}

export type WorkerLocation =
  | { readonly found: true; readonly server: string; readonly foundBy: "setting" | "bundled" | "resources" | "program" | "checkout" }
  | {
      readonly found: false
      readonly reason: "not-windows" | "not-found"
      readonly searched: readonly string[]
    }

/**
 * The worker, in this order: the `SUPERTIA_WORKER` setting (the program itself or its folder), the
 * worker folder a desktop app names for its server (`SUPERTIA_WORKER_FOLDER`), the `worker` folder of a
 * packaged desktop app, the `worker` folder next to the running program, and a source checkout (the
 * nearest folder above this package that has `worker\bin\Release` or `worker\bin\Debug`). TIA Portal runs
 * on Windows only; elsewhere nothing is looked for.
 * A setting that leads nowhere is reported as such: the other places are not tried, so a wrong
 * path is never silently replaced by another worker.
 */
export function locateWorker(input: WorkerLocationInput): WorkerLocation {
  if (input.platform !== "win32") return { found: false, reason: "not-windows", searched: [] }

  const searched: string[] = []
  const candidate = (file: string) => {
    const resolved = input.resolve(file)
    searched.push(resolved)
    // Every found path is absolute and in the platform's spelling, whoever named it.
    return input.exists(file) ? resolved : undefined
  }
  // A path without an extension may be the program (its `.exe` is added) or its folder.
  const programOrFolder = (value: string) => {
    const trimmed = value.trim()
    if (!trimmed) return
    if (input.basename(trimmed).toLowerCase().endsWith(".exe")) return candidate(trimmed)
    const file = candidate(input.join(trimmed, SERVER))
    return file ?? candidate(`${trimmed}.exe`)
  }

  const setting = input.env.SUPERTIA_WORKER ?? input.env.OPENCODE_SUPERTIA_WORKER
  if (setting?.trim()) {
    const bySetting = programOrFolder(setting)
    return bySetting
      ? { found: true, server: bySetting, foundBy: "setting" }
      : { found: false, reason: "not-found", searched }
  }

  // The desktop app starts a copy of its command line program from another folder, where the worker does not lie
  // next to it, so it names the worker folder it bundles in the environment of that process. A folder that leads
  // nowhere is no error: the other places are tried.
  const bundled = input.env.SUPERTIA_WORKER_FOLDER?.trim()
  if (bundled) {
    const file = candidate(input.join(bundled, SERVER))
    if (file) return { found: true, server: file, foundBy: "bundled" }
  }

  // Every other place is read under its root, so that a working directory called `worker` is never
  // mistaken for the worker.
  const fixed = (root: string) => candidate(input.join(root, "worker", SERVER))
  if (input.resourcesPath) {
    const file = fixed(input.resourcesPath)
    if (file) return { found: true, server: file, foundBy: "resources" }
  }
  const byProgram = fixed(input.dirname(input.executablePath))
  if (byProgram) return { found: true, server: byProgram, foundBy: "program" }

  let directory = input.dirname(input.sourceDirectory)
  for (;;) {
    const file =
      candidate(input.join(directory, "worker", "bin", "Release", SERVER)) ??
      candidate(input.join(directory, "worker", "bin", "Debug", SERVER))
    if (file) return { found: true, server: file, foundBy: "checkout" }
    const parent = input.dirname(directory)
    if (parent === directory) return { found: false, reason: "not-found", searched }
    directory = parent
  }
}

/** Time the worker gets: attaching to a busy TIA Portal takes a minute, a download of one PLC minutes. */
export const TIMEOUT = {
  startup: 60_000,
  catalog: 60_000,
  execution: 30 * 60_000,
} as const

/** The MCP server entry of the worker: started over stdio, spoken to with the protocol its SDK supports. */
export function workerMcpConfig(server: string): Mcp.LocalConfig {
  return {
    type: "local",
    command: [server],
    // The worker's SDK (ModelContextProtocol 1.2) does not know the newest revision; "auto" would
    // probe it first and log a failure on every start.
    protocol: "legacy",
    timeout: TIMEOUT,
  }
}

/** The starter: the one program file that connects to TIA Portal, so the one file TIA Portal trusts. */
export const STARTER = "SuperTia.Worker.exe"

export type StableWorkerInput = {
  /** The folder of the worker an installation or a packaged desktop app holds. */
  readonly source: string
  /** The folder that holds a copy of every worker build, each in a folder named after the build. */
  readonly home: string
  /** The files of a folder, as paths relative to it. */
  readonly list: (directory: string) => readonly string[]
  readonly read: (file: string) => Uint8Array
  /** Copies a file with its modification date, as Windows does. */
  readonly copy: (from: string, to: string) => void
  readonly makeDirectory: (directory: string) => void
  readonly exists: (file: string) => boolean
  readonly join: (...parts: string[]) => string
  readonly dirname: (path: string) => string
  readonly sha256: (content: Uint8Array) => string
  readonly encode: (text: string) => Uint8Array
}

export type StableWorker = {
  /** The worker host of the copy: the program to start. */
  readonly server: string
  /** The starter of the copy: the one file TIA Portal has to trust. */
  readonly starter: string
  /** The name of the build's folder: twelve hex characters of the build's hash. */
  readonly build: string
  /**
   * - `new`: the copy was made, and the starter came from the installation.
   * - `carried`: the build folder was made, and the starter stayed where it was, with its date.
   * - `kept`: the build folder was there already and nothing of the build was copied.
   */
  readonly state: "new" | "carried" | "kept"
}

/** What is never copied: TIA Portal's own DLLs come from the installed TIA Portal, and nobody debugs the shipped worker. */
const skipped = (file: string) => /Siemens\.Engineering/i.test(file) || /\.pdb$/i.test(file)

/** What stays at the top of the stable folder, whatever build runs: the starter and its configuration. */
const KEPT = new Set([STARTER, `${STARTER}.config`])

/**
 * The worker of an installation, copied to a folder that stays. TIA Portal trusts the starter by its path, its
 * modification date and the hash of its content. An installation (the desktop app, or the CLI next to the worker
 * folder) writes the starter again with the date of today, and a new installation lies in another folder: either
 * way TIA Portal would ask whether Super Tia may connect after every update, for every version. So the starter
 * lives at one path, `home/STARTER`, and every build gets a folder of its own under `home/builds`, with the host
 * and the version assemblies; the host tells the starter where they are (see WorkerLayout in the worker). The
 * starter is written only when it is not there or when the installation brings another one: a build with the same
 * starter leaves it as it is, with its date, and TIA Portal keeps trusting it. A build is known by everything but
 * what stays at the top, and the host is copied last, so a folder that has the host is complete.
 */
export function stableWorker(input: StableWorkerInput): StableWorker {
  const files = input.list(input.source).filter((file) => !skipped(file)).toSorted()
  const hashes = new Map(files.map((file) => [file, input.sha256(input.read(input.join(input.source, file)))] as const))
  const build = input
    .sha256(
      input.encode(
        files
          .filter((file) => !KEPT.has(file))
          .map((file) => `${file}:${hashes.get(file)}`)
          .join("\n"),
      ),
    )
    .slice(0, 12)
  const target = input.join(input.home, "builds", build)
  const server = input.join(target, SERVER)
  const starter = input.join(input.home, STARTER)
  const hadBuild = input.exists(server)

  if (!hadBuild) {
    // The host last: its presence says that the folder is complete. The starter is not put in here: the host
    // takes the one next to itself when there is one, and that one must be the one at the top.
    const build_ = files.filter((file) => file !== SERVER && !KEPT.has(file))
    for (const file of [...build_, ...files.filter((file) => file === SERVER)]) {
      input.makeDirectory(input.dirname(input.join(target, file)))
      input.copy(input.join(input.source, file), input.join(target, file))
    }
  }

  // What stays at the top is written only when this installation brings another content: the file that is there
  // is the one TIA Portal knows.
  let starterWritten = false
  for (const file of files.filter((file) => KEPT.has(file))) {
    const kept = input.join(input.home, file)
    if (input.exists(kept) && input.sha256(input.read(kept)) === hashes.get(file)) continue
    input.makeDirectory(input.home)
    input.copy(input.join(input.source, file), kept)
    starterWritten ||= file === STARTER
  }
  const state = starterWritten ? "new" : hadBuild ? "kept" : "carried"
  return { server, starter, build, state }
}

/** What is wrong when the worker is missing, for the person who can fix it. */
export function workerMissingHelp(location: Extract<WorkerLocation, { found: false }>) {
  if (location.reason === "not-windows")
    return "TIA Portal runs on Windows only, so its tools are not available on this computer."
  return [
    "Super Tia could not find its TIA Portal worker (SuperTia.McpServer.exe).",
    "Looked in:",
    ...location.searched.map((path) => `  - ${path}`),
    "Fix: build it with `dotnet build worker/SuperTia.Worker.sln -c Release`, or set SUPERTIA_WORKER to the program.",
  ].join("\n")
}
