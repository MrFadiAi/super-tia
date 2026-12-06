// The `supertia merge` commands: TiaMerge's command line, handed to the worker host word for word. The host
// checks the options again with TiaMerge's own rules, finds the TIA Portal version that has the project open,
// prints what the command prints and ends with TiaMerge's exit code (0 to 4).

import { Option } from "effect"
import { Effect } from "effect"
import { options, run } from "../../../services/worker"

/** An option as TiaMerge spells it and the flag of the command it comes from. */
type Option_ = readonly [name: string, flag: string]

/** What a flag gave: the value itself, or nothing for a flag that was not given. */
export function given(value: unknown): unknown {
  return Option.isOption(value) ? Option.getOrUndefined(value) : value
}

/** True when the flag was not given. */
export const absent = (value: unknown) =>
  value === undefined || value === false || (Option.isOption(value) && Option.isNone(value)) || (Array.isArray(value) && value.length === 0)

/** The words for the worker host: `merge`, the command, its options, then the ones of every command. */
export function words(command: string, input: Record<string, unknown>, list: readonly Option_[]): string[] {
  const values: Record<string, unknown> = {}
  for (const [name, flag] of list) values[name] = given(input[flag])
  values.project = given(input.project)
  values["tia-version"] = given(input.version)
  values.wait = given(input.wait)
  return ["merge", command, ...options(values, [...list.map(([name]) => name), "project", "tia-version", "wait"])]
}

/**
 * The handler of one merge command. `needs` names the options the command cannot do without, with what it says
 * when one is missing.
 */
export function merge(command: string, list: readonly Option_[], needs: readonly (readonly [string, string])[] = []) {
  return (input: Record<string, unknown>) =>
    Effect.gen(function* () {
      for (const [flag, message] of needs) {
        if (absent(input[flag])) return yield* Effect.fail(new Error(message))
      }
      yield* run(words(command, input, list))
    })
}

/** `merge action <name> -- <arguments>`: the arguments come after `--`, as for a command after `mcp add --`. */
export function action(argv: readonly string[]) {
  return (input: Record<string, unknown>) => {
    const dash = argv.indexOf("--")
    const values: Record<string, unknown> = { project: given(input.project), "tia-version": given(input.version), wait: given(input.wait) }
    return run([
      "merge",
      "action",
      String(input.name),
      ...options(values, ["project", "tia-version", "wait"]),
      ...(dash === -1 ? [] : argv.slice(dash + 1)),
    ])
  }
}
