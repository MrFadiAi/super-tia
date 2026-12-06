// Calls read-only tools of the worker's MCP server over stdio and prints what they answer and how long they took.
// Refuses a tool that writes. With `tree` as the first word the answer is printed as one line per node.
//   bun script/supertia/mcp-call.ts <tool> [json arguments] [timeout seconds] [tree]
import { spawn } from "node:child_process"
import path from "node:path"

const WRITES = /create|write|delete|set_|import|export_to|download|compile|merge_(copy|undo|action|hmi)|job_stop|save|apply|approve/i

const [tool, raw = "{}", seconds = "120", mode = ""] = process.argv.slice(2)
if (!tool) {
  console.log("usage: bun script/supertia/mcp-call.ts <tool> [json arguments] [timeout seconds] [tree]")
  process.exit(2)
}
if (WRITES.test(tool)) {
  console.log(`${tool} may write: this probe only reads.`)
  process.exit(2)
}

const server = process.env.SUPERTIA_WORKER ?? path.join(import.meta.dirname, "..", "..", "worker", "bin", "Release", "SuperTia.McpServer.exe")
const child = spawn(server, [], { stdio: ["pipe", "pipe", "pipe"] })
const send = (message: unknown) => child.stdin.write(JSON.stringify(message) + "\n")

let buffer = ""
let answered = false
const started = Date.now()
const log = (step: string) => console.log(`[${String(((Date.now() - started) / 1000).toFixed(1)).padStart(6)} s] ${step}`)

child.stdout.on("data", (chunk) => {
  buffer += String(chunk)
  let index: number
  while ((index = buffer.indexOf("\n")) >= 0) {
    const line = buffer.slice(0, index)
    buffer = buffer.slice(index + 1)
    if (!line.trim()) continue
    const message = JSON.parse(line) as { id?: number; result?: { content?: { type: string; text?: string }[] }; error?: unknown }
    if (message.id === 2) {
      answered = true
      log(`answer of ${tool}:`)
      const text = message.result?.content?.flatMap((part) => (part.type === "text" ? [part.text] : [])).join("\n") ?? JSON.stringify(message.error)
      if (mode === "tree") {
        const parsed = JSON.parse(text) as { nodes?: { name: string; nodeType: string; details?: Record<string, string> }[] }
        for (const node of parsed.nodes ?? []) console.log(`${node.nodeType.padEnd(22)} ${(node.details?.Path ?? "").padEnd(60)} ${node.name}`)
        console.log(`${parsed.nodes?.length ?? 0} nodes`)
      } else {
        console.log(text.length > 3000 ? `${text.slice(0, 3000)}\n… (${text.length} characters in all)` : text)
      }
      child.kill()
      process.exit(0)
    }
  }
})
const errors: string[] = []
child.stderr.on("data", (chunk) => errors.push(String(chunk)))
child.on("exit", (code) => {
  if (!answered) {
    log(`server ended before the answer, code ${code}`)
    console.log(errors.join("").slice(-3000))
    process.exit(1)
  }
})

send({ jsonrpc: "2.0", id: 1, method: "initialize", params: { protocolVersion: "2024-11-05", capabilities: {}, clientInfo: { name: "supertia-probe", version: "1.0" } } })
send({ jsonrpc: "2.0", method: "notifications/initialized" })
send({ jsonrpc: "2.0", id: 2, method: "tools/call", params: { name: tool, arguments: JSON.parse(raw) } })
log(`called ${tool} ${raw}`)
setTimeout(
  () => {
    log(`no answer in ${seconds} s`)
    console.log(errors.join("").slice(-3000))
    child.kill()
    process.exit(1)
  },
  Number(seconds) * 1000,
)
