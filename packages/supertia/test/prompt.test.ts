import { describe, expect, test } from "bun:test"
import {
  TIA_WRITE_TOOLS,
  MERGE_WRITE_TOOLS,
  TIA_SERVER,
  agentDescription,
  buildTiaContext,
  guideInstructions,
  merge,
  rulesBlock,
  rulesReminder,
  tia,
  tiaGuidance,
  versionLabel,
  codemodeCallable,
} from "../src/prompt.js"

describe("tool names", () => {
  test("worker tools carry the server name", () => {
    expect(TIA_SERVER).toBe("tia-portal")
    expect(tia("list_plcs")).toBe("tia-portal_list_plcs")
    expect(tia("update_block_logic")).toBe("tia-portal_update_block_logic")
  })

  test("the write tools are the prefixed worker tools", () => {
    expect(TIA_WRITE_TOOLS.length).toBeGreaterThan(25)
    for (const tool of TIA_WRITE_TOOLS) expect(tia(tool)).toBe(`tia-portal_${tool}`)
    expect(TIA_WRITE_TOOLS).toContain("download_plcs")
    expect(TIA_WRITE_TOOLS).toContain("apply_write_batch")
    // compile_check is NOT a write: it is a consistency read, ungated everywhere.
    expect(TIA_WRITE_TOOLS).not.toContain("compile_check")
    expect(MERGE_WRITE_TOOLS).toContain("merge_sync")
    expect(MERGE_WRITE_TOOLS).not.toContain("merge_plan")
  })
})

describe("buildTiaContext", () => {
  const base = { project: "PLATVORMSTELLING", tiaVersion: 18 }

  test("names version and project and has no device scope without devices", () => {
    const text = buildTiaContext(base)
    expect(text).toContain("**TIA Portal Version**: V18")
    expect(text).toContain("**Project**: PLATVORMSTELLING")
    expect(text).toContain("tiaVersion=18")
    expect(text).not.toContain("Device Scope")
    expect(text).not.toContain("{{")
    expect(text.startsWith("<tia_context>\n")).toBe(true)
    expect(text.endsWith("</tia_context>")).toBe(true)
  })

  test("lists focused PLC and HMI devices", () => {
    const text = buildTiaContext({ ...base, plcDevices: ["PLF-01A-PLC", "PLF-01B-PLC"], hmiDevices: ["Line HMI"] })
    expect(text).toContain("## Device Scope")
    expect(text).toContain("- **Focused PLC devices**: PLF-01A-PLC, PLF-01B-PLC (comma-separated)")
    expect(text).toContain("- **Focused HMI devices**: Line HMI (comma-separated)")
    expect(text).toContain("do not silently scan other devices")
    expect(text).not.toContain("key on the DEVICE name")
  })

  test("shows the device name of a PLC whose software name differs and the rule that goes with it", () => {
    const text = buildTiaContext({
      ...base,
      plcDevices: ["PLF-01A-PLC_1", "PLF-02A-PLC"],
      plcNameMap: { "PLF-01A-PLC": "PLF-01A-PLC_1" },
    })
    expect(text).toContain("- **Focused PLC devices**: PLF-01A-PLC (device name: PLF-01A-PLC_1), PLF-02A-PLC (comma-separated)")
    expect(text).toContain("- Some tools (call_graph, browse_project_tree paths, block paths) key on the DEVICE name")
  })

  test("shows the project path when there is one and names any version", () => {
    const text = buildTiaContext({ ...base, projectPath: "D:\\Projects\\Plant\\Plant.ap21", tiaVersion: 21 })
    expect(text).toContain("(D:\\Projects\\Plant\\Plant.ap21)")
    expect(versionLabel(16)).toBe("V16")
    expect(versionLabel(21)).toBe("V21")
  })
})

describe("rules around the prompt", () => {
  test("the first block holds the rules and what the model must do with them", () => {
    const block = rulesBlock("  Always ask before downloading.  \n")
    expect(block.startsWith("<MANDATORY_USER_RULES>\n  <Rules>\nAlways ask before downloading.\n  </Rules>")).toBe(true)
    expect(block).toContain("These rules are set by the user and are NON-NEGOTIABLE.")
    expect(block).toContain("just follow them silently")
    expect(block.endsWith("</MANDATORY_USER_RULES>")).toBe(true)
  })

  test("the last block repeats the rules as a reminder", () => {
    const reminder = rulesReminder("Rule A")
    expect(reminder).toContain("MANDATORY_USER_RULES_REMINDER")
    expect(reminder).toContain("REMINDER: Re-read the rules above before every response.")
    expect(reminder.indexOf("REMINDER")).toBeLessThan(reminder.indexOf("NON-NEGOTIABLE"))
    expect(rulesBlock("Rule A")).not.toContain("REMINDER")
  })
})

describe("tiaGuidance", () => {
  test("holds the grounding, tool, write-safety and roll-out sections, and no template left overs", () => {
    const text = tiaGuidance(undefined)
    for (const tag of ["<Grounding_No_Fabrication>", "<TIA_Portal_Tools>", "<TIA_Portal_Write_Safety>", "<TIA_Portal_Roll_Out>", "<Naming_Convention>"])
      expect(text).toContain(tag)
    expect(text).toContain("UPPERCASE")
    expect(text).not.toContain("<tia_context>")
    expect(text).not.toContain("{{")
    expect(text).not.toContain("${")
  })

  test("names the worker tools with their prefix and the old mnemonic rule", () => {
    const text = tiaGuidance(undefined)
    expect(text).toContain(tia("list_plcs"))
    expect(text).toContain(tia("scan_open_projects"))
    expect(text).toContain(tia("compile_check"))
    expect(text).toContain("==I/==D/==R")
    expect(text).toContain("NEVER put EQ_/NE_/GT_/LT_/GE_/LE_ names in code")
    expect(text).not.toContain("TIA Agent")
    expect(text).not.toContain("Dive")
  })

  test("starts with the context of the bound session", () => {
    const text = tiaGuidance({ project: "P", tiaVersion: 16 })
    expect(text.startsWith("<tia_context>")).toBe(true)
    expect(text.indexOf("</tia_context>")).toBeLessThan(text.indexOf("<TIA_Portal_Tools>"))
  })
})

describe("guideInstructions", () => {
  test("is read-only and names the tools it forbids with their prefix", () => {
    const { selected, unselected } = guideInstructions()
    expect(selected).toContain("READ-ONLY")
    expect(selected).toContain(tia("update_block_logic"))
    expect(selected).toContain("provide instructions only")
    expect(selected).toContain("simulate the execution cycle-by-cycle")
    expect(selected).not.toContain("<Code_Language_Preference>")
    expect(unselected).toContain("no longer the Guide agent")
    expect(selected).not.toContain("{{")
    expect(selected).not.toContain("${")
  })

  test("adds the preferred languages in the order given", () => {
    const { selected } = guideInstructions({ languages: ["stl", "scl"] })
    expect(selected).toContain("STL (Statement List), SCL (Structured Control Language)")
    expect(selected).toContain("<Code_Language_Preference>")
  })
})

describe("agentDescription", () => {
  test("says what Super Tia is", () => {
    expect(agentDescription).toBe("Super Tia is a PLC engineering agent for Siemens TIA Portal.")
  })
})

describe("merge", () => {
  test("lists are joined and undefined parts are left out", () => {
    expect(merge(["a", undefined, "b"], "\n")).toBe("a\nb")
    expect(merge([undefined], "\n")).toBe("")
  })
})

describe("Code Mode eligibility", () => {
  test("every write tool is excluded from Code Mode", () => {
    for (const tool of TIA_WRITE_TOOLS) expect(codemodeCallable(tool)).toBe(false)
    for (const tool of MERGE_WRITE_TOOLS) expect(codemodeCallable(tool)).toBe(false)
    expect(codemodeCallable("merge_job_stop")).toBe(false)
    // the prefixed names never match: the caller strips the tia-portal_ prefix first
    expect(codemodeCallable(tia("list_plcs"))).toBe(true)
  })

  test("reads, previews and status tools are script-callable", () => {
    for (const tool of ["list_plcs", "get_block_content", "search_code", "worker_status", "get_tia_version", "scan_open_projects"]) {
      expect(codemodeCallable(tool), tool).toBe(true)
    }
    for (const tool of ["preview_update_block_logic", "preview_import_hmi_screen", "preview_create_hmi_tag", "preview_apply_write_batch"]) {
      expect(codemodeCallable(tool), tool).toBe(true)
    }
    // compile_check left the write list: scripts may compile too.
    expect(codemodeCallable("compile_check")).toBe(true)
  })
})
