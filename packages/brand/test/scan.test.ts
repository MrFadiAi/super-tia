import { describe, expect, test } from "bun:test"
import { strings } from "../test-support/scan.js"

describe("strings", () => {
  test("returns string literals, template parts and JSX text", () => {
    const source = [
      'const a = "Super Tia" + \'x\' + `y ${z} w`',
      'const f = () => <text title="attr">tell the user</text>',
    ].join("\n")
    expect(strings(source)).toEqual(["Super Tia", "x", "y ", " w", "attr", "tell the user"])
  })

  test("leaves out comments, regular expressions and names", () => {
    const source = [
      '// "OpenCode" is the old name',
      "/* `OpenCode` too */",
      'const re = /"OpenCode"/g',
      "const division = OpenCode / 2 / 3",
      'const type: OpenCodeEvent = events.find((event) => event.type === "x")',
    ].join("\n")
    expect(strings(source)).toEqual(["x"])
  })

  test("reads a template's expressions as code, so nested templates and quotes work", () => {
    const source = [
      'const a = `${b ? `${c} · ` : ""}${d}`',
      'const e = "after"',
      'const f = g',
      '  .filter((item) => item.path !== "/")',
      "const h = 'end'",
    ].join("\r\n")
    expect(strings(source)).toEqual([" · ", "after", "/", "end"])
  })

  test("a quote inside a regular expression does not open a string", () => {
    const source = "const a = text.replace(/'/g, \"\")\nconst b = 'ok'"
    expect(strings(source)).toEqual(["ok"])
  })

  test("a closing JSX tag is not read as a regular expression", () => {
    const source = 'const a = <text fg={theme.hue[200]}>▪</text>\nconst b = "ok"\nconst c = </* x */ text>y</text>'
    expect(strings(source)).toEqual(["▪", "ok", "y"])
  })
})
