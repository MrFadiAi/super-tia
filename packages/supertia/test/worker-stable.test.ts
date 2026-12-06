import { describe, expect, test } from "bun:test"
import { createHash } from "node:crypto"
import path from "node:path"
import { SERVER, STARTER, stableWorker } from "../src/worker.js"

type File = { content: Uint8Array; date: number }

const home = path.resolve("C:/Users/me/AppData/Local/SuperTia/worker")
const source = "C:/Apps/SuperTia/resources/worker"
const CONFIG = `${STARTER}.config`

// A file system in memory: what a file holds and when it was last written. A copy keeps the date, as Windows does.
function setup() {
  const files = new Map<string, File>()
  const resolve = (file: string) => path.resolve(file)
  const put = (file: string, text: string, date = 1_000) =>
    files.set(resolve(file), { content: new TextEncoder().encode(text), date })
  const relative = (root: string) =>
    [...files.keys()]
      .filter((file) => file.startsWith(resolve(root) + path.sep))
      .map((file) => path.relative(resolve(root), file))
      .sort()
  const stable = (overrides: Partial<Parameters<typeof stableWorker>[0]> = {}) =>
    stableWorker({
      source: path.resolve(source),
      home,
      list: relative,
      read: (file) => {
        const found = files.get(resolve(file))
        if (!found) throw new Error(`no such file: ${file}`)
        return found.content
      },
      copy: (from, to) => {
        const found = files.get(resolve(from))
        if (!found) throw new Error(`no such file: ${from}`)
        files.set(resolve(to), { content: found.content, date: found.date })
      },
      makeDirectory: () => {},
      exists: (file) => files.has(resolve(file)),
      join: path.join,
      dirname: path.dirname,
      sha256: (content) => createHash("sha256").update(content).digest("hex"),
      encode: (text) => new TextEncoder().encode(text),
      ...overrides,
    })
  return {
    put,
    stable,
    date: (file: string) => files.get(resolve(file))?.date,
    text: (file: string) => new TextDecoder().decode(files.get(resolve(file))?.content),
    /** What the stable folder holds, relative to its top. */
    copied: () =>
      [...files.keys()]
        .filter((file) => file.startsWith(home))
        .map((file) => path.relative(home, file))
        .sort(),
    remove: (file: string) => files.delete(resolve(file)),
  }
}

type World = ReturnType<typeof setup>

/** A worker as an installation holds it: the host, the starter with its configuration, and one version assembly. */
function installed(world: World, host: string, starter: string, engine: string, config: string, date = 1_000) {
  world.put(path.join(source, SERVER), host, date)
  world.put(path.join(source, STARTER), starter, date)
  world.put(path.join(source, CONFIG), config, date)
  world.put(path.join(source, "v18", "SuperTia.Openness.dll"), engine, date)
}

/** Where a result's files are: the build in its own folder, the starter at the top. */
const at = (build: string) => ({
  server: path.join(home, "builds", build, SERVER),
  engine: path.join(home, "builds", build, "v18", "SuperTia.Openness.dll"),
  starter: path.join(home, STARTER),
  config: path.join(home, CONFIG),
})

describe("stableWorker", () => {
  test("the first start copies the build into a folder of its own and keeps the starter at the top", () => {
    const world = setup()
    installed(world, "host 1", "starter 1", "engine 1", "redirects 1")

    const result = world.stable()

    expect(result.state).toBe("new")
    expect(result.build).toMatch(/^[0-9a-f]{12}$/)
    expect(result.server).toBe(at(result.build).server)
    expect(result.starter).toBe(at(result.build).starter)
    expect(world.copied()).toEqual([
      STARTER,
      CONFIG,
      path.join("builds", result.build, SERVER),
      path.join("builds", result.build, "v18", "SuperTia.Openness.dll"),
    ])
  })

  test("the next start of the same build copies nothing", () => {
    const world = setup()
    installed(world, "host 1", "starter 1", "engine 1", "redirects 1")
    const first = world.stable()
    let copies = 0

    const again = world.stable({
      copy: () => {
        copies++
      },
    })

    expect(again).toEqual({ ...first, state: "kept" })
    expect(copies).toBe(0)
  })

  test("a new build with the same starter leaves the starter alone, with its date: TIA Portal keeps trusting it", () => {
    // TIA Portal trusts the starter by its path, its modification date and its content. The installation writes
    // it again with the date of today, and its folder may have changed too: the file of the copy that is there is
    // the one TIA Portal knows, and it is not written again.
    const world = setup()
    installed(world, "host 1", "starter 1", "engine 1", "redirects 1", 500)
    const first = world.stable()
    installed(world, "host 2", "starter 1", "engine 2", "redirects 1", 9_000)

    const second = world.stable()

    expect(second.state).toBe("carried")
    expect(second.build).not.toBe(first.build)
    expect(second.starter).toBe(first.starter)
    expect(world.date(at(second.build).starter)).toBe(500)
    expect(world.date(at(second.build).config)).toBe(500)
    expect(world.date(at(second.build).server)).toBe(9_000)
    expect(world.text(at(second.build).engine)).toBe("engine 2")
    // The build before stays where it was: a worker may still run from it.
    expect(world.date(at(first.build).server)).toBe(500)
  })

  test("a new starter is taken from the installation, and TIA Portal will ask for it", () => {
    const world = setup()
    installed(world, "host 1", "starter 1", "engine 1", "redirects 1", 500)
    world.stable()
    installed(world, "host 2", "starter 2", "engine 2", "redirects 2", 9_000)

    const second = world.stable()

    expect(second.state).toBe("new")
    expect(world.date(at(second.build).starter)).toBe(9_000)
    expect(world.text(at(second.build).starter)).toBe("starter 2")
  })

  test("a starter that went missing, or another configuration, is put back from the installation", () => {
    const world = setup()
    installed(world, "host 1", "starter 1", "engine 1", "redirects 1", 500)
    const first = world.stable()
    world.remove(at(first.build).starter)
    world.put(path.join(source, CONFIG), "redirects 2", 800)

    const again = world.stable()

    // The build is the same, so nothing of it is copied; the starter is written again, with today's date.
    expect(again.build).toBe(first.build)
    expect(again.state).toBe("new")
    expect(world.date(at(again.build).starter)).toBe(500)
    expect(world.date(at(again.build).config)).toBe(800)
  })

  test("the build is known by everything but the starter and its configuration, so another date on them is no new build", () => {
    const world = setup()
    installed(world, "host 1", "starter 1", "engine 1", "redirects 1", 500)
    const first = world.stable()
    world.put(path.join(source, STARTER), "starter 1", 77_000)
    world.put(path.join(source, CONFIG), "redirects 1", 77_000)

    expect(world.stable()).toEqual({ ...first, state: "kept" })
    expect(world.copied()).toHaveLength(4)
  })

  test("TIA Portal's own DLLs and debug files are not copied", () => {
    const world = setup()
    installed(world, "host 1", "starter 1", "engine 1", "redirects 1")
    world.put(path.join(source, "v21", "Siemens.Engineering.Hmi.dll"), "siemens")
    world.put(path.join(source, "v21", "Siemens.Engineering.dll"), "siemens")
    world.put(path.join(source, `${SERVER}.pdb`), "symbols")
    world.put(path.join(source, "v18", "SuperTia.Openness.pdb"), "symbols")

    world.stable()

    expect(world.copied().map((file) => path.basename(file)).sort()).toEqual([CONFIG, STARTER, SERVER, "SuperTia.Openness.dll"].sort())
  })

  test("the host is the last file of its folder, so a folder that has it is complete", () => {
    const world = setup()
    installed(world, "host 1", "starter 1", "engine 1", "redirects 1", 500)
    const order: string[] = []

    world.stable({
      copy: (from) => {
        order.push(path.basename(from))
      },
    })

    // First the build folder (its host last), then what stays at the top.
    expect(order).toEqual(["SuperTia.Openness.dll", SERVER, STARTER, CONFIG])
  })
})
