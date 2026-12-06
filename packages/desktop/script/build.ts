#!/usr/bin/env bun
import { $ } from "bun"
import { exists, rm } from "node:fs/promises"
import path from "node:path"
import { copyBuiltCliToResources, copyWorkerToResources, getCurrentCli, resolveChannel } from "./utils"
import { verifyBundles } from "./verify-bundles"

// Prepares resources/ (icons, metainfo, the bundled CLI) for OPENCODE_CHANNEL and builds the app into out/.
// The CLI is Super Tia's own build and comes from ../cli/dist; nothing is downloaded.
const dir = path.resolve(import.meta.dir, "..")

const cli = path.resolve(dir, "../cli/dist")

const channel = resolveChannel()

process.chdir(dir)

await $`bun ./script/copy-icons.ts ${channel}`

await $`bun ./script/copy-metainfo.ts ${channel}`

const built = await exists(path.join(cli, getCurrentCli().package.replace("@opencode/", "")))

if (!built) throw new Error(`The desktop bundles the CLI from ${cli}; build it first (bun run build in packages/cli)`)

await copyBuiltCliToResources(cli)

// Super Tia's TIA Portal worker travels with the app for Windows, next to the bundled CLI. TIA Portal runs on
// Windows only, so a build for another system ships no worker.
if (getCurrentCli().os === "win32") await copyWorkerToResources(path.resolve(dir, "../.."), "resources/worker", getCurrentCli().cpu)
else await rm("resources/worker", { recursive: true, force: true })

await $`bunx electron-vite build`

await verifyBundles(path.join(dir, "out"))
