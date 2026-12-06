// One session's session-scoped action approvals ("Allow for this session" in the permission dock): the action
// patterns the user granted in this client view, held only in this view's memory for the view's lifetime.
export type SessionScopeState =
  | { readonly status: "none" }
  | { readonly status: "approved"; readonly patterns: readonly string[] }

export type SessionScopeEvent =
  | { readonly type: "grant"; readonly pattern: string }
  | { readonly type: "dispose" }

export const INITIAL_SESSION_SCOPE_STATE: SessionScopeState = Object.freeze({ status: "none" })

export function transitionSessionScope(state: SessionScopeState, event: SessionScopeEvent): SessionScopeState {
  // A pattern already granted for this session grants nothing new, so the state object stays identical and no
  // reactive reader is notified.
  if (event.type === "grant") {
    if (state.status === "approved" && state.patterns.includes(event.pattern)) return state

    return {
      status: "approved",
      patterns: [...(state.status === "approved" ? state.patterns : []), event.pattern],
    }
  }

  return state.status === "none" ? state : INITIAL_SESSION_SCOPE_STATE
}

/**
 * Whether an action matches one of a session's granted patterns, with the headless `--auto` rule
 * (packages/cli/src/run/noninteractive.ts): an exact action name, or a prefix when the pattern ends in `*`.
 */
export function actionAllowed(action: string, patterns: readonly string[]) {
  return patterns.some((pattern) =>
    pattern.endsWith("*") ? action.startsWith(pattern.slice(0, -1)) : action === pattern,
  )
}
