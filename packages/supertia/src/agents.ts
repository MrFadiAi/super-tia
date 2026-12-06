// Super Tia's agents and what each may do to a TIA Portal project. The rules are data, so they are
// checked with OpenCode's own permission evaluation in the tests.
import type { Permission } from "@opencode/schema/permission"
import { MERGE_WRITE_TOOLS, TIA_SERVER, TIA_WRITE_TOOLS, tia } from "./prompt.js"

export const GUIDE = "guide"
export const REVIEW = "review"

export const GUIDE_NAME = "Guide"
export const GUIDE_DESCRIPTION =
  "Read-only TIA Portal instructor: explores the open project and gives step-by-step instructions to apply by hand. Writes nothing."
export const REVIEW_NAME = "Review"
export const REVIEW_DESCRIPTION =
  "Codes and reviews: does the work of the build agent and appends an IEC 61131-3 review to every response that shows code."

/** Super Tia's own tools that change the configuration or the rules file; the user is asked before each of them. */
export const SETUP_WRITE_TOOLS = ["tia_add_preset", "tia_import_apply"] as const

/** Every tool that writes to TIA Portal, an HMI panel or Super Tia's configuration; the user is asked before each of them. */
export const WRITE_TOOLS: readonly string[] = [
  ...TIA_WRITE_TOOLS.map(tia),
  ...MERGE_WRITE_TOOLS.map((tool) => tool),
  ...SETUP_WRITE_TOOLS,
]

/**
 * Super Tia's own tools that only read, or change this session's binding alone: the guide may use them. index_docs
 * is not among them: it writes the index, so it is left to the build agent and the settings page.
 */
export const READ_TOOLS = [
  "tia_status",
  "tia_bind",
  "tia_unbind",
  "tia_presets",
  "tia_import",
  "search_docs",
  "list_indexed_docs",
] as const

/** Added to every agent: a write to TIA Portal or an HMI panel asks the user first. */
export function writeAskRules(): Permission.Ruleset {
  return WRITE_TOOLS.map((tool) => ({ action: tool, resource: "*", effect: "ask" }))
}

/** The guide agent: nothing that changes a file, a PLC or an HMI panel. */
export function guideRules(): Permission.Ruleset {
  return [
    { action: "*", resource: "*", effect: "deny" },
    { action: "read", resource: "*", effect: "allow" },
    { action: "glob", resource: "*", effect: "allow" },
    { action: "grep", resource: "*", effect: "allow" },
    { action: "webfetch", resource: "*", effect: "allow" },
    { action: "websearch", resource: "*", effect: "allow" },
    { action: "question", resource: "*", effect: "allow" },
    { action: "skill", resource: "*", effect: "allow" },
    // Everything of the worker and of the roll-out engine may be read.
    { action: `${TIA_SERVER}_*`, resource: "*", effect: "allow" },
    { action: "merge_*", resource: "*", effect: "allow" },
    { action: "extract_*", resource: "*", effect: "allow" },
    { action: "query_*", resource: "*", effect: "allow" },
    { action: "trace_tag", resource: "*", effect: "allow" },
    { action: "coverage_gap", resource: "*", effect: "allow" },
    { action: "list_extraction_cache", resource: "*", effect: "allow" },
    ...READ_TOOLS.map((tool) => ({ action: tool, resource: "*", effect: "allow" as const })),
    ...WRITE_TOOLS.map((tool) => ({ action: tool, resource: "*", effect: "deny" as const })),
    // Compiling changes the project's compiled state; the guide leaves that to the user.
    { action: tia("compile_check"), resource: "*", effect: "deny" },
  ]
}
