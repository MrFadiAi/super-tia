import { describe, expect, test } from "bun:test"
import path from "node:path"

describe("Super Tia command line", () => {
  test("the help names the command supertia and the product Super Tia", async () => {
    const root = await cli(["--help"])
    expect(root.exitCode).toBe(0)
    expect(root.stdout).toContain("supertia <subcommand> [flags] [<directory>]")
    expect(root.stdout).toContain("Super Tia command line interface")
    expect(root.stdout).not.toContain("OpenCode")
  })

  test("a subcommand's help names the command supertia", async () => {
    const result = await cli(["mcp", "--help"])
    expect(result.exitCode).toBe(0)
    expect(result.stdout).toContain("supertia mcp <subcommand> [flags]")
  })
})

async function cli(args: string[], env?: Record<string, string>) {
  const child = Bun.spawn([process.execPath, "run", path.join(import.meta.dir, "../src/index.ts"), ...args], {
    cwd: path.join(import.meta.dir, ".."),
    env: { ...process.env, ...env },
    stdout: "pipe",
    stderr: "pipe",
  })
  const [stdout, stderr, exitCode] = await Promise.all([
    new Response(child.stdout).text(),
    new Response(child.stderr).text(),
    child.exited,
  ])
  return { stdout, stderr, exitCode }
}
