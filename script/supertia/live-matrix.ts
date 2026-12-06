// Live reads on the projects that are open in TIA Portal, one version after the other, through the worker's MCP
// server over stdio. Reads only: nothing is compiled, written, copied or downloaded (the last call is the readiness
// check of a download, with confirm false). Prints one line per call with how long it took and the shape of the answer.
//   SUPERTIA_WORKER=<host exe> bun script/supertia/live-matrix.ts [16,18,21]
// The worker must be approved (see docs/supertia/TIA-TRUST.md): a version that is not answers at once with that.
import { spawn } from "node:child_process"
import path from "node:path"

type Message = { id?: number; result?: { content?: { type: string; text?: string }[] }; error?: { message?: string } }
type Entry = { version?: number; deviceCount?: number; plcNames?: string[]; error?: string; needsApproval?: boolean }

const [list = "16,18,21"] = process.argv.slice(2)
const server = process.env.SUPERTIA_WORKER ?? path.join(import.meta.dirname, "..", "..", "worker", "bin", "Release", "SuperTia.McpServer.exe")
const CALL_SECONDS = 240

/** The shape of an answer: arrays by their length, objects by their keys, values as they are (short). */
function shape(value: unknown, depth = 0): string {
  if (Array.isArray(value)) return value.length === 0 ? "[]" : `[${value.length}] of ${shape(value[0], depth + 1)}`
  if (value instanceof Object) {
    const entries = Object.entries(value).map(([key, part]) => `${key}: ${depth > 1 ? "…" : shape(part, depth + 1)}`)
    return `{ ${entries.slice(0, 14).join(", ")}${entries.length > 14 ? ", …" : ""} }`
  }
  const text = JSON.stringify(value) ?? "null"
  return text.length > 70 ? `${text.slice(0, 70)}…` : text
}

function summary(tool: string, text: string): string {
  if (text.startsWith("Error:")) return "ERROR " + text.slice(7, 400)
  if (tool === "scan_open_projects") {
    return (JSON.parse(text) as { projects: Entry[] }).projects
      .map((project) => `V${project.version}: ${project.deviceCount ?? 0} devices, ${project.plcNames?.length ?? 0} PLCs${project.needsApproval ? ", NEEDS APPROVAL" : ""}${project.error ? ", ERROR " + project.error.slice(0, 200) : ""}`)
      .join("; ")
  }
  try {
    return shape(JSON.parse(text))
  } catch {
    return JSON.stringify(text.slice(0, 300))
  }
}

async function run(version: number): Promise<void> {
  const child = spawn(server, [], { stdio: ["pipe", "pipe", "pipe"] })
  const errors: string[] = []
  child.stderr.on("data", (chunk) => errors.push(String(chunk)))
  let buffer = ""
  let next = 1
  const waiting = new Map<number, (message: Message) => void>()
  child.stdout.on("data", (chunk) => {
    buffer += String(chunk)
    let index: number
    while ((index = buffer.indexOf("\n")) >= 0) {
      const line = buffer.slice(0, index)
      buffer = buffer.slice(index + 1)
      if (!line.trim()) continue
      const message = JSON.parse(line) as Message
      if (message.id !== undefined) waiting.get(message.id)?.(message)
    }
  })
  const request = (method: string, params: unknown) =>
    new Promise<Message>((resolve, reject) => {
      const id = next++
      const timer = setTimeout(() => reject(new Error(`no answer in ${CALL_SECONDS} s`)), CALL_SECONDS * 1000)
      waiting.set(id, (message) => {
        clearTimeout(timer)
        resolve(message)
      })
      child.stdin.write(JSON.stringify({ jsonrpc: "2.0", id, method, params }) + "\n")
    })
  const call = async (tool: string, args: Record<string, unknown> = {}): Promise<string> => {
    const started = Date.now()
    const message = await request("tools/call", { name: tool, arguments: { tiaVersion: version, ...args } })
    const seconds = ((Date.now() - started) / 1000).toFixed(1).padStart(6)
    if (message.error) {
      console.log(`V${version} ${seconds} s  ERROR   ${tool}: ${JSON.stringify(message.error).slice(0, 300)}`)
      return ""
    }
    const text = message.result?.content?.flatMap((part) => (part.type === "text" ? [part.text] : [])).join("\n") ?? ""
    const failed = text.startsWith("Error:") || text.includes('"error":"Error') || text.includes("NEEDS APPROVAL")
    console.log(`V${version} ${seconds} s  ${failed ? "FAIL   " : "ok     "}  ${tool}${Object.keys(args).length > 0 ? " " + JSON.stringify(args) : ""}: ${summary(tool, text).slice(0, 460)}`)
    return failed ? "" : text
  }

  console.log(`=== TIA Portal V${version}`)
  try {
    await request("initialize", { protocolVersion: "2024-11-05", capabilities: {}, clientInfo: { name: "supertia-live-matrix", version: "1.0" } })
    child.stdin.write(JSON.stringify({ jsonrpc: "2.0", method: "notifications/initialized" }) + "\n")

    const scan = await call("scan_open_projects", {})
    const project = scan ? (JSON.parse(scan) as { projects: Entry[] }).projects.find((entry) => entry.version === version) : undefined
    const plcName = project?.plcNames?.[0]
    await call("get_project_status", {})
    await call("list_plcs", {})
    if (plcName === undefined) console.log(`V${version}          no PLC in the answer of the scan: the calls that need one are skipped`)
    else {
      await call("list_blocks", { plcName })
      await call("list_tag_tables", { plcName })
      await call("list_plc_types", { plcName })
    }
    await call("read_hardware_config", {})
    await call("browse_project_tree", { maxNodes: 80 })
    await call("browse_hmi_screens", {})
    await call("list_connections", {})
    await call("download_plcs", { confirm: false })
  } catch (error) {
    console.log(`V${version}          STOPPED: ${error instanceof Error ? error.message : String(error)}`)
    console.log(errors.join("").slice(-1200))
  } finally {
    child.kill()
  }
}

for (const version of list.split(",").map(Number)) {
  await run(version)
}
process.exit(0)
