import { describe, expect, test } from "bun:test"
import { initial, transition } from "./free-models-machine"

const toggled = (attempt: number, on: boolean) => ({ type: "toggled", attempt, on } as const)

describe("free models toggle flow", () => {
  test("a toggle opens the confirm; cancelling returns to idle", () => {
    const confirming = transition(initial, toggled(1, true))
    expect(confirming).toEqual({ status: "confirming", attempt: 1, on: true })
    expect(transition(confirming, { type: "confirm.decided", attempt: 1, proceed: false, restart: false })).toEqual(initial)
  })

  test("confirming with restart runs writing, restarting, then settles", () => {
    const confirming = transition(initial, toggled(2, false))
    const writing = transition(confirming, { type: "confirm.decided", attempt: 2, proceed: true, restart: true })
    expect(writing).toEqual({ status: "writing", attempt: 2, on: false, restart: true })
    expect(transition(writing, { type: "written", attempt: 2, restartable: true })).toEqual({
      status: "restarting",
      attempt: 2,
      on: false,
    })
    expect(transition(writing, { type: "written", attempt: 2, restartable: false })).toEqual(initial)
    expect(transition({ status: "restarting", attempt: 2, on: false }, { type: "restart.settled", attempt: 2 })).toEqual(initial)
  })

  test("a failed write or a stale result leaves the flow idle", () => {
    const writing = { status: "writing", attempt: 3, on: true, restart: false } as const
    expect(transition(writing, { type: "writeFailed", attempt: 3 })).toEqual(initial)
    // A result of another attempt is ignored, so a late failure cannot settle a newer flow.
    const newer = transition(initial, toggled(4, true))
    expect(transition(newer, { type: "writeFailed", attempt: 3 })).toEqual(newer)
    expect(transition(newer, { type: "written", attempt: 3, restartable: true })).toEqual(newer)
    // A second toggle while confirming replaces the flow with the new attempt.
    expect(transition(newer, toggled(5, false))).toEqual({ status: "confirming", attempt: 5, on: false })
  })
})
