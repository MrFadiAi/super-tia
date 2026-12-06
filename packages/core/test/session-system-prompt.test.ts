import { expect, test } from "bun:test"
import path from "node:path"
import { SessionSystemPrompt } from "@opencode/core/session/system-prompt"

test("renders the default system prompt instructions", () => {
  const prompt = SessionSystemPrompt.make(["edit", "read", "shell"])
  expect(prompt).not.toContain("${OPENCODE_TOOL_GUIDANCE}")
  expect(prompt).toContain("Use the edit tool for targeted changes to existing text files")
})

const identity = "You are Super Tia, a PLC engineering agent for Siemens TIA Portal"

test("the base prompt introduces the agent as a PLC engineering agent", () => {
  const prompt = SessionSystemPrompt.make(["edit", "read", "shell"])
  expect(prompt).toContain(identity)
  expect(prompt).not.toContain("coding agent with built-in tools")
  expect(prompt).not.toContain("You are opencode")
})

// The files that only append behaviour rules to the base prompt (no identity line of their own).
function notices(file: string) {
  return file === "anthropic.txt" || file === "meta.txt"
}

test("every per-model prompt introduces the agent as a PLC engineering agent", async () => {
  const directory = path.join(import.meta.dirname, "../src/plugin/system-prompt")
  for (const file of await Array.fromAsync(new Bun.Glob("*.txt").scan({ cwd: directory }))) {
    const text = await Bun.file(path.join(directory, file)).text()
    // A prompt either starts with the shared identity line or only adds to the base prompt.
    if (notices(file) || !text.startsWith("You are")) continue
    expect(text).toContain(identity)
    expect(text).not.toContain("You are opencode")
  }
})
