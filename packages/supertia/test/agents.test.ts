import { describe, expect, test } from "bun:test"
import { Permission } from "@opencode/schema/permission"
import { TIA_SERVER, tia } from "../src/prompt.js"
import { GUIDE, REVIEW, WRITE_TOOLS, guideRules, writeAskRules } from "../src/agents.js"

// OpenCode's rule: within one list the last rule that matches wins.
function effect(rules: Permission.Ruleset, action: string) {
  return [...rules].reverse().find((rule) => matches(action, rule.action))?.effect ?? "ask"
}
function matches(text: string, pattern: string) {
  const rest = pattern.split("*")
  return rest.length === 1 ? text === pattern : text.startsWith(rest[0]!) && text.endsWith(rest.at(-1)!)
}

describe("writeAskRules", () => {
  test("asks before every TIA Portal and roll-out write", () => {
    const rules = writeAskRules()
    expect(rules.length).toBe(WRITE_TOOLS.length)
    for (const rule of rules) expect(rule.effect).toBe("ask")
    expect(effect(rules, tia("update_block_logic"))).toBe("ask")
    expect(effect(rules, tia("download_plcs"))).toBe("ask")
    expect(effect(rules, "merge_sync")).toBe("ask")
    expect(effect(rules, "merge_hmi_undo")).toBe("ask")
  })

  test("leaves reads alone; the compile check asks", () => {
    const rules = writeAskRules()
    expect(rules.map((rule) => rule.action)).not.toContain(tia("list_plcs"))
    // compile_check left the write list: it is a consistency read, never ask-gated.
    expect(rules.map((rule) => rule.action)).not.toContain(tia("compile_check"))
    expect(rules.map((rule) => rule.action)).not.toContain("merge_job_stop")
    expect(WRITE_TOOLS[0]).toBe(`${TIA_SERVER}_${WRITE_TOOLS[0]!.slice(TIA_SERVER.length + 1)}`)
  })
})

describe("guideRules", () => {
  const rules = guideRules()

  test("denies every write and allows the compile check", () => {
    for (const tool of WRITE_TOOLS) expect(effect(rules, tool)).toBe("deny")
    // compile_check is a consistency read: the guide may compile any time.
    expect(effect(rules, tia("compile_check"))).toBe("allow")
    expect(effect(rules, "edit")).toBe("deny")
    expect(effect(rules, "write")).toBe("deny")
    expect(effect(rules, "shell")).toBe("deny")
    expect(effect(rules, "index_docs")).toBe("deny")
  })

  test("allows reading the project, the files, the web and the documentation search", () => {
    expect(effect(rules, tia("list_plcs"))).toBe("allow")
    expect(effect(rules, tia("get_block_content"))).toBe("allow")
    expect(effect(rules, tia("browse_hmi_screens"))).toBe("allow")
    expect(effect(rules, "merge_status")).toBe("allow")
    expect(effect(rules, "merge_plan")).toBe("allow")
    expect(effect(rules, "extract_plc_blocks")).toBe("allow")
    expect(effect(rules, "query_plc_blocks")).toBe("allow")
    expect(effect(rules, "search_docs")).toBe("allow")
    expect(effect(rules, "read")).toBe("allow")
    expect(effect(rules, "grep")).toBe("allow")
    expect(effect(rules, "question")).toBe("allow")
  })
})

describe("agent ids", () => {
  test("are lower-case words that do not clash with OpenCode's agents", () => {
    expect(GUIDE).toBe("guide")
    expect(REVIEW).toBe("review")
    expect([GUIDE, REVIEW]).not.toContain("plan")
  })
})
