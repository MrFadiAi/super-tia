import { expect, jest, test } from "bun:test"
import { type Chat, type ChatHost, openInChat } from "./tabs"

/** An app that lists what `listed` says, and records every tab opened in its layout. */
function host(listed: () => readonly Chat[]) {
  const opened: Parameters<ChatHost["layout"]["open"]>[] = []

  const ctx: ChatHost = {
    sessions: { list: listed },
    layout: {
      open: (...args) => void opened.push(args),
    },
  }

  return { ctx, opened }
}

/** Moves the fake clock forward one pause at a time, letting the waiting function continue between them. */
async function elapse(ms: number) {
  for (let left = ms; left > 0; left -= 100) {
    jest.advanceTimersByTime(100)

    for (let tick = 0; tick < 5; tick++) await Promise.resolve()
  }
}

test("the tab opens in the new chat once the app lists it and knows where it runs, and not before", async () => {
  jest.useFakeTimers()

  try {
    let polls = 0

    const { ctx, opened } = host(() => {
      polls++

      // Not listed for two polls, then listed before the app knows its folder, then complete.
      return polls < 3 ? [] : polls < 5 ? [{ id: "ses_1" }] : [{ id: "ses_1", location: { directory: "D:/Proj" } }]
    })

    const run = openInChat(ctx, "ses_1", "rollout")
    await elapse(200)

    expect(opened).toEqual([])

    await elapse(400)
    await run

    expect(polls).toBe(5)
    expect(opened).toHaveLength(1)
    expect(opened[0]?.[0]).toBe("tia:rollout")
    expect(opened[0]?.[1]).toEqual({ id: "ses_1", location: { directory: "D:/Proj" } })
    expect(opened[0]?.[2]).toEqual({ tab: "select", background: true })
  } finally {
    jest.useRealTimers()
  }
})

test("a chat the app never lists, or whose folder never comes, opens nothing, and the waiting ends", async () => {
  jest.useFakeTimers()

  try {
    const { ctx, opened } = host(() => [{ id: "ses_1" }])

    const run = openInChat(ctx, "ses_1", "portal")
    await elapse(10_000)
    await run

    expect(opened).toEqual([])
  } finally {
    jest.useRealTimers()
  }
})
