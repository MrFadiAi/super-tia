export * as SuperTiaSkillsPlugin from "./skills.js"

import type { Context } from "@opencode/plugin/effect/plugin"
import { Effect } from "effect"
import { ConfigMarkdown } from "../../config/markdown.js"
import { Skill } from "../../skill.js"
import { AbsolutePath } from "../../schema.js"
import batchOperations from "./skills/batch-operations/SKILL.md" with { type: "text" }
import callGraph from "./skills/call-graph/SKILL.md" with { type: "text" }
import codeExplain from "./skills/code-explain/SKILL.md" with { type: "text" }
import codeReviewMode from "./skills/code-review-mode/SKILL.md" with { type: "text" }
import createBlock from "./skills/create-block/SKILL.md" with { type: "text" }
import documentation from "./skills/documentation/SKILL.md" with { type: "text" }
import guideMode from "./skills/guide-mode/SKILL.md" with { type: "text" }
import hmiDesign from "./skills/hmi-design/SKILL.md" with { type: "text" }
import navigation from "./skills/navigation/SKILL.md" with { type: "text" }
import troubleshoot from "./skills/troubleshoot/SKILL.md" with { type: "text" }

/** The ten TIA Portal skills of Super Tia, by the name the model loads them with. */
export const SKILLS = {
  "batch-operations": batchOperations,
  "call-graph": callGraph,
  "code-explain": codeExplain,
  "code-review-mode": codeReviewMode,
  "create-block": createBlock,
  documentation,
  "guide-mode": guideMode,
  "hmi-design": hmiDesign,
  navigation,
  troubleshoot,
} as const

/** The skill in a SKILL.md: its name and description from the front matter, its body below; undefined without a description. */
export function parse(id: string, text: string) {
  const markdown = ConfigMarkdown.parseOption(text)
  const description = typeof markdown?.data.description === "string" ? markdown.data.description.trim() : undefined
  if (!markdown || !description) return
  return {
    id: Skill.ID.make(id),
    name: Skill.Name.make(typeof markdown.data.name === "string" ? markdown.data.name : id),
    description,
    path: AbsolutePath.make(Skill.uri(id, "SKILL.md")),
    content: markdown.content.trim(),
  }
}

/** Lists the ten skills where the `skill` tool finds them; a skill whose file cannot be read is logged and left out. */
export const register = Effect.fn("SuperTia.skills")(function* (ctx: Context) {
  const skills: Skill.Info[] = []
  for (const [id, text] of Object.entries(SKILLS)) {
    const skill = parse(id, text)
    if (!skill) {
      yield* Effect.logError("Super Tia skill could not be read", { skill: id })
      continue
    }
    skills.push(Skill.Info.make(skill))
  }
  yield* ctx.skill.transform((editor) => {
    for (const skill of skills) editor.add(skill)
  })
})
