import { describe, expect, test } from "bun:test"
import {
  actionAllowed,
  INITIAL_SESSION_SCOPE_STATE,
  transitionSessionScope,
  type SessionScopeEvent,
  type SessionScopeState,
} from "./session-scope-machine"

const granted = (patterns: string[]): SessionScopeState => ({ status: "approved", patterns })

function run(events: SessionScopeEvent[], from = INITIAL_SESSION_SCOPE_STATE): SessionScopeState {
  return events.reduce((state, event) => transitionSessionScope(state, event), from)
}

describe("transitionSessionScope", () => {
  test("grant moves none to approved with the action name as the pattern", () => {
    expect(run([{ type: "grant", pattern: "tia-portal_update_block_logic" }])).toEqual(
      granted(["tia-portal_update_block_logic"]),
    )
  })

  test("granting a second pattern keeps the first", () => {
    expect(run([{ type: "grant", pattern: "tia-portal_update_block_logic" }, { type: "grant", pattern: "merge_copy" }])).toEqual(
      granted(["tia-portal_update_block_logic", "merge_copy"]),
    )
  })

  test("a repeated grant returns the identical state object and appends nothing", () => {
    const state = run([{ type: "grant", pattern: "merge_copy" }])
    expect(transitionSessionScope(state, { type: "grant", pattern: "merge_copy" })).toBe(state)
  })

  test("dispose returns the initial state", () => {
    expect(run([{ type: "grant", pattern: "merge_copy" }, { type: "dispose" }])).toBe(INITIAL_SESSION_SCOPE_STATE)
  })

  test("dispose on no approvals is a no-op returning the same state", () => {
    expect(transitionSessionScope(INITIAL_SESSION_SCOPE_STATE, { type: "dispose" })).toBe(INITIAL_SESSION_SCOPE_STATE)
  })
})

describe("actionAllowed", () => {
  test("exact action name matches", () => {
    expect(actionAllowed("merge_copy", ["merge_copy"])).toBe(true)
  })

  test("prefix* matches by prefix", () => {
    expect(actionAllowed("tia-portal_update_block_logic", ["tia-portal_update_*"])).toBe(true)
  })

  test("prefix* does not match other actions", () => {
    expect(actionAllowed("tia-portal_delete_block", ["tia-portal_update_*"])).toBe(false)
  })

  test("no patterns match nothing", () => {
    expect(actionAllowed("merge_copy", [])).toBe(false)
  })

  test("the bare * pattern matches every action", () => {
    expect(actionAllowed("tia-portal_delete_block", ["*"])).toBe(true)
  })
})
