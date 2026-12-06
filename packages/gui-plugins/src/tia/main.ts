import { execFile } from "node:child_process"
import path from "node:path"
import type { Plugin } from "@opencode/plugin/gui/main"
import { Tia } from "./contract"

/** What one command of the worker came out with. */
type Ran = { code: number; text: string }

/** Approve waits for the person at the UAC question and for every installed TIA Portal version. */
const APPROVE_TIMEOUT_MS = 600_000

const setup: Plugin.MainSetup = (ctx) => {
  const cli = ctx.cli
  const log = ctx.log
  // The commands run the same worker as the server of the app: the one the packaged app bundles, which the command
  // line program does not find next to its staged copy. A source checkout is given a folder that leads nowhere,
  // and the program looks on and finds its own build.
  // SAFETY: Electron's main process has `resourcesPath`; this package only does not load Electron's typings.
  const resources = (process as NodeJS.Process & { resourcesPath?: string }).resourcesPath
  const env: NodeJS.ProcessEnv = { ...process.env, SUPERTIA_WORKER_FOLDER: path.join(resources ?? "", "worker") }

  // One command at a time is plenty: a person clicks Approve or Doctor, never both in the same instant.
  let queue: Promise<unknown> = Promise.resolve()

  const run = (args: string[], timeout: number) => {
    const started = queue.then(
      () =>
        new Promise<Ran>((resolve) => {
          if (ctx.signal.aborted) return resolve({ code: 1, text: "Super Tia is closing." })
          execFile(
            cli.command[0] ?? "supertia",
            [...cli.command.slice(1), "tia", ...args],
            { signal: ctx.signal, env, windowsHide: true, timeout, maxBuffer: 16 * 1024 * 1024, encoding: "utf8" },
            (error, stdout, stderr) => {
              // A timeout, the person's "No" at the UAC question and a failed check all end as text with their code.
              const text = `${stdout ?? ""}${stderr ?? ""}`.trim()

              if (error && error.killed && !text) return resolve({ code: 1, text: "The command did not end in time." })

              // The exit code when the command gave a number; 1 when it could not run or was ended (its code is then a
              // name such as ENOENT, or nothing).
              const code = error === null ? 0 : Number(error.code) || 1

              if (error) log.write("info", "tia command ended", { args, code: error.code, text })
              resolve({ code, text })
            },
          )
        }),
    )

    queue = started.catch(() => undefined)

    return started
  }

  ctx.provide(Tia, {
    approve: (input) => run(["approve", ...(input.dryRun ? ["--dry-run"] : [])], APPROVE_TIMEOUT_MS),
    doctor: () => run(["doctor"], 120_000),
  })
}

export default setup
