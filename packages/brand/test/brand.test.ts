import { describe, expect, test } from "bun:test"
import { Brand } from "../src/brand.js"

describe("Brand", () => {
  test("names", () => {
    expect(Brand.name).toBe("Super Tia")
    expect(Brand.cli).toBe("supertia")
    expect(Brand.id).toBe("supertia")
    expect(Brand.appId).toBe("ai.supertia.desktop")
    expect(Brand.projectDir).toBe(".supertia")
  })
  test("config files", () => {
    expect(Brand.configFiles).toEqual(["supertia.json", "supertia.jsonc"])
  })
  test("user agent", () => {
    expect(Brand.userAgent("dev", "1.2.3", "cli")).toBe("supertia/dev/1.2.3/cli")
  })
})
