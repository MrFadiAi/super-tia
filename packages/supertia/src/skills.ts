// Super Tia's `skills` tool: list, find, read about, create, install and remove skills. The texts are
// those of the old agent's skill tools; the file work is done in the server (core).

/** A skill as the tools see it: the model loads it with `id`; `name` is what the list shows. */
export type SkillSummary = {
  readonly id: string
  readonly name: string
  readonly description: string
  /** Where its files are: a folder, or `skill://<id>` for one that is built in. */
  readonly location: string
}

/** A skill name is lower-case words joined by single dashes. */
export const NAME = /^[a-z0-9]+(-[a-z0-9]+)*$/

export const SKILL_FILE = "SKILL.md"

const firstLine = (text: string) => text.split("\n").find((line) => line.trim() !== "")?.trim() ?? ""

/** `Installed skills (N):` and one line per skill, or that there are none. */
export function formatSkillList(skills: readonly SkillSummary[]) {
  if (skills.length === 0) return "No skills are currently installed."
  return [
    `Installed skills (${skills.length}):`,
    ...skills.toSorted((a, b) => a.name.localeCompare(b.name)).map((skill) => `- ${skill.name}: ${firstLine(skill.description)}`),
  ].join("\n")
}

/** The skills whose name or description contains the words of the query. */
export function searchSkills(skills: readonly SkillSummary[], query: string) {
  const words = query.toLowerCase().split(/\s+/).filter(Boolean)
  return skills
    .filter((skill) => {
      const text = `${skill.name} ${skill.description}`.toLowerCase()
      return words.every((word) => text.includes(word))
    })
    .toSorted((a, b) => a.name.localeCompare(b.name))
}

/** `Skills matching '<query>' (N):` and one line per skill found. */
export function formatSkillSearch(query: string, skills: readonly SkillSummary[]) {
  if (skills.length === 0) return `No skills match '${query}'.`
  return [
    `Skills matching '${query}' (${skills.length}):`,
    ...skills.map((skill) => `- ${skill.name}: ${firstLine(skill.description)}`),
  ].join("\n")
}

/** What is known about a skill without its instructions. */
export function formatSkillInfo(skill: SkillSummary) {
  return [
    `## Skill info: ${skill.name}`,
    `**Description:**`,
    skill.description,
    `**Base directory:** ${skill.location}`,
    "(Use the skill tool to load the full instructions.)",
  ].join("\n")
}

/** The names of the skills there are, for a message that names one that does not exist. */
export function availableSkills(skills: readonly SkillSummary[], limit = 50) {
  const names = skills.toSorted((a, b) => a.name.localeCompare(b.name)).map((skill) => skill.name)
  if (names.length === 0) return "No skills are installed."
  return `Available skills: ${names.slice(0, limit).join(", ")}${names.length > limit ? `, … (${names.length} in total)` : ""}`
}

/** The text of a new SKILL.md: name and description in the front matter, the body below. */
export function skillDocument(input: { name: string; description: string; body: string }) {
  const description = input.description.includes("\n")
    ? `description: >\n${input.description.trim().split("\n").map((line) => `  ${line.trim()}`).join("\n")}`
    : `description: ${input.description.trim()}`
  return ["---", `name: ${input.name}`, description, "---", "", input.body.trim(), ""].join("\n")
}

/** The name, description and body of a SKILL.md; undefined when it has no front matter or no description. */
export function parseSkillDocument(text: string) {
  const match = /^---\r?\n([\s\S]*?)\r?\n---(?:\r?\n|$)([\s\S]*)$/.exec(text)
  if (!match) return
  const lines = match[1]!.split(/\r?\n/)
  let name: string | undefined
  const description: string[] = []
  for (const [index, line] of lines.entries()) {
    const named = /^name:\s*(.+)$/.exec(line)
    if (named) name = named[1]!.trim()
    const described = /^description:\s*(.*)$/.exec(line)
    if (!described) continue
    if (described[1]!.trim() && described[1]!.trim() !== ">" && described[1]!.trim() !== "|") description.push(described[1]!.trim())
    for (const more of lines.slice(index + 1)) {
      if (/^\s+/.test(more)) description.push(more.trim())
      else break
    }
  }
  if (!name || description.length === 0) return
  return { name, description: description.join(" "), body: match[2]!.trim() }
}

export type SkillAction =
  | "list"
  | "search"
  | "info"
  | "create"
  | "install"
  | "uninstall"

/** The error texts of the skill tools, as before. */
export const SKILL_ERRORS = {
  invalidName:
    "Error: Invalid skill name. Use only lowercase letters, digits, and single dashes (e.g., 'code-review').",
  emptyDescription: "Error: Skill description must not be empty.",
  emptyQuery: "Error: search query must not be empty.",
  missingSkill: (name: string) => `Error: Skill '${name}' is not installed.`,
  exists: (name: string) => `Error: Skill '${name}' already exists. Set overwrite=true to replace it.`,
} as const

/** Whether the name a new skill gets is one the skill tools accept. */
export function validNewName(name: string) {
  return NAME.test(name) ? undefined : SKILL_ERRORS.invalidName
}
