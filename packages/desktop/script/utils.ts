import { chmod, copyFile, cp, rm, stat } from "node:fs/promises"
import { dirname, join } from "node:path"
import { Option, Schema } from "effect"
import { Brand } from "@opencode/brand/brand"

const Manifest = Schema.fromJsonString(Schema.Struct({ version: Schema.NonEmptyString }))

export type Channel = "dev" | "beta" | "prod"

export function resolveChannel(): Channel {
  const raw = process.env.OPENCODE_CHANNEL

  if (raw === "dev" || raw === "beta" || raw === "prod") return raw

  if (raw === "latest") return "prod"

  return "dev"
}

export const CLI_BINARIES: Array<{ target: string; package: string; os: string; cpu: string }> = [
  {
    target: "darwin-arm64",
    package: "@opencode/cli-darwin-arm64",
    os: "darwin",
    cpu: "arm64",
  },
  {
    target: "darwin-x64",
    package: "@opencode/cli-darwin-x64-baseline",
    os: "darwin",
    cpu: "x64",
  },
  {
    target: "windows-arm64",
    package: "@opencode/cli-windows-arm64",
    os: "win32",
    cpu: "arm64",
  },
  {
    target: "windows-x64",
    package: "@opencode/cli-windows-x64-baseline",
    os: "win32",
    cpu: "x64",
  },
  {
    target: "linux-x64",
    package: "@opencode/cli-linux-x64-baseline",
    os: "linux",
    cpu: "x64",
  },
  {
    target: "linux-arm64",
    package: "@opencode/cli-linux-arm64",
    os: "linux",
    cpu: "arm64",
  },
]

function nativeTarget() {
  const { platform, arch } = process

  if (platform === "darwin") return arch === "arm64" ? "darwin-arm64" : "darwin-x64"

  if (platform === "win32") return arch === "arm64" ? "windows-arm64" : "windows-x64"

  if (platform === "linux") return arch === "arm64" ? "linux-arm64" : "linux-x64"
  throw new Error(`Unsupported platform: ${platform}/${arch}`)
}

export function getCurrentCli(target = process.env.OPENCODE_TARGET ?? nativeTarget()) {
  const binaryConfig = CLI_BINARIES.find((item) => item.target === target)

  if (!binaryConfig) throw new Error(`CLI configuration not available for target '${target}'`)

  return binaryConfig
}

export function nodePtyPackage(target?: string) {
  const cli = getCurrentCli(target)

  return `@lydell/node-pty-${cli.os}-${cli.cpu}`
}

// Super Tia bundles only its own build of the CLI. The published OpenCode packages are another product,
// so there is nothing to download: build the CLI first (`bun run build` in packages/cli).
export async function downloadCliToResources(): Promise<never> {
  throw new Error("Super Tia bundles its own CLI. Build it first: bun run build in packages/cli.")
}

export async function copyBuiltCliToResources(root: string, dest = windowsify("resources/supertia-cli")) {
  const cli = getCurrentCli()
  const directory = cli.package.replace("@opencode/", "")
  await copyCliToResources(join(root, directory), dest)
}

// The package directory is an npm package: its package.json version is the string the executable
// prints for --version. Writing it next to the executable spares the desktop a ~400 ms spawn of the
// 200 MB binary on first launch.
async function copyCliToResources(pkg: string, dest: string) {
  const cli = getCurrentCli()
  await copyFile(join(pkg, "bin", cli.os === "win32" ? `${Brand.cli}.exe` : Brand.cli), dest)
  await prepareCli(dest)

  const manifest = Option.getOrUndefined(
    Schema.decodeUnknownOption(Manifest)(await Bun.file(join(pkg, "package.json")).text()),
  )

  if (!manifest) throw new Error(`Bundled CLI package has no version: ${pkg}`)
  await Bun.write(versionFile(dest), manifest.version)
}

export function versionFile(cli: string) {
  return join(dirname(cli), "supertia-cli.version")
}

/** The program of the worker host. */
export const SERVER = "SuperTia.McpServer.exe"

/**
 * The worker of TIA Portal as it was built for the installer: `worker/publish/win-<cpu>` of the repository when it
 * was published (worker\scripts\publish.ps1: a host with the .NET runtime inside, so the computer of the user
 * needs none), else the ordinary build `worker/bin/Release`.
 */
export async function builtWorker(root: string, cpu: "x64" | "arm64" = "x64") {
  const published = join(root, "worker", "publish", cpu === "arm64" ? "win-arm64" : "win-x64")

  return (await fileExists(join(published, SERVER))) ? published : join(root, "worker", "bin", "Release")
}

/** Whether a file is there. This module also runs under Node (it builds the Electron configuration), where
 * `fs/promises` has no `exists`. */
export function fileExists(file: string) {
  return stat(file).then(
    (info) => info.isFile(),
    () => false,
  )
}

/** What never ships of the worker folder: TIA Portal's own DLLs come from the installed TIA Portal, and nobody debugs the shipped worker. */
export function isShippedWorkerFile(file: string) {
  return !/Siemens\.Engineering/i.test(file) && !/\.pdb$/i.test(file)
}

/**
 * Puts Super Tia's TIA Portal worker next to the bundled CLI: resources/worker, where the packaged app finds it
 * (electron-builder copies it into the app's resources) and the CLI looks for it, beside its program. The worker
 * must be built first.
 */
export async function copyWorkerToResources(root: string, dest = "resources/worker", cpu: "x64" | "arm64" = "x64") {
  const source = await builtWorker(root, cpu)

  const required = [
    SERVER,
    "SuperTia.Worker.exe",
    join("v16", "SuperTia.Openness.dll"),
    join("v18", "SuperTia.Openness.dll"),
    join("v21", "SuperTia.Openness.dll"),
  ]

  for (const file of required) {
    if (!(await fileExists(join(source, file)))) throw new Error(`The TIA Portal worker was not built: ${join(source, file)} is missing (dotnet build worker/SuperTia.Worker.sln -c Release)`)
  }

  await rm(dest, { recursive: true, force: true })
  await cp(source, dest, { recursive: true, filter: isShippedWorkerFile })
}

async function prepareCli(dest: string) {
  const { $ } = await import("bun")

  if (process.platform !== "win32") await chmod(dest, 0o755)

  if (process.platform === "darwin") await $`codesign --force --sign - ${dest}`
}

export function windowsify(path: string) {
  if (path.endsWith(".exe")) return path

  return `${path}${process.platform === "win32" ? ".exe" : ""}`
}
