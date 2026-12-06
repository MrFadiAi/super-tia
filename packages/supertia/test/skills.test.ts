import { describe, expect, test } from "bun:test"
import {
  NAME,
  SKILL_ERRORS,
  availableSkills,
  formatSkillInfo,
  formatSkillList,
  formatSkillSearch,
  parseSkillDocument,
  searchSkills,
  skillDocument,
  validNewName,
  type SkillSummary,
} from "../src/skills.js"

const skill = (id: string, name: string, description: string): SkillSummary => ({ id, name, description, location: `skill://${id}` })
const skills = [
  skill("guide-mode", "Guide Mode", "Use when the user wants\nstep-by-step instructions."),
  skill("call-graph", "Call Graph", "Generates Mermaid call trees from tag_usage."),
  skill("troubleshoot", "Troubleshoot", "Symptom → fix loop for PLC faults and alarms."),
]

describe("formatSkillList", () => {
  test("lists the skills sorted by name with the first line of each description", () => {
    expect(formatSkillList(skills)).toBe(
      [
        "Installed skills (3):",
        "- Call Graph: Generates Mermaid call trees from tag_usage.",
        "- Guide Mode: Use when the user wants",
        "- Troubleshoot: Symptom → fix loop for PLC faults and alarms.",
      ].join("\n"),
    )
  })

  test("says so when there are none", () => {
    expect(formatSkillList([])).toBe("No skills are currently installed.")
  })
})

describe("searchSkills and formatSkillSearch", () => {
  test("finds a skill by words in its name and description, whatever the case", () => {
    expect(searchSkills(skills, "mermaid").map((item) => item.id)).toEqual(["call-graph"])
    expect(searchSkills(skills, "PLC ALARMS").map((item) => item.id)).toEqual(["troubleshoot"])
    expect(searchSkills(skills, "graph faults")).toEqual([])
  })

  test("formats what was found, or that nothing was", () => {
    expect(formatSkillSearch("mermaid", searchSkills(skills, "mermaid"))).toBe(
      "Skills matching 'mermaid' (1):\n- Call Graph: Generates Mermaid call trees from tag_usage.",
    )
    expect(formatSkillSearch("zzz", [])).toBe("No skills match 'zzz'.")
  })
})

describe("formatSkillInfo and availableSkills", () => {
  test("describes a skill without its body", () => {
    expect(formatSkillInfo(skills[0]!)).toBe(
      [
        "## Skill info: Guide Mode",
        "**Description:**",
        "Use when the user wants\nstep-by-step instructions.",
        "**Base directory:** skill://guide-mode",
        "(Use the skill tool to load the full instructions.)",
      ].join("\n"),
    )
  })

  test("names the skills there are, and at most fifty", () => {
    expect(availableSkills(skills)).toBe("Available skills: Call Graph, Guide Mode, Troubleshoot")
    expect(availableSkills([])).toBe("No skills are installed.")
    const many = Array.from({ length: 60 }, (_, index) => skill(`s${index}`, `s${index}`, "d"))
    expect(availableSkills(many)).toContain("… (60 in total)")
  })
})

describe("skillDocument and parseSkillDocument", () => {
  test("writes a SKILL.md and reads it back", () => {
    const text = skillDocument({ name: "motor-control", description: "Use for motor control blocks.", body: "# Motor\n\nSteps.\n" })
    expect(text).toBe("---\nname: motor-control\ndescription: Use for motor control blocks.\n---\n\n# Motor\n\nSteps.\n")
    expect(parseSkillDocument(text)).toEqual({ name: "motor-control", description: "Use for motor control blocks.", body: "# Motor\n\nSteps." })
  })

  test("a description of several lines is folded and read back as one", () => {
    const text = skillDocument({ name: "x-y", description: "First line.\nSecond line.\n", body: "Body" })
    expect(text).toContain("description: >\n  First line.\n  Second line.")
    expect(parseSkillDocument(text)?.description).toBe("First line. Second line.")
  })

  test("reads the form OpenCode's own skills use and refuses a file without a description", () => {
    expect(parseSkillDocument("---\r\nname: abc\r\n---\r\nBody here\r\n")).toBeUndefined()
    expect(parseSkillDocument("no front matter")).toBeUndefined()
    expect(parseSkillDocument("---\ndescription: >\n  Only a description.\n---\nBody")).toBeUndefined()
  })
})

describe("names", () => {
  test("a skill name is lower-case words with single dashes", () => {
    for (const good of ["guide-mode", "code2", "a", "tia-portal-basics"]) expect(NAME.test(good)).toBe(true)
    for (const bad of ["Guide", "two  words", "-lead", "trail-", "double--dash", "under_score", ""]) expect(NAME.test(bad)).toBe(false)
    expect(validNewName("ok-name")).toBeUndefined()
    expect(validNewName("Bad Name")).toBe(SKILL_ERRORS.invalidName)
    expect(SKILL_ERRORS.missingSkill("x")).toBe("Error: Skill 'x' is not installed.")
    expect(SKILL_ERRORS.exists("x")).toContain("overwrite=true")
  })
})
