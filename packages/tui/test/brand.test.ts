import { describe, expect, test } from "bun:test"
import path from "node:path"
import { offending } from "@opencode/brand/test-support/scan"
import { logo, mark } from "../src/logo"

describe("Super Tia terminal UI", () => {
  test("the logo spells SUPER and TIA in four lines of equal width", () => {
    expect(logo.left).toHaveLength(4)
    expect(logo.right).toHaveLength(4)
    expect(logo.left[0]!.trim()).toBe("")
    expect(logo.right[0]!.trim()).toBe("")
    for (const index of [1, 2, 3]) {
      expect(logo.left[index]).toHaveLength(24)
      expect(logo.right[index]).toHaveLength(14)
    }
  })

  test("the narrow mark spells ST", () => {
    expect(mark.left).toHaveLength(4)
    expect(mark.right).toHaveLength(4)
    for (const index of [1, 2, 3]) {
      expect(mark.left[index]).toHaveLength(4)
      expect(mark.right[index]).toHaveLength(4)
    }
  })

  test("no string or JSX text names OpenCode", () => {
    // These name the hosted "OpenCode Go / Console" service, which Super Tia does not offer; phase 1
    // task P1.9 takes the free-models footer out.
    expect(
      offending({
        root: path.join(import.meta.dirname, "../src"),
        needle: "OpenCode",
        allowed: [
          "component/dialog-go-upsell.tsx",
          "routes/session/index.tsx",
          "component/usage.tsx",
          "util/tool-display.ts",
          "feature-plugins/sidebar/footer.tsx",
        ],
      }),
    ).toEqual([])
  })
})
