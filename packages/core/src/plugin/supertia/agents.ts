export * as SuperTiaAgentsPlugin from "./agents.js"

import type { Context } from "@opencode/plugin/effect/plugin"
import { guideInstructions, reviewInstructions } from "@opencode/supertia/prompt"
import {
  GUIDE,
  GUIDE_DESCRIPTION,
  GUIDE_NAME,
  REVIEW,
  REVIEW_DESCRIPTION,
  REVIEW_NAME,
  guideRules,
  writeAskRules,
} from "@opencode/supertia/agents"
import { Agent } from "@opencode/schema/agent"
import { Effect } from "effect"

/**
 * Registers Super Tia's two agents — the read-only Guide and the Review agent — and makes every
 * agent ask the user before a write to TIA Portal or an HMI panel. The picker lists Super Tia's
 * own agents only: the generic Plan mode of the base stays out of it (hidden, still there for
 * config and for the tools that look agents up by id).
 */
export const register = Effect.fn("SuperTia.agents")(function* (ctx: Context, languages: readonly string[]) {
  yield* ctx.agent.transform((editor) => {
    // The last rule that matches wins, so these come after everything the configuration added.
    for (const agent of editor.list()) agent.permissions.push(...writeAskRules())

    editor.update(Agent.ID.make("plan"), (agent) => {
      agent.hidden = true
    })

    editor.update(Agent.ID.make("build"), (agent) => {
      agent.description = "Does the work in the open TIA Portal project: reads, writes, compiles, rolls out and downloads; asks before every write."
    })

    const guide = guideInstructions({ languages })
    editor.update(GUIDE, (agent) => {
      agent.name = Agent.Name.make(GUIDE_NAME)
      agent.description = GUIDE_DESCRIPTION
      agent.mode = "primary"
      agent.instructions = { selected: guide.selected, unselected: guide.unselected }
      agent.permissions.push(...guideRules())
    })

    editor.update(REVIEW, (agent) => {
      agent.name = Agent.Name.make(REVIEW_NAME)
      agent.description = REVIEW_DESCRIPTION
      agent.mode = "primary"
      agent.instructions = reviewInstructions
      // Created here, so the loop above did not see it.
      agent.permissions.push(...writeAskRules())
    })
  })
})
