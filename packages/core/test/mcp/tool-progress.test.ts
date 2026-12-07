import { describe, expect } from "bun:test"
import { Effect, Layer } from "effect"
import { Session } from "@opencode/core/session"
import { testEffect } from "../lib/effect"
import { permissionLayer } from "../lib/permission"
import { executeTool, toolIdentity } from "../lib/tool"
import { stdio } from "./harness"
import { world } from "./harness"

const it = testEffect(Layer.empty)
const SESSION = Session.ID.make("ses_progress")

describe("MCP tool progress", () => {
  it.live("forwards the server's progress ticks to the tool's progress sink, throttled", () =>
    Effect.gen(function* () {
            const places = yield* world
      const place = yield* places.open({
        servers: { direct: stdio({ era: "modern" }, { codemode: false }) },
        permission: permissionLayer({ assert: () => Effect.void }),
      })
      const tools = place.tools
      yield* place.settled("direct")
      yield* place.mcpTool.flush

      const ticks: Array<Record<string, unknown>> = []
      const result = yield* executeTool(tools, {
        sessionID: SESSION,
        ...toolIdentity,
        progress: (update) => Effect.sync(() => ticks.push(update)),
        call: {
          type: "tool-call",
          id: "call_progress",
          name: "direct_progress",
          input: {
            ticks: [
              { progress: 1, total: 3, message: "block 1/3" },
              { progress: 2, message: "block 2/3" },
              { progress: 3, total: 3, delayMs: 600 },
            ],
          },
        },
      })

      expect(result.status).toBe("completed")
      // First tick emits; the second lands within the 500 ms window and is suppressed; the third
      // arrives after a 600 ms gap and emits again. Payload rides through additively.
      expect(ticks).toEqual([
        { progress: 1, total: 3, message: "block 1/3" },
        { progress: 3, total: 3 },
      ])
    }))
})
