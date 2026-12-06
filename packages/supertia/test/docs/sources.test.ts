import { describe, expect, test } from "bun:test"
import { collectFiles, rememberSources } from "../../src/docs/sources.js"

const tree: Record<string, string[]> = {
  "D:/Docs": ["D:/Docs/manual.pdf", "D:/Docs/notes.txt", "D:/Docs/pictures", "D:/Docs/siemens", "D:/Docs/README"],
  "D:/Docs/pictures": ["D:/Docs/pictures/fig1.png", "D:/Docs/pictures/diagram.pdf"],
  "D:/Docs/siemens": ["D:/Docs/siemens/scl.html", "D:/Docs/siemens/stl.htm", "D:/Docs/siemens/deep"],
  "D:/Docs/siemens/deep": ["D:/Docs/siemens/deep/guide.rst", "D:/Docs/siemens/deep/setup.exe"],
  "D:/One file": ["D:/One file/book.MD"],
}

const list = async (folder: string) => tree[folder] ?? (folder === "D:/locked" ? Promise.reject(new Error("EACCES")) : [])

describe("documentation sources", () => {
  test("folders are read recursively and only the files the index takes come out, in name order", async () => {
    expect(await collectFiles(["D:/Docs"], list)).toEqual([
      "D:/Docs/manual.pdf",
      "D:/Docs/notes.txt",
      "D:/Docs/pictures/diagram.pdf",
      "D:/Docs/siemens/deep/guide.rst",
      "D:/Docs/siemens/scl.html",
      "D:/Docs/siemens/stl.htm",
    ])
  })

  test("a file is taken as it is, and a file the index does not take gives nothing", async () => {
    expect(await collectFiles(["D:/Docs/notes.txt", "D:/Docs/pictures/fig1.png"], list)).toEqual(["D:/Docs/notes.txt"])
    // An extension that is not one of the index is still a file, not a folder to read.
    expect(await collectFiles(["D:/Docs/siemens/deep/setup.exe"], list)).toEqual([])
    expect(await collectFiles(["D:/One file/book.MD"], list)).toEqual(["D:/One file/book.MD"])
  })

  test("what cannot be read, is empty or doubled adds nothing and breaks nothing", async () => {
    expect(await collectFiles(["D:/locked", "D:/missing", "", "   "], list)).toEqual([])
    expect(await collectFiles(["D:/Docs/notes.txt", "D:/Docs/notes.txt", " D:/Docs/manual.pdf "], list)).toEqual(["D:/Docs/manual.pdf", "D:/Docs/notes.txt"])
  })

  test("without recursion only the files straight in the folder are taken", async () => {
    expect(await collectFiles(["D:/Docs"], list, { recursive: false })).toEqual(["D:/Docs/manual.pdf", "D:/Docs/notes.txt"])
  })

  test("the sources of the next indexing keep the folders and the files that gave something", () => {
    const files = ["D:/Docs/manual.pdf", "D:/Docs/notes.txt"]
    expect(rememberSources(["D:/Docs", "D:/Docs/manual.pdf", "D:/Docs/none.pdf", " "], files)).toEqual(["D:/Docs", "D:/Docs/manual.pdf"])
  })
})
