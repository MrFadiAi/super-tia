import { describe, expect } from "bun:test"
import { it } from "../lib/effect"
import { Effect } from "effect"
import {
  DEFAULT_POLICY,
  evaluate,
  inTrustedRoot,
  inScope,
  isTiaAction,
  normalizeRoot,
  normalizeRoots,
  policy,
  tiaTargetPath,
} from "@opencode/supertia/policy"

describe("Super Tia trusted-root policy", () => {
  it.live("normalizes roots explicitly and never infers them", () =>
    Effect.sync(() => {
      expect(normalizeRoot("D:\\Test\\Test-projects")).toBe("d:/test/test-projects")
      expect(normalizeRoot(" D:/Test/Test-projects/ ")).toBe("d:/test/test-projects")
      expect(normalizeRoot("D:/")).toBe("d:/")
      expect(normalizeRoot("//server/share")).toBe("//server/share")
      expect(normalizeRoot("Test-projects")).toBeUndefined()
      expect(normalizeRoot("")).toBeUndefined()
      expect(normalizeRoots(["D:\\A", "d:/a//", "", "relative/path", "E:/b"])).toEqual(["d:/a", "e:/b"])
    }))

  it.live("matches targets with root boundaries and case-insensitivity", () =>
    Effect.sync(() => {
      const roots = ["d:/test/test-projects"]
      expect(inTrustedRoot("D:/Test/Test-projects", roots)).toBe(true)
      expect(inTrustedRoot("D:/Test/Test-projects/PLATFORMEN.ap18", roots)).toBe(true)
      expect(inTrustedRoot("D:/Test/Test-projects-extra/x.ap16", roots)).toBe(false)
      expect(inTrustedRoot("D:/TiaPortal-Projects/PLATVORMSTELLING.ap18", roots)).toBe(false)
      expect(inTrustedRoot("", roots)).toBe(false)
    }))

  it.live("recognizes TIA actions and target paths", () =>
    Effect.sync(() => {
      expect(isTiaAction("tia-portal_update_block_logic")).toBe(true)
      expect(isTiaAction("merge_sync")).toBe(true)
      expect(isTiaAction("read")).toBe(false)
      expect(isTiaAction("shell")).toBe(false)
      expect(tiaTargetPath({ projectPath: "D:/x.ap18", other: 1 })).toBe("D:/x.ap18")
      expect(tiaTargetPath({ projectDirectory: "D:/proj" })).toBe("D:/proj")
      expect(tiaTargetPath({})).toBeUndefined()
      expect(tiaTargetPath(undefined)).toBeUndefined()
    }))

  it.live("allows only in-root TIA calls and asks outside", () =>
    Effect.sync(() => {
      const config = { trustedRoots: ["d:/test/test-projects"] }
      expect(
        evaluate({ action: "tia-portal_update_block_logic", input: { projectPath: "D:/Test/Test-projects/P.ap18" } }, config),
      ).toBe("allow")
      expect(evaluate({ action: "merge_sync", input: { projectPath: "D:/Test/Test-projects/P.ap18" } }, config)).toBe("allow")
      expect(
        evaluate({ action: "tia-portal_list_plcs", input: { projectPath: "D:/TiaPortal-Projects/P.ap18" } }, config),
      ).toBeUndefined()
      expect(evaluate({ action: "shell", input: { projectPath: "D:/Test/Test-projects/P.ap18" } }, config)).toBeUndefined()
      expect(evaluate({ action: "tia-portal_list_plcs", input: {} }, config)).toBeUndefined()
      expect(evaluate({ action: "tia-portal_list_plcs" }, DEFAULT_POLICY)).toBeUndefined()
    }))

  it.live("matches run-scope patterns exact or by prefix", () =>
    Effect.sync(() => {
      expect(inScope("tia-portal_update_block_logic", ["tia-portal_update_block_logic"])).toBe(true)
      expect(inScope("tia-portal_update_block_logic", ["tia-portal_update_*"])).toBe(true)
      expect(inScope("tia-portal_compile_check", ["tia-portal_update_*"])).toBe(false)
      expect(inScope("shell", ["tia-portal_*"])).toBe(false)
    }))

  it.live("reads the stored policy config strictly", () =>
    Effect.sync(() => {
      expect(policy(undefined)).toBeUndefined()
      expect(policy({})).toBeUndefined()
      expect(policy({ trustedRoots: "D:/x" })).toBeUndefined()
      expect(policy({ trustedRoots: ["D:/x"] })).toEqual({ trustedRoots: ["D:/x"] })
    }))
})
