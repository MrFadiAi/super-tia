import { describe, expect, test } from "bun:test"
import { mkdir, mkdtemp, readdir, rm, writeFile } from "node:fs/promises"
import { tmpdir } from "node:os"
import path from "node:path"
import { copyWorkerToResources, isShippedWorkerFile } from "./utils"

/** A built worker folder with every file the installer needs, and what must never ship. */
const BUILT = [
  "SuperTia.McpServer.exe",
  "SuperTia.Worker.exe",
  "SuperTia.Contracts.dll",
  "SuperTia.McpServer.pdb",
  "v16/SuperTia.Openness.dll",
  "v16/Siemens.Engineering.dll",
  "v18/SuperTia.Openness.dll",
  "v18/Siemens.Engineering.dll",
  "v21/SuperTia.Openness.dll",
  "v21/Siemens.Engineering.Hmi.dll",
]

async function repository(files: readonly string[]) {
  const root = await mkdtemp(path.join(tmpdir(), "supertia-worker-"))

  for (const file of files) {
    await mkdir(path.dirname(path.join(root, "worker", "bin", "Release", file)), { recursive: true })
    await writeFile(path.join(root, "worker", "bin", "Release", file), file)
  }

  return root
}

const shipped = (files: readonly string[]) =>
  files.flatMap((file) => (isShippedWorkerFile(file) ? [file.split("/").join(path.sep)] : [])).sort()

describe("copyWorkerToResources", () => {
  test("puts the built worker beside the bundled CLI without TIA Portal's DLLs and without debug files", async () => {
    // Siemens.Engineering*.dll are TIA Portal's own (tens of MB per version) and come from the installed TIA Portal.
    const root = await repository(BUILT)
    const dest = path.join(root, "resources", "worker")

    try {
      await copyWorkerToResources(root, dest)
      const entries = await readdir(dest, { recursive: true, withFileTypes: true })
      expect(entries.filter((entry) => entry.isFile()).map((entry) => path.relative(dest, path.join(entry.parentPath, entry.name))).sort()).toEqual(
        shipped(BUILT),
      )
    } finally {
      await rm(root, { recursive: true, force: true })
    }
  })

  test("replaces what an earlier build put there", async () => {
    const root = await repository(BUILT)
    const dest = path.join(root, "resources", "worker")
    await mkdir(dest, { recursive: true })
    await writeFile(path.join(dest, "SuperTia.McpServer.exe"), "the build before")

    try {
      await copyWorkerToResources(root, dest)
      expect(await Bun.file(path.join(dest, "SuperTia.McpServer.exe")).text()).toBe("SuperTia.McpServer.exe")
    } finally {
      await rm(root, { recursive: true, force: true })
    }
  })

  test("says so, and where, when the worker was not built", async () => {
    const root = await repository(BUILT.filter((file) => !file.startsWith("v21/")))

    try {
      await expect(copyWorkerToResources(root, path.join(root, "resources", "worker"))).rejects.toThrow(
        `The TIA Portal worker was not built: ${path.join(root, "worker", "bin", "Release", "v21", "SuperTia.Openness.dll")} is missing`,
      )
    } finally {
      await rm(root, { recursive: true, force: true })
    }
  })
})
