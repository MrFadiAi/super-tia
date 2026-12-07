import { describe, expect, test } from "bun:test"
import { createBlockStore, type StoredCode } from "./code-store"

describe("the See-code block store", () => {
  test("stores and replaces per session key", () => {
    const store = createBlockStore()
    store.put("s1", { code: "L 0", language: "stl" })
    expect(store.get("s1")).toEqual({ code: "L 0", language: "stl" } satisfies StoredCode)

    store.put("s1", { code: "A I0.0", language: "stl" })
    expect(store.get("s1")).toEqual({ code: "A I0.0", language: "stl" } satisfies StoredCode)
  })

  test("answers undefined for an unknown session key", () => {
    const store = createBlockStore()
    expect(store.get("unknown")).toBeUndefined()
  })

  test("keeps sessions independent", () => {
    const store = createBlockStore()
    store.put("s1", { code: "L 0", language: "stl" })
    store.put("s2", { code: "NETWORK", language: "scl" })
    expect(store.get("s1")?.code).toBe("L 0")
    expect(store.get("s2")?.code).toBe("NETWORK")
  })
})
