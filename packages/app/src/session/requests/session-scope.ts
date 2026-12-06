import { createEffect, onCleanup, untrack } from "solid-js"
import { createStore } from "solid-js/store"
import type { PermissionRequest } from "@opencode/client/promise"
import type { Data } from "@opencode/client/solid"
import { abort } from "@opencode/util/abort"
import { uuid } from "@opencode/util/uuid"
import type { ServerSDK } from "@/runtime/server/client"
import { sessionTreeIDs } from "./session-request-tree"
import {
  INITIAL_AUTO_APPROVE_STATE,
  needsUser,
  transitionAutoApprove,
  type AutoApproveEffect,
  type AutoApproveEvent,
  type AutoApproveState,
} from "./auto-approve-machine"
import {
  INITIAL_SESSION_SCOPE_STATE,
  actionAllowed,
  transitionSessionScope,
  type SessionScopeEvent,
  type SessionScopeState,
} from "./session-scope-machine"

// Auto-answers a session view's permission requests whose action matches a pattern granted with "Allow for this
// session", and holds the grants themselves. The grants are client memory beside the dock, not a server rule:
// they live and die with the view that granted them, and every request is still answered through the server.
export function createSessionScopeApprovals(input: {
  sdk: ServerSDK
  data: Data
  sessionID: () => string | undefined
  /** Requests this client's manual dock reply is settling or settled, which the auto-answer must not touch. */
  manual: (requestID: string) => boolean
}) {
  // The grants, per session: machine states in the store, the transition itself stays pure in the machine module.
  const [approvals, setApprovals] = createStore<Record<string, SessionScopeState | undefined>>({})
  // One matching request's auto-answer lifecycle, by request.
  const [answers, setAnswers] = createStore<Record<string, AutoApproveState | undefined>>({})
  const replyTimers = new Map<string, ReturnType<typeof setTimeout>>()
  const retries = new Map<string, ReturnType<typeof setTimeout>>()
  const scope = new AbortController()

  const unsubscribe = [
    input.sdk.event.on("permission.asked", (event) => consider(event.data)),
    input.sdk.event.on("permission.replied", (event) => dispatch(event.data.requestID, { type: "resolved" })),
  ]

  onCleanup(() => {
    abort(scope)
    unsubscribe.forEach((stop) => stop())
    untrack(() => Object.keys(answers)).forEach((id) => dispatch(id, { type: "cancel" }))
    untrack(() => Object.keys(approvals)).forEach((id) => applyScope(id, { type: "dispose" }))
  })

  // A request already pending when its pattern is granted, or one that surfaces only after the session's store
  // syncs (the event stream does not replay asks that arrived while this client was disconnected), is claimed
  // here instead of through the event. Reads of the approvals make a new grant rescan the whole tree.
  createEffect(() => {
    for (const id of sessionTreeIDs(input.data.session.list(), input.sessionID())) {
      for (const request of input.data.session.permission.list(id) ?? []) consider(request)
    }
  })

  /** Records the action pattern for this session: "Allow for this session" answered the dock's request "once". */
  function grant(sessionID: string, action: string) {
    applyScope(sessionID, { type: "grant", pattern: action })
  }

  /**
   * Whether this client's session scope owns a request, so the dock must not show it: matching requests are
   * answered automatically, unless the auto-answer gave up or the request must ask in person.
   */
  function hidden(permission: PermissionRequest) {
    if (permission.metadata?.required === true) return false
    const approval = approvals[permission.sessionID]

    if (approval?.status !== "approved" || !actionAllowed(permission.action, approval.patterns)) return false

    return !needsUser(answers[permission.id] ?? INITIAL_AUTO_APPROVE_STATE, true)
  }

  function consider(permission: PermissionRequest) {
    if (permission.metadata?.required === true) return

    if (input.manual(permission.id)) return
    const approval = approvals[permission.sessionID]

    if (approval?.status !== "approved" || !actionAllowed(permission.action, approval.patterns)) return
    dispatch(permission.id, { type: "approve", sessionID: permission.sessionID, projectID: undefined, runId: uuid() })
  }

  function dispatch(requestID: string, event: AutoApproveEvent) {
    const state = untrack(() => answers[requestID]) ?? INITIAL_AUTO_APPROVE_STATE
    const result = transitionAutoApprove(state, event)

    if (result.state !== state)
      setAnswers({ [requestID]: result.state.status === "pending" ? undefined : result.state })

    result.effects.forEach((effect) => execute(requestID, effect))
  }

  function applyScope(sessionID: string, event: SessionScopeEvent) {
    const state = untrack(() => approvals[sessionID] ?? INITIAL_SESSION_SCOPE_STATE)
    const next = transitionSessionScope(state, event)

    if (next !== state) setApprovals({ [sessionID]: next })
  }

  function execute(requestID: string, effect: AutoApproveEffect) {
    if (effect.type === "clear-reply-timer") {
      clearTimeout(replyTimers.get(requestID))
      replyTimers.delete(requestID)

      return
    }

    if (effect.type === "reply") {
      const result = { runId: effect.runId, attempt: effect.attempt }
      replyTimers.set(
        requestID,
        setTimeout(() => dispatch(requestID, { type: "reply.timed-out", ...result }), effect.timeoutMs),
      )
      // A request another client, the dock's manual reply, or an earlier attempt whose response was lost already
      // answered counts as replied.
      void input.data.session.permission.reply({ sessionID: effect.sessionID, requestID, decision: "once" }).then(
        () => dispatch(requestID, { type: "reply.succeeded", ...result }),
        () => dispatch(requestID, { type: "reply.failed", ...result }),
      )

      return
    }

    clearTimeout(retries.get(requestID))
    retries.delete(requestID)

    if (effect.type === "cancel-retry") return
    retries.set(
      requestID,
      setTimeout(() => {
        retries.delete(requestID)
        dispatch(requestID, { type: "retry.due", runId: effect.runId, attempt: effect.attempt })
      }, effect.delayMs),
    )
  }

  return { grant, hidden }
}
