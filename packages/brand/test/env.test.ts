import { describe, expect, test } from "bun:test"
import { aliasEnvironment } from "../src/env.js"

describe("aliasEnvironment", () => {
  test("SUPERTIA_X is copied to an unset OPENCODE_X", () => {
    const env: NodeJS.ProcessEnv = { SUPERTIA_CONFIG_DIR: "/a", SUPERTIA_SERVER_PORT: "4100" }
    expect(aliasEnvironment(env)).toEqual(["OPENCODE_CONFIG_DIR", "OPENCODE_SERVER_PORT"])
    expect(env.OPENCODE_CONFIG_DIR).toBe("/a")
    expect(env.OPENCODE_SERVER_PORT).toBe("4100")
  })
  test("an OPENCODE_X that is already set wins", () => {
    const env: NodeJS.ProcessEnv = { SUPERTIA_CONFIG_DIR: "/a", OPENCODE_CONFIG_DIR: "/b" }
    expect(aliasEnvironment(env)).toEqual([])
    expect(env.OPENCODE_CONFIG_DIR).toBe("/b")
  })
  test("variables without the prefix are left alone", () => {
    const env: NodeJS.ProcessEnv = { PATH: "/bin", SUPERTIA_: "x" }
    aliasEnvironment(env)
    expect(env.OPENCODE_).toBe("x")
    expect(env.PATH).toBe("/bin")
    expect(env).not.toHaveProperty("OPENCODE_PATH")
  })
})
