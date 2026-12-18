export * as SuperTiaSettings from "./settings.js"

import { Schema } from "effect"
import { Binding, Embedding, Settings } from "@opencode/schema/supertia"

/** The PLC programming languages the guide agent proposes code in. */
export const LANGUAGES = ["scl", "stl"] as const
export type Language = (typeof LANGUAGES)[number]

// The schemas live with Super Tia's RPC (packages/schema), where the app's TIA plugin reads the same shapes.
export { Binding, Embedding, Settings as Info }

export const INITIAL: Settings = {
  languages: ["scl", "stl"],
  docs: { embedding: { type: "none" }, sources: [] },
}

/** The storage keys of the Super Tia plugin, below its namespace. */
export const KEYS = {
  settings: "settings",
  binding: (sessionID: string) => `binding:${sessionID}`,
  /** The binding the app remembers across sessions: a session without its own uses it, until the user forgets it. */
  lastBinding: "binding:last",
  policy: "policy",
  focusNote: (sessionID: string) => `focusNote:${sessionID}`,
} as const

/** A one-shot warning that a TIA tool call reached outside the session's focused devices. */
export type FocusNote = { readonly device: string; readonly focus: readonly string[] }

const isBinding = Schema.is(Binding)
const isSettings = Schema.is(Settings)

/** The binding when the stored value is one; undefined for anything else. */
export function binding(value: unknown): Binding | undefined {
  return isBinding(value) ? value : undefined
}

/** The settings when the stored value is complete; undefined for anything else. */
export function settings(value: unknown): Settings | undefined {
  return isSettings(value) ? value : undefined
}
