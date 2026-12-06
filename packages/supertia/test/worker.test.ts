import { describe, expect, test } from "bun:test"
import path from "node:path"
import { locateWorker, SERVER, workerMcpConfig, workerMissingHelp } from "../src/worker.js"

const exe = (folder: string) => path.resolve(folder, SERVER)

// A fresh file system per lookup; `add` puts the worker (or any file) on it.
function setup() {
  const files = new Set<string>()
  const add = (file: string) => files.add(path.resolve(file))
  const locate = (overrides: Partial<Parameters<typeof locateWorker>[0]> = {}) =>
    locateWorker({
      env: {},
      platform: "win32",
      executablePath: path.resolve("C:/Apps/SuperTia/supertia.exe"),
      sourceDirectory: path.resolve("D:/repo/packages/supertia/src"),
      exists: (file) => files.has(path.resolve(file)),
      resolve: path.resolve,
      join: path.join,
      dirname: path.dirname,
      basename: path.basename,
      ...overrides,
    })
  /** The worker that was found; fails the test with every place searched when none was. */
  const server = (overrides?: Partial<Parameters<typeof locateWorker>[0]>) => {
    const location = locate(overrides)
    if (!location.found) throw new Error(`worker not found; searched:\n${location.searched.join("\n")}`)
    return location
  }
  return { add, locate, server }
}

describe("locateWorker", () => {
  test("finds the built worker of a source checkout", () => {
    const { add, server } = setup()
    add(exe("D:/repo/worker/bin/Release"))
    expect(server()).toEqual({ found: true, server: exe("D:/repo/worker/bin/Release"), foundBy: "checkout" })
  })

  test("prefers Release over Debug in the same folder", () => {
    const { add, server } = setup()
    add(exe("D:/repo/worker/bin/Debug"))
    expect(server().server).toBe(exe("D:/repo/worker/bin/Debug"))
    add(exe("D:/repo/worker/bin/Release"))
    expect(server().server).toBe(exe("D:/repo/worker/bin/Release"))
  })

  test("finds the worker folder next to the installed program and of a packaged desktop app", () => {
    const { add, server } = setup()
    add(exe("C:/Apps/SuperTia/worker"))
    expect(server().foundBy).toBe("program")
    add(exe("C:/Apps/SuperTia/resources/worker"))
    expect(server({ resourcesPath: "C:/Apps/SuperTia/resources" })).toEqual({
      found: true,
      server: exe("C:/Apps/SuperTia/resources/worker"),
      foundBy: "resources",
    })
  })

  test("the setting wins and may name the program or its folder", () => {
    const { add, server } = setup()
    add(exe("D:/repo/worker/bin/Release"))
    add(exe("X:/other"))
    expect(server({ env: { SUPERTIA_WORKER: "X:/other/SuperTia.McpServer.exe" } }).server).toBe(exe("X:/other"))
    expect(server({ env: { SUPERTIA_WORKER: "X:/other" } })).toEqual({
      found: true,
      server: exe("X:/other"),
      foundBy: "setting",
    })
  })

  test("the worker folder a desktop app hands to its server comes before its own folders", () => {
    // The desktop app starts a copy of its command line program from another folder, where the worker does not
    // lie next to it; the app names the worker folder it bundles in the environment of that process.
    const { add, server } = setup()
    const bundled = { SUPERTIA_WORKER_FOLDER: "C:\\Apps\\SuperTia\\resources\\worker" }
    add(exe("C:/Apps/SuperTia/worker"))
    expect(server({ env: bundled }).foundBy).toBe("program")

    add(exe("C:/Apps/SuperTia/resources/worker"))
    expect(server({ env: bundled })).toEqual({ found: true, server: exe("C:/Apps/SuperTia/resources/worker"), foundBy: "bundled" })

    // The setting still wins, and a folder that leads nowhere is no error: the other places are tried.
    add(exe("X:/other"))
    expect(server({ env: { ...bundled, SUPERTIA_WORKER: "X:/other" } }).foundBy).toBe("setting")
    expect(server({ env: { SUPERTIA_WORKER_FOLDER: "C:\\nowhere" } }).foundBy).toBe("program")
  })

  test("a setting that leads nowhere is not found, and nothing else is tried", () => {
    const { add, locate } = setup()
    add(exe("D:/repo/worker/bin/Release"))
    const location = locate({ env: { SUPERTIA_WORKER: "X:/missing/worker.exe" } })
    expect(location.found).toBe(false)
    if (location.found) throw new Error("unreachable")
    expect(location.searched).toEqual([path.resolve("X:/missing/worker.exe")])
    const folder = locate({ env: { SUPERTIA_WORKER: "X:/missing" } })
    if (folder.found) throw new Error("unreachable")
    expect(folder.searched).toEqual([exe("X:/missing"), path.resolve("X:/missing.exe")])
  })

test("a folder called `worker` on the way up is not mistaken for the worker", () => {
    const { add, server } = setup()
    add(path.resolve("D:/repo/packages/worker/notes.txt"))
    add(exe("D:/repo/worker/bin/Release"))
    expect(server().server).toBe(exe("D:/repo/worker/bin/Release"))
  })

  test("names every place it looked when nothing is there", () => {
    const { locate } = setup()
    const location = locate()
    expect(location.found).toBe(false)
    if (location.found) throw new Error("unreachable")
    expect(location.reason).toBe("not-found")
    expect(location.searched).toContain(exe("C:/Apps/SuperTia/worker"))
    expect(location.searched.at(-1)).toBe(exe("D:/worker/bin/Debug"))
    expect(workerMissingHelp(location)).toContain("SUPERTIA_WORKER")
  })

  test("nothing is looked for outside Windows", () => {
    const { locate } = setup()
    expect(locate({ platform: "darwin", env: { SUPERTIA_WORKER: "X:/other" } })).toEqual({
      found: false,
      reason: "not-windows",
      searched: [],
    })
    expect(workerMissingHelp({ found: false, reason: "not-windows", searched: [] })).toContain("Windows only")
  })
})

describe("workerMcpConfig", () => {
  test("starts the worker over stdio with the protocol its SDK speaks and long timeouts", () => {
    expect(workerMcpConfig("C:/Apps/SuperTia/worker/SuperTia.McpServer.exe")).toEqual({
      type: "local",
      command: ["C:/Apps/SuperTia/worker/SuperTia.McpServer.exe"],
      protocol: "legacy",
      timeout: { startup: 60_000, catalog: 60_000, execution: 1_800_000 },
    })
  })
})
