import { expect, test } from "bun:test"
import { message, unloaded } from "./api"

test("a failure says what went wrong, also when a client rejected with a plain object", () => {
  expect(message(new Error("TIA Portal is busy"))).toBe("TIA Portal is busy")
  expect(message({ message: "RPC is unavailable: opencode.supertia" })).toBe("RPC is unavailable: opencode.supertia")
})

test("only the server's 'RPC is unavailable' means that its TIA plugin is not loaded yet", () => {
  const notLoaded = Object.assign(new Error("RPC is unavailable: opencode.supertia"), { type: "rpc.unavailable" })

  expect(unloaded(notLoaded)).toBe(true)
  expect(unloaded(new Error("TIA Portal did not answer within 60 s"))).toBe(false)
  expect(unloaded(undefined)).toBe(false)
})
