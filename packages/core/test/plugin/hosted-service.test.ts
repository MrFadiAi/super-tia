import { expect, test } from "bun:test"
import { ProviderPlugins } from "@opencode/core/plugin/provider"
import { hostedService } from "@opencode/core/plugin/provider"

test("OpenCode's hosted service stays out unless SUPERTIA_OPENCODE_MODELS turns it on", () => {
  expect(hostedService({})).toBe(false)
  expect(hostedService({ SUPERTIA_OPENCODE_MODELS: "0" })).toBe(false)
  expect(hostedService({ SUPERTIA_OPENCODE_MODELS: "1" })).toBe(true)
  expect(hostedService({ SUPERTIA_OPENCODE_MODELS: "TRUE" })).toBe(true)
})

test("without the switch, no plugin of the hosted service is registered", () => {
  if (process.env.SUPERTIA_OPENCODE_MODELS) return
  const ids = ProviderPlugins.map((plugin) => plugin.id)
  expect(ids).not.toContain("opencode.provider.opencode")
  // The other providers are untouched.
  expect(ids).toContain("opencode.provider.azure")
})
