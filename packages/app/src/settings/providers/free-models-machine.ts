/**
 * The flow behind the "Built-in free models" switch on the providers settings page: the user flips it, the app
 * saves the flag to the configuration, and the Super Tia service restarts to apply it. One attempt at a time;
 * a result of any other attempt is stale and ignored.
 */
export type State =
  | { status: "idle" }
  | { status: "confirming"; attempt: number; on: boolean }
  | { status: "writing"; attempt: number; on: boolean; restart: boolean }
  | { status: "restarting"; attempt: number; on: boolean }

export type Event =
  | { type: "toggled"; attempt: number; on: boolean }
  | { type: "confirm.decided"; attempt: number; proceed: boolean; restart: boolean }
  | { type: "written"; attempt: number; restartable: boolean }
  | { type: "writeFailed"; attempt: number }
  | { type: "restart.settled"; attempt: number }

export const initial: State = { status: "idle" }

/** True while a save or a service restart is in flight; the switch is disabled so one flow runs at a time. */
export const busy = (state: State) => state.status === "writing" || state.status === "restarting"

export function transition(state: State, event: Event): State {
  // A fresh toggle claims the next attempt synchronously. The busy selector disables the switch while a flow
  // runs, so this can only arrive while idle or confirming.
  if (event.type === "toggled") return { status: "confirming", attempt: event.attempt, on: event.on }

  if (
    "attempt" in event &&
    state.status !== "idle" &&
    state.status !== "confirming" &&
    event.attempt !== state.attempt
  )
    return state

  switch (event.type) {
    case "confirm.decided":
      if (state.status !== "confirming") return state

      return event.proceed
        ? { status: "writing", attempt: state.attempt, on: state.on, restart: event.restart }
        : initial
    case "written":
      if (state.status !== "writing") return state

      return event.restartable ? { status: "restarting", attempt: state.attempt, on: state.on } : initial
    case "writeFailed":
      return state.status === "writing" ? initial : state
    case "restart.settled":
      return state.status === "restarting" ? initial : state
  }
}
