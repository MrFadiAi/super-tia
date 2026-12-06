#!/usr/bin/env bun
// Renames OpenCode to Super Tia inside the text a user or a model reads: string literals, the
// literal parts of template literals and JSX text. Identifiers, imports, comments and configuration
// keys are not touched; the TypeScript parser finds the text, so nothing else changes.
//
//   bun run packages/script/brand-strings.ts                     # report what would change
//   bun run packages/script/brand-strings.ts --write             # change the files
//   bun run packages/script/brand-strings.ts --tests --write      # the same for test expectations
//
// Paths to skip are listed in `SKIP`. A string that names OpenCode's hosted service keeps its name:
// "OpenCode Console", "OpenCode Go", "OpenCode Zen", "OpenCode Free" and "OpenCode Web Search" are
// that service's own names, and Super Tia does not offer them.
import { readdirSync, readFileSync, statSync, writeFileSync } from "node:fs"
import path from "node:path"
import ts from "typescript"

const repository = path.resolve(import.meta.dirname, "../..")
const write = process.argv.includes("--write")
const tests = process.argv.includes("--tests")

const SKIP = [
  // Component playground pages and fixtures: development screens with sample content.
  /\.lab\.tsx?$/,
  /(^|\/)lab\//,
  /(^|\/)fixtures?\//,
  /\.fixture\.tsx?$/,
  // The hosted OpenCode service: its provider, its models, its pages and its addresses.
  /packages\/core\/src\/plugin\/provider\/opencode(-artifacts|-watches)?\.ts$/,
  /packages\/core\/src\/plugin\/provider\/chatgpt\.ts$/,
  /packages\/core\/src\/plugin\/provider\/attribution\.ts$/,
  /packages\/core\/src\/plugin\/provider\/openrouter\.ts$/,
  /packages\/core\/src\/plugin\/provider\/claude-agent\/tools\/names\.ts$/,
  /packages\/core\/src\/mcp\/oauth\.ts$/,
  /packages\/core\/src\/model-resolver\.ts$/,
  /packages\/core\/src\/usage-limits\.ts$/,
  /packages\/core\/src\/session\/to-session-error\.ts$/,
  /packages\/app\/src\/composer\/model-label\.ts$/,
  /packages\/app\/src\/providers\/catalog\/console\.ts$/,
  /packages\/tui\/src\/util\/tool-display\.ts$/,
  /packages\/tui\/src\/feature-plugins\/sidebar\/footer\.tsx$/,
  // Protocol identifiers that must stay what they are.
  /packages\/core\/src\/push\/crypto\.ts$/,
  /packages\/core\/src\/mcp\/client\.ts$/,
  /packages\/core\/src\/plugin\/skill\.ts/,
  /packages\/sdk\//,
  // The client's error text names its own API, and this header is a wire identifier.
  /packages\/client\/src\/effect\/client\.ts$/,
  /packages\/client\/src\/promise\/media\.ts$/,
  // Reads a project's `.supertia` folder first and keeps `.opencode` as the fallback it lists on purpose.
  /packages\/tui\/src\/util\/config-directories\.ts$/,
  // The realm of the embedded browser proxy is a protocol value set by packages/plugin-browser.
  /packages\/gui-plugins\/src\/browser\/network\.ts$/,
  // Names that stay readable on purpose: the OpenCode configuration files and folders.
  /packages\/core\/src\/config\/discovery\.ts$/,
  /packages\/cli\/src\/commands\/handlers\/mcp\/add\.ts$/,
  // The theme file of the terminal UI is loaded by its name.
  /packages\/tui\/src\/theme\/index\.ts$/,
  // Changed by hand: task P1.5 to P1.9 of docs/supertia/PLAN.md.
  /packages\/core\/src\/oauth\/page\.ts$/,
  /packages\/core\/src\/tool\/plugin\/webfetch\.ts$/,
  /packages\/desktop\/src\/main\/service\/desktop-cli\.ts$/,
  /packages\/gui-plugins\/src\/(ssh|wsl)\/remote-cli\.ts$/,
  /packages\/app\/src\/settings\/about\/about\.tsx$/,
  // OpenCode's own distribution (updater, installer): handled with task P1.9.
  /packages\/cli\/src\/services\/updater\.ts$/,
  /packages\/cli\/src\/commands\/handlers\/upgrade\.ts$/,
]

const PACKAGES = ["app", "ui", "session-ui", "gui-plugins", "desktop", "tui", "cli", "core", "server", "client", "util"]
const ROOTS = tests ? PACKAGES.map((name) => `packages/${name}`) : PACKAGES.map((name) => `packages/${name}/src`)
const TEST_FILE = /\.test\.|\.spec\.|\/(test|tests|e2e|component-tests|test-browser|__test__)\//

const DOCS = "https://github.com/MrFadiAi/supertia/tree/main/docs/supertia"
const REPO = "https://github.com/MrFadiAi/supertia"
const SERVICE = /OpenCode (Console|Go|Zen|Free|Web Search)\b/
const SUBCOMMANDS =
  "pair|serve|run|mcp|auth|login|logout|debug|session|service|api|acp|plugin|plugins|models|stats|reload|machine|uninstall|upgrade|update|mini"
/** Translation keys whose text is about the hosted service, or a statement that must stay true. */
const SERVICE_KEY = /^provider\.connect\.(opencode|console)\.|free|settings\.about\.trademark$/

/** The new text of one string, or the same text when nothing in it changes. */
export function rebrand(text: string): string {
  if (SERVICE.test(text)) return text
  return text
    .replace(/https:\/\/opencode\.ai\/docs[^\s"'`)<>]*/g, DOCS)
    .replace(/https:\/\/opencode\.ai\/?(?=[\s"'`)<>]|$)/g, REPO)
    .replace(/\ban OpenCode\b/g, "a Super Tia")
    .replace(/opencode\.jsonc\b/g, "supertia.jsonc")
    .replace(/opencode\.json\b/g, "supertia.json")
    .replace(/(?<![\w.])\.opencode(?=[/\\`'".,:;)\s]|$)/g, ".supertia")
    .replace(new RegExp(`(?<![\\w./@-])opencode(?=\\s+(${SUBCOMMANDS})\\b)`, "g"), "supertia")
    .replace(/(?<![\w./@-])opencode(?=\s+-{1,2}[a-z])/g, "supertia")
    .replace(/\b(run|Run|restart|Restart|start|Start|close|Close)\s+opencode\b/g, "$1 supertia")
    .replace(/`opencode`/g, "`supertia`")
    .replace(/OpenCode/g, "Super Tia")
}

function files(directory: string): string[] {
  return readdirSync(directory).flatMap((name) => {
    const target = path.join(directory, name)
    if (statSync(target).isDirectory()) return name === "node_modules" ? [] : files(target)
    if (!/\.tsx?$/.test(name) || /\.typecheck\./.test(name)) return []
    const test = TEST_FILE.test(target.replaceAll("\\", "/"))
    // Sources without their tests, or tests without the sources.
    return test === tests ? [target] : []
  })
}

/** The key of a translation entry when `node` is the value of `"key": "text"`. */
function keyOf(node: ts.Node, file: ts.SourceFile) {
  const parent = node.parent
  if (!parent || !ts.isPropertyAssignment(parent) || parent.initializer !== node) return undefined
  return parent.name.getText(file).replace(/^["']|["']$/g, "")
}

/** The edits (start, end, text) of the text nodes of `source` that change. */
export function edits(source: string, fileName: string) {
  const file = ts.createSourceFile(
    fileName,
    source,
    ts.ScriptTarget.Latest,
    true,
    fileName.endsWith(".tsx") ? ts.ScriptKind.TSX : ts.ScriptKind.TS,
  )
  const result: { start: number; end: number; text: string; before: string }[] = []
  const visit = (node: ts.Node) => {
    const kind = ts.isStringLiteral(node)
      ? "string"
      : ts.isNoSubstitutionTemplateLiteral(node)
        ? "template"
        : ts.isTemplateHead(node) || ts.isTemplateMiddle(node) || ts.isTemplateTail(node)
          ? "part"
          : ts.isJsxText(node)
            ? "jsx"
            : undefined
    if (kind) {
      // The raw text between the delimiters: quotes, or `${` and `}` of a template part.
      const raw = source.slice(node.getStart(file), node.getEnd())
      const inner =
        kind === "string" || kind === "template"
          ? raw.slice(1, -1)
          : kind === "part"
            ? ts.isTemplateTail(node)
              ? raw.slice(1, -1)
              : raw.slice(1, -2)
            : raw
      const key = keyOf(node, file)
      const next =
        key === "settings.about.description"
          ? "Super Tia, the coding agent for Siemens TIA Portal, built on OpenCode"
          : key && SERVICE_KEY.test(key)
            ? inner
            : rebrand(inner)
      if (next !== inner) {
        const offset = node.getStart(file) + raw.indexOf(inner)
        result.push({ start: offset, end: offset + inner.length, text: next, before: inner })
      }
    }
    ts.forEachChild(node, visit)
  }
  visit(file)
  return result
}

let changedFiles = 0
let changedStrings = 0
for (const root of ROOTS) {
  for (const file of files(path.join(repository, root))) {
    const relative = path.relative(repository, file).replaceAll("\\", "/")
    if (SKIP.some((pattern) => pattern.test(relative))) continue
    const source = readFileSync(file, "utf8")
    const list = edits(source, file)
    if (list.length === 0) continue
    changedFiles++
    changedStrings += list.length
    if (!write) {
      console.log(`${relative} (${list.length})`)
      for (const edit of list.slice(0, 4)) console.log(`   - ${show(edit.before)}\n   + ${show(edit.text)}`)
      continue
    }
    let output = source
    // From the end, so that earlier offsets stay valid.
    for (const edit of list.toReversed()) output = output.slice(0, edit.start) + edit.text + output.slice(edit.end)
    writeFileSync(file, output)
  }
}
console.log(`${write ? "changed" : "would change"} ${changedStrings} strings in ${changedFiles} files`)

function show(text: string) {
  return JSON.stringify(text.replaceAll(/\s+/g, " ").trim().slice(0, 130))
}
