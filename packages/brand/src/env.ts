// Every OPENCODE_X variable is also read as SUPERTIA_X. An OPENCODE_X that is already set wins, so
// nothing that worked before changes meaning. The alias runs once, at process start, through
// `@opencode/brand/env-alias`, which entrypoints import before anything else.

const PREFIX = "SUPERTIA_"
const TARGET = "OPENCODE_"

/**
 * Copies each `SUPERTIA_X` of `env` to `OPENCODE_X` when that one is unset, and returns the names
 * that were set. The default is the live environment.
 */
export function aliasEnvironment(env: NodeJS.ProcessEnv = process.env): readonly string[] {
  const aliased: string[] = []
  for (const [key, value] of Object.entries(env)) {
    if (value === undefined || !key.startsWith(PREFIX)) continue
    const target = TARGET + key.slice(PREFIX.length)
    if (env[target] !== undefined) continue
    env[target] = value
    aliased.push(target)
  }
  return aliased
}
