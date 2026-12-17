import { expect, test } from "bun:test"
import { ProviderPlugins, hostedService } from "@opencode/core/plugin/provider"
import { ConfigFlag } from "@opencode/schema/config/flag"

test("OpenCode's hosted service stays out unless SUPERTIA_OPENCODE_MODELS forces it on", () => {
  if (process.env.SUPERTIA_OPENCODE_MODELS) throw new Error("SUPERTIA_OPENCODE_MODELS must be unset for this test")
  expect(hostedService({})).toBe(false)
  expect(hostedService({ SUPERTIA_OPENCODE_MODELS: "0" })).toBe(false)
  expect(hostedService({ SUPERTIA_OPENCODE_MODELS: "1" })).toBe(true)
  expect(hostedService({ SUPERTIA_OPENCODE_MODELS: "TRUE" })).toBe(true)
})

test("the hosted plugin is registered unconditionally and gated inside by env or flag", () => {
  if (process.env.SUPERTIA_OPENCODE_MODELS) throw new Error("SUPERTIA_OPENCODE_MODELS must be unset for this test")
  const ids = ProviderPlugins.map((plugin) => plugin.id)
  expect(ids).toContain("opencode.provider.opencode")
  // The other providers are untouched.
  expect(ids).toContain("opencode.provider.azure")
  // The flag is the user-facing opt-in: opt-in-only (off by default in every build) and reported to the app.
  expect(ConfigFlag.optInOnly.has("open_code_models")).toBe(true)
  expect(ConfigFlag.ui).toContain("open_code_models")
})
