export * as SuperTiaCommandsPlugin from "./commands.js"

import type { CommandInvocation } from "@opencode/plugin/effect/command"
import type { Context } from "@opencode/plugin/effect/plugin"
import { GUIDE, REVIEW } from "@opencode/supertia/agents"
import { TIA_SERVER, tia } from "@opencode/supertia/prompt"
import { Agent } from "@opencode/schema/agent"
import { Effect } from "effect"

/** The text after the command name. */
const argument = (input: CommandInvocation) => input.prompt.text.trim()

/** The prompt as the user typed it, with the template in front of what they typed. */
const send = (ctx: Context, input: CommandInvocation, template: string, agent?: string) =>
  Effect.gen(function* () {
    if (agent) yield* ctx.session.switchAgent({ sessionID: input.sessionID, agent: Agent.ID.make(agent) })
    const text = [template, argument(input)].filter(Boolean).join("\n\n")
    yield* ctx.session.prompt({ ...input.prompt, sessionID: input.sessionID, text, delivery: input.delivery })
  }).pipe(Effect.asVoid)

const SCAN =
  "Use tia-portal_scan_open_projects to find the TIA Portal projects that are open. Show me, for each: the TIA Portal version, the project name and path, and its PLCs. Then ask me which project this session should work on and which devices you should focus on, and bind the session with tia_bind."
const GUIDE_DEFAULT =
  "Explore the TIA Portal project this session is bound to and tell me what you see: PLCs, program blocks, tag tables, HMI screens. If no project is bound, start with tia-portal_scan_open_projects and ask me."
const REVIEW_DEFAULT = "Review the PLC blocks I name against IEC 61131-3; if I name none, ask me which PLC and blocks to review."
const ROLLOUT =
  "Start a roll-out: call merge_status for the project that is open in TIA Portal and show me where it stands. If the project is not set up yet, walk me through the setup one step at a time. Nothing is written until I say yes."
const DOWNLOAD =
  "Prepare a PLC download: call tia-portal_download_plcs with confirm=false for the PLCs named below (all PLCs when nothing is named) and show me the readiness report. Download only when I say yes, then one PLC at a time with confirm=true."

/** The `/tia-*` commands: the TIA Portal workflows in one word. */
export const register = Effect.fn("SuperTia.commands")(function* (ctx: Context) {
  yield* ctx.command.transform((editor) => {
    editor.add({
      name: "tia-scan",
      description: `Find the open TIA Portal projects and bind this session to one (${TIA_SERVER})`,
      execute: (input) => send(ctx, input, SCAN),
    })
    editor.add({
      name: "tia-guide",
      description: "Ask the read-only Guide agent; give your question after the command",
      execute: (input) => send(ctx, input, GUIDE_DEFAULT, GUIDE),
    })
    editor.add({
      name: "tia-review",
      description: "Ask the Review agent for an IEC 61131-3 review of the blocks you name",
      execute: (input) => send(ctx, input, REVIEW_DEFAULT, REVIEW),
    })
    editor.add({
      name: "tia-build",
      description: "Leave Guide or Review mode: back to the build agent",
      execute: (input) => send(ctx, input, "", "build"),
    })
    editor.add({
      name: "tia-rollout",
      description: "Put the software of one PLC on the other PLCs of its group (the TiaMerge roll-out)",
      execute: (input) => send(ctx, input, ROLLOUT),
    })
    editor.add({
      name: "tia-download",
      description: `Check that PLCs are ready to download, then download after your yes (${tia("download_plcs")})`,
      execute: (input) => send(ctx, input, DOWNLOAD),
    })
  })
})
