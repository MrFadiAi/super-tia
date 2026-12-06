// Attaches to the running packaged Super Tia app over its debugging port and runs one step file with its page.
//   bun script/supertia/attach.mjs <step file.mjs>
// The step file default-exports `async (page) => { ... }`; whatever it returns is printed as JSON.
import { createRequire } from "node:module"
import path from "node:path"

// Playwright is installed with the app package; this script lives outside of it.
const { chromium } = createRequire(path.resolve(import.meta.dirname, "..", "..", "packages", "app", "package.json"))("@playwright/test")

const file = process.argv[2]
if (!file) {
  console.log("usage: bun script/supertia/attach.mjs <step file.mjs>")
  process.exit(2)
}
// `noDefaults`: Playwright must not emulate a light color scheme on the user's live window.
const browser = await chromium.connectOverCDP("http://127.0.0.1:9333", { noDefaults: true })
const pages = browser.contexts().flatMap((context) => context.pages())
const page = pages.find((candidate) => !candidate.url().startsWith("devtools:")) ?? pages[0]
if (!page) {
  console.log("pages:", pages.map((candidate) => candidate.url()))
  process.exit(1)
}
const run = (await import(path.resolve(file))).default
try {
  const result = await run(page)
  if (result !== undefined) console.log(JSON.stringify(result, null, 1))
} finally {
  await browser.close().catch(() => {})
}
