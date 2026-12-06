// Test support: finds user-visible text in TypeScript and TSX sources. It is imported by tests only.
import { readdirSync, readFileSync, statSync } from "node:fs"
import path from "node:path"
import ts from "typescript"

export type Scan = {
  /** The folder to search, recursively. */
  readonly root: string
  /** The text to look for, as written. */
  readonly needle: string
  /** Files that may name it on purpose, relative to `root` with forward slashes. */
  readonly allowed?: readonly string[]
}

/**
 * The text of the string literals, the literal parts of template literals and the JSX text of
 * `source`, without parts that are empty or only spaces. Comments, regular expressions, names and
 * everything else are left out. The TypeScript
 * parser is used, so nested templates and quotes inside expressions are read correctly.
 */
export function strings(source: string, fileName = "file.tsx"): string[] {
  const file = ts.createSourceFile(
    fileName,
    source,
    ts.ScriptTarget.Latest,
    true,
    fileName.endsWith(".tsx") ? ts.ScriptKind.TSX : ts.ScriptKind.TS,
  )
  const result: string[] = []
  const visit = (node: ts.Node) => {
    let text: string | undefined
    // A template's empty parts (before its first `${`, between two, after its last) carry no text.
    if (ts.isStringLiteral(node) || ts.isNoSubstitutionTemplateLiteral(node)) text = node.text
    else if (ts.isTemplateHead(node) || ts.isTemplateMiddle(node) || ts.isTemplateTail(node)) text = node.text
    else if (ts.isJsxText(node)) text = node.text
    if (text?.trim()) result.push(text)
    ts.forEachChild(node, visit)
  }
  visit(file)
  return result
}

function files(directory: string): string[] {
  return readdirSync(directory).flatMap((name) => {
    const target = path.join(directory, name)
    if (statSync(target).isDirectory()) return name === "node_modules" ? [] : files(target)
    return /\.tsx?$/.test(name) && !/\.test\.|\.typecheck\./.test(name) ? [target] : []
  })
}

/** The files of `scan.root` (relative, forward slashes) whose strings or JSX text contain `scan.needle`. */
export function offending(scan: Scan): string[] {
  const allowed = new Set(scan.allowed ?? [])
  return files(scan.root)
    .map((file) => path.relative(scan.root, file).replaceAll("\\", "/"))
    .filter((file) => !allowed.has(file))
    .filter((file) =>
      strings(readFileSync(path.join(scan.root, file), "utf8"), file).some((text) => text.includes(scan.needle)),
    )
    .sort()
}
