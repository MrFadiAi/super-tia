export * as SuperTiaPolicyPlugin from "./policy.js"

import { Effect } from "effect"
import type { Context } from "@opencode/plugin/effect/plugin"
import { type PolicyConfig, evaluate } from "@opencode/supertia/policy"

/**
 * Registers the permission.evaluate hook that allows TIA Portal tool calls targeting trusted
 * roots without a host-side ask. Reads, previews, opens and writes alike - the worker's
 * preview -> token -> apply chain remains the write gate. Everything else passes through
 * untouched. Config is explicit (storage key "policy"); nothing is inferred from the cwd.
 */
export const register = Effect.fn("SuperTia.policy")(function* (ctx: Context, config: PolicyConfig) {
  yield* ctx.permission.hook("evaluate", (event) =>
    Effect.sync(() => {
      const decision = evaluate(
        {
          action: event.action,
          input: (event.metadata?.input as Record<string, unknown> | undefined) ?? undefined,
        },
        config,
      )
      if (decision === "allow") event.effect = "allow"
    }),
  )
})
