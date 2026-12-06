export * as SuperTiaPolicy from "./policy.js"

import { Schema } from "effect"

/**
 * The trusted-root policy for TIA Portal tools (the B1 design, conditions-bound).
 * Trusted roots are EXPLICIT configuration (default empty, never inferred from the working
 * directory): a TIA Portal tool call whose target project path lies inside a configured root does
 * not ask. The write-safety model is untouched - the worker's preview -> safetyToken -> apply
 * chain keeps gating every write, and the merge engine's undo/unsaved-project gates stay
 * worker-side. What changes is only the host-side ask: inside a trusted root the host no longer
 * asks on top.
 *
 * Outside trusted roots everything asks exactly as before; the run-scoped --tia-scope flag lets
 * an unattended run declare, at run start, which action patterns are consented for that run.
 */

/** The policy configuration a user sets explicitly. */
export const PolicyConfigSchema = Schema.Struct({
  /** Absolute folders whose TIA Portal projects may be worked on without a host-side ask. */
  trustedRoots: Schema.Array(Schema.String),
})
export type PolicyConfig = Schema.Schema.Type<typeof PolicyConfigSchema>

/** Explicitly nothing is trusted until the user names roots. */
export const DEFAULT_POLICY: PolicyConfig = { trustedRoots: [] }

/** The policy config when the stored value validates; undefined for anything else. */
export function policy(value: unknown): PolicyConfig | undefined {
  return Schema.is(PolicyConfigSchema)(value) ? value : undefined
}

/** Forward slashes, no trailing slash (except a bare drive root), lower-cased for comparison. */
export function normalizeRoot(root: string): string | undefined {
  const trimmed = root.trim().replaceAll("\\", "/")
  if (!trimmed) return undefined
  const absolute = /^[a-z]:\//i.test(trimmed) || trimmed.startsWith("//") || trimmed.startsWith("/")
  if (!absolute) return undefined
  const stripped = /^[a-z]:\/$/i.test(trimmed) ? trimmed : trimmed.replace(/\/+$/, "")
  return stripped.toLowerCase()
}

/** Normalize a root list: drop empties and relative entries, dedupe, keep order. */
export function normalizeRoots(roots: readonly string[]): string[] {
  const seen = new Set<string>()
  for (const root of roots) {
    const normalized = normalizeRoot(root)
    if (normalized) seen.add(normalized)
  }
  return [...seen]
}

/** True when `target` is the root itself or lies under it (case-insensitive, separator-normalized). */
export function inTrustedRoot(target: string, roots: readonly string[]): boolean {
  const normalized = target.trim().replaceAll("\\", "/").replace(/\/+$/, "").toLowerCase()
  if (!normalized) return false
  return roots.some((root) => normalized === root || normalized.startsWith(root + "/"))
}

/** The action names Super Tia's TIA Portal tools assert permissions under (the dock matches the same prefixes). */
export function isTiaAction(action: string): boolean {
  return action.startsWith("tia-portal_") || action.startsWith("merge_")
}

/** The project path a TIA tool call targets, when its input carries one. */
export function tiaTargetPath(input: Record<string, unknown> | undefined): string | undefined {
  if (!input) return undefined
  for (const key of ["projectPath", "projectDirectory"]) {
    const value = input[key]
    if (typeof value === "string" && value.trim()) return value.trim()
  }
  return undefined
}

/**
 * The policy decision for one TIA tool call: "allow" when the target lies inside a configured
 * trusted root (no host-side ask), undefined otherwise (ask exactly as before).
 */
export function evaluate(input: { readonly action: string; readonly input?: Record<string, unknown> }, config: PolicyConfig): "allow" | undefined {
  if (!isTiaAction(input.action)) return undefined
  const target = tiaTargetPath(input.input)
  if (!target) return undefined
  return inTrustedRoot(target, config.trustedRoots) ? "allow" : undefined
}

/**
 * The run-scoped consent check for an unattended run (--tia-scope "pattern,prefix*"): true when
 * the action matches one of the patterns declared at run start (exact, or a prefix ending in *).
 * This is the headless consent event; it never covers metadata.required asks - the caller keeps
 * that check.
 */
export function inScope(action: string, patterns: readonly string[]): boolean {
  return patterns.some((pattern) => (pattern.endsWith("*") ? action.startsWith(pattern.slice(0, -1)) : action === pattern))
}
