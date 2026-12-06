import { describe, expect, test } from "bun:test"
import { Option } from "effect"
import { absent, given, words } from "./shared"

describe("supertia merge", () => {
  test("the words are TiaMerge's command line, with the options of every command at the end", () => {
    const input = {
      family: ["platform=PLF-*PLC", "cells=CEL_*"],
      protect: [],
      force: true,
      project: Option.some("D:\\Proj\\Test.ap18"),
      version: Option.some("18" as const),
      wait: Option.none<number>(),
    }
    expect(words("init", input, [["family", "family"], ["protect", "protect"], ["force", "force"]])).toEqual([
      "merge",
      "init",
      "--family",
      "platform=PLF-*PLC",
      "--family",
      "cells=CEL_*",
      "--force",
      "--project",
      "D:\\Proj\\Test.ap18",
      "--tia-version",
      "18",
    ])
    // Nothing given: only the command.
    expect(words("list", { project: Option.none<string>(), version: Option.none<"16">() }, [])).toEqual(["merge", "list"])
    expect(words("snapshot", { wait: Option.some(30) }, [])).toEqual(["merge", "snapshot", "--wait", "30"])
  })

  test("what a flag gave is read, and an option that was not given is known", () => {
    expect(given(Option.some("x"))).toBe("x")
    expect(given(Option.none())).toBeUndefined()
    expect(given(["a", "b"])).toEqual(["a", "b"])
    expect(given(true)).toBe(true)
    expect(given(undefined)).toBeUndefined()

    expect(absent(undefined)).toBe(true)
    expect(absent(false)).toBe(true)
    expect(absent(Option.none())).toBe(true)
    expect(absent([])).toBe(true)
    expect(absent(Option.some("x"))).toBe(false)
    expect(absent(true)).toBe(false)
    expect(absent(["x"])).toBe(false)
  })
})
