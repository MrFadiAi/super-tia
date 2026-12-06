import { afterAll, beforeAll, describe, expect, test } from "bun:test"
import { mkdir, mkdtemp, rm, writeFile } from "node:fs/promises"
import { tmpdir } from "node:os"
import path from "node:path"
import { createDocsIndex, formatDocList, formatResults, type DocInfo, type IndexProgress, type SearchHit } from "../../src/docs/index.js"
import { fixedVectors, startFakeEndpoint, vectorAnswer, type FakeEndpoint } from "./fake-endpoint.js"
import { buildPdf } from "./pdf-fixture.js"

let root: string
let docs: string
let indexDir: string
const files: Record<string, string> = {}
const allFiles = () => Object.values(files)
const sources = ["PROFINET-device-name-guide.md", "cooking.txt", "notes.rst", "page.htm", "s7-1500_manual.pdf"]

async function write(name: string, content: string | Uint8Array): Promise<string> {
  const file = path.join(docs, name)
  await mkdir(path.dirname(file), { recursive: true })
  await writeFile(file, content)
  files[name] = file
  return file
}

const offline = () => createDocsIndex({ directory: indexDir, embedding: { type: "none" } })

beforeAll(async () => {
  root = await mkdtemp(path.join(tmpdir(), "supertia-docs-"))
  docs = path.join(root, "docs")
  indexDir = path.join(root, "index")
  await write("PROFINET-device-name-guide.md", "# PROFINET\n\nAssign the PROFINET device name before going online. The device name is shown in the device view.")
  await write("cooking.txt", "Cooking pasta takes ten minutes. Boil water, add salt and wait.")
  await write("s7-1500_manual.pdf", buildPdf([{ text: "The CPU cycles through the user program." }, { text: "   " }, { text: "Cycle time overview." }]))
  await write("page.htm", "<html><head><title>WinCC Guide</title></head><body><p>Screens and scripts.</p></body></html>")
  await write("notes.rst", "Notes about SCL blocks.")
  await write("image.png", "not a document")
})

afterAll(async () => {
  await rm(root, { recursive: true, force: true })
})

describe("createDocsIndex", () => {
  test("starts idle and empty", async () => {
    const index = offline()
    expect(index.progress()).toEqual({ active: false, phase: "done", total: 0, indexed: 0, skipped: 0, errors: 0, chunks: 0 })
    expect(await index.stats()).toEqual({ documents: 0, chunks: 0, dims: 512, model: "offline", stale: false })
    expect(await index.list()).toEqual([])
    expect(await index.search("profinet")).toEqual([])
  })

  test("indexes every supported type, ignores the rest, and reports progress", async () => {
    const seen: IndexProgress[] = []
    const index = offline()
    const stats = await index.index({ files: [...allFiles(), path.join(docs, "missing.txt")] }, { onProgress: (progress) => seen.push(progress) })
    // The unsupported file is not part of the run; the missing one is an error that does not stop it. The PDF has
    // two pages with text, so five documents hold six chunks.
    expect(stats).toEqual({ documents: 5, chunks: 6, dims: 512, model: "offline", stale: false })
    expect(index.progress()).toEqual({ active: false, phase: "done", total: 6, indexed: 5, skipped: 0, errors: 1, chunks: 6 })
    expect([...new Set(seen.map((progress) => progress.phase))]).toEqual(["loading", "reading", "embedding", "saving", "done"])
    expect(seen[0]).toEqual({ active: true, phase: "loading", total: 6, indexed: 0, skipped: 0, errors: 0, chunks: 0 })
    expect(seen.at(-1)).toMatchObject({ active: false, phase: "done" })
    // Every report changed something: no duplicate consecutive states.
    seen.slice(1).forEach((progress, i) => expect(progress).not.toEqual(seen[i]))
    expect(seen.some((progress) => progress.phase === "embedding" && progress.chunks === 6)).toBe(true)
    expect(seen.some((progress) => progress.phase === "saving" && progress.indexed === 5)).toBe(true)
  })

  test("writes a manifest, chunk texts and float32 rows in chunk order", async () => {
    const manifest = (await Bun.file(path.join(indexDir, "index.json")).json()) as {
      version: number
      embedding: unknown
      stale: boolean
      documents: { source: string; title: string; pages: number; chunks: number; hash: string; indexedAt: string }[]
    }
    expect(manifest.version).toBe(1)
    expect(manifest.embedding).toEqual({ model: "offline", dims: 512, endpoint: null })
    expect(manifest.stale).toBe(false)
    expect(manifest.documents.map((document) => [document.source, document.title, document.pages, document.chunks])).toEqual([
      ["PROFINET-device-name-guide.md", "Profinet Device Name Guide", 1, 1],
      ["cooking.txt", "Cooking", 1, 1],
      ["s7-1500_manual.pdf", "S7 1500 Manual", 3, 2],
      ["page.htm", "WinCC Guide", 1, 1],
      ["notes.rst", "Notes", 1, 1],
    ])
    expect(manifest.documents[0]?.hash).toMatch(/^[0-9a-f]{64}$/)
    expect(manifest.documents[0]?.indexedAt).toMatch(/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$/)
    const chunks = (await Bun.file(path.join(indexDir, "chunks.json")).json()) as { source: string; page: number; chunk: number; text: string }[]
    expect(chunks.map((chunk) => [chunk.source, chunk.page, chunk.chunk])).toEqual([
      ["PROFINET-device-name-guide.md", 1, 0],
      ["cooking.txt", 1, 0],
      ["s7-1500_manual.pdf", 1, 0],
      ["s7-1500_manual.pdf", 3, 1],
      ["page.htm", 1, 0],
      ["notes.rst", 1, 0],
    ])
    expect(chunks[2]?.text).toBe("The CPU cycles through the user program.")
    expect(chunks[3]?.text).toBe("Cycle time overview.")
    expect((await Bun.file(path.join(indexDir, "vectors.bin")).arrayBuffer()).byteLength).toBe(6 * 512 * 4)
    expect((await Array.fromAsync(new Bun.Glob("*").scan(indexDir))).sort()).toEqual(["chunks.json", "index.json", "vectors.bin"])
  })

  test("search ranks the chunk about PROFINET device name above the one about cooking", async () => {
    const hits = await offline().search("profinet device name")
    expect(hits).toHaveLength(5)
    expect(hits[0]).toMatchObject({ source: "PROFINET-device-name-guide.md", title: "Profinet Device Name Guide", page: 1, chunk: 0 })
    expect(hits[0]?.text).toContain("Assign the PROFINET device name")
    expect(hits[0]?.distance).toBeLessThan(hits.find((hit) => hit.source === "cooking.txt")!.distance)
    expect(hits.map((hit) => hit.distance)).toEqual(hits.map((hit) => hit.distance).sort((a, b) => a - b))
    expect(await offline().search("profinet device name", { topK: 2 })).toHaveLength(2)
    expect(await offline().search("profinet device name", { topK: 50 })).toHaveLength(6)
    expect((await offline().search("device name", { topK: 1 }))[0]?.source).toBe("PROFINET-device-name-guide.md")
  })

  test("PDF chunks carry their 1-based page numbers", async () => {
    const hits = await offline().search("cycle time overview")
    expect(hits[0]).toMatchObject({ source: "s7-1500_manual.pdf", title: "S7 1500 Manual", page: 3, chunk: 1, text: "Cycle time overview." })
  })

  test("list() returns the documents with title, pages, chunks and time", async () => {
    const list = await offline().list()
    expect(list.find((document) => document.source === "s7-1500_manual.pdf")).toEqual({
      source: "s7-1500_manual.pdf",
      title: "S7 1500 Manual",
      pages: 3,
      chunks: 2,
      indexedAt: expect.any(String),
    })
    expect(list.map((document) => document.source).sort()).toEqual(sources)
    expect(await offline().list()).toEqual(list)
  })

  test("a second run skips unchanged files and re-indexes changed ones", async () => {
    const index = offline()
    await index.index({ files: allFiles() })
    expect((await index.index({ files: allFiles() })).documents).toBe(5)
    expect(index.progress()).toMatchObject({ total: 5, indexed: 0, skipped: 5, errors: 0, chunks: 0 })
    await write("cooking.txt", "Cooking rice takes twelve minutes. Boil water, add salt and wait.")
    await index.index({ files: allFiles() })
    expect(index.progress()).toMatchObject({ total: 5, indexed: 1, skipped: 4, errors: 0, chunks: 1 })
    expect(await index.stats()).toMatchObject({ documents: 5, chunks: 6 })
    expect((await index.search("cooking rice"))[0]?.text).toContain("Cooking rice")
    await index.index({ files: allFiles() })
    expect(index.progress()).toMatchObject({ indexed: 0, skipped: 5 })
  })

  test("reindex clears the index first", async () => {
    const index = offline()
    await index.index({ files: allFiles() })
    const stats = await index.index({ files: [files["cooking.txt"]!] }, { reindex: true })
    expect(stats).toEqual({ documents: 1, chunks: 1, dims: 512, model: "offline", stale: false })
    expect(index.progress()).toMatchObject({ total: 1, indexed: 1, skipped: 0 })
    expect((await index.list()).map((document) => document.source)).toEqual(["cooking.txt"])
    await index.index({ files: allFiles() })
    expect(await index.stats()).toMatchObject({ documents: 5, chunks: 6 })
  })

  test("a file that cannot be read counts as an error and does not stop the run; an empty file is skipped", async () => {
    const index = offline()
    const broken = await write("broken.pdf", new Uint8Array([1, 2, 3, 4, 5, 6, 7, 8, 9, 10]))
    const empty = await write("empty.txt", "   \n\n  ")
    const fresh = await write("fresh.txt", "A fresh document about SCL blocks and rice.")
    const stats = await index.index({ files: [path.join(docs, "missing.txt"), fresh, broken, empty] })
    expect(stats).toMatchObject({ documents: 6, chunks: 7 })
    expect(index.progress()).toEqual({ active: false, phase: "done", total: 4, indexed: 1, skipped: 1, errors: 2, chunks: 1 })
    expect((await index.list()).some((document) => document.source === "fresh.txt")).toBe(true)
    delete files["broken.pdf"]
    delete files["empty.txt"]
    delete files["fresh.txt"]
  })

  test("two files with the same name share a source: the one indexed last wins", async () => {
    const index = offline()
    const copy = await write(path.join("copy", "cooking.txt"), "Different content about a second cooking document.")
    const stats = await index.index({ files: [files["notes.rst"]!, files["cooking.txt"]!, copy] }, { reindex: true })
    expect(stats).toMatchObject({ documents: 2, chunks: 2 })
    const hits = await index.search("second cooking document")
    expect(hits[0]?.source).toBe("cooking.txt")
    expect(hits[0]?.text).toContain("Different content")
    await index.index({ files: allFiles() })
    expect(await index.stats()).toMatchObject({ documents: 5, chunks: 6 })
  })

  test("an empty query or an unknown source filter finds nothing; options are validated", async () => {
    const index = offline()
    expect(await index.search("   ")).toEqual([])
    expect(await index.search("profinet", { sourceFilter: "no-such-file.pdf" })).toEqual([])
    expect(await index.search("profinet", { sourceFilter: "" })).toHaveLength(5)
    await expect(index.search("profinet", { topK: 0 })).rejects.toThrow(RangeError)
    await expect(index.search("profinet", { topK: 1.5 })).rejects.toThrow(RangeError)
    await expect(index.search("profinet", { maxDistance: 2.5 })).rejects.toThrow(RangeError)
    await expect(index.search("profinet", { maxDistance: -1 })).rejects.toThrow(RangeError)
    expect(await index.search("profinet", { maxDistance: 2 })).toHaveLength(5)
  })

  test("a second indexing run on the same index is rejected while one is in progress", async () => {
    const index = offline()
    const first = index.index({ files: allFiles() })
    await expect(index.index({ files: allFiles() })).rejects.toThrow("already in progress")
    expect(index.progress().active).toBe(true)
    await first
    expect(index.progress().active).toBe(false)
  })

  test("remove() drops one document and clear() everything", async () => {
    const index = offline()
    await index.index({ files: allFiles() })
    await index.remove("notes.rst")
    expect((await index.list()).map((document) => document.source)).not.toContain("notes.rst")
    expect(await index.stats()).toMatchObject({ documents: 4, chunks: 5 })
    await index.remove("notes.rst")
    expect(await index.stats()).toMatchObject({ documents: 4 })
    // Without maxDistance the nearest chunks come back even at distance 1 (no shared wording) — as before; a
    // ceiling drops them.
    expect((await index.search("scl blocks")).every((hit) => hit.source !== "notes.rst")).toBe(true)
    expect(await index.search("scl blocks", { maxDistance: 0.5 })).toEqual([])
    await index.clear()
    expect(await index.stats()).toEqual({ documents: 0, chunks: 0, dims: 512, model: "offline", stale: false })
    expect(await index.list()).toEqual([])
    expect(await index.search("profinet")).toEqual([])
    await index.clear()
    await index.index({ files: allFiles() })
    expect(await index.stats()).toMatchObject({ documents: 5, chunks: 6 })
  })

  test("a corrupt index folder is an empty index, never a crash, and indexing repairs it", async () => {
    const index = offline()
    await index.index({ files: allFiles() })
    await Bun.write(path.join(indexDir, "index.json"), "{ not json")
    const corrupt = offline()
    expect(await corrupt.stats()).toMatchObject({ documents: 0, chunks: 0 })
    expect(await corrupt.list()).toEqual([])
    expect(await corrupt.search("profinet")).toEqual([])
    await corrupt.index({ files: allFiles() })
    expect(await corrupt.stats()).toMatchObject({ documents: 5, chunks: 6 })

    await Bun.write(path.join(indexDir, "vectors.bin"), new Uint8Array(10))
    expect((await offline().stats()).documents).toBe(0)
    await index.index({ files: allFiles() })
    await rm(path.join(indexDir, "chunks.json"))
    expect((await offline().stats()).documents).toBe(0)
    await index.index({ files: allFiles() })
    await Bun.write(path.join(indexDir, "index.json"), JSON.stringify({ version: 99, stale: false, documents: [] }))
    expect((await offline().stats()).documents).toBe(0)
    await index.index({ files: allFiles() })
    await Bun.write(path.join(indexDir, "index.json"), "[]")
    expect((await offline().stats()).documents).toBe(0)
    await index.index({ files: allFiles() })
    // A manifest written by an interrupted later save (extra rows beyond its total) keeps its committed documents;
    // one that claims fewer chunks than a document owns is inconsistent.
    const committed = await Bun.file(path.join(indexDir, "index.json")).text()
    await Bun.write(path.join(indexDir, "index.json"), committed.replace('"stale": false', '"stale": true'))
    expect((await offline().stats()).documents).toBe(5)
    expect(await offline().search("profinet")).toEqual([])
    await Bun.write(path.join(indexDir, "index.json"), committed)
    expect(await offline().search("profinet")).toHaveLength(5)
  })
})

describe("createDocsIndex with an OpenAI-compatible embedding", () => {
  const endpoint: FakeEndpoint = startFakeEndpoint()
  afterAll(() => endpoint.stop())
  const remote = (model = "model-b", baseUrl = `${endpoint.url}/v1`) =>
    createDocsIndex({ directory: indexDir, embedding: { type: "openai", baseUrl, model, apiKey: "k" } })

  beforeAll(async () => {
    await write("doc_other.pdf", buildPdf(Array.from({ length: 10 }, (_, i) => ({ text: `near ${i}` }))))
    await write("doc_target.pdf", buildPdf(Array.from({ length: 5 }, (_, i) => ({ text: `target ${i}` }))))
    endpoint.respond = fixedVectors.respond
  })

  test("the source filter restricts before the top-k cut, and maxDistance drops far chunks", async () => {
    const index = createDocsIndex({ directory: path.join(root, "filtered"), embedding: { type: "openai", baseUrl: `${endpoint.url}/v1`, model: "fixed" } })
    await index.index({ files: [files["doc_other.pdf"]!, files["doc_target.pdf"]!] })
    // Across all documents the ten "near" chunks (distance 0) crowd the "target" chunks (distance 0.4) out of the top 5.
    expect((await index.search("query")).every((hit) => hit.source === "doc_other.pdf")).toBe(true)
    expect(await index.search("query", { topK: 5, sourceFilter: "doc_target.pdf" })).toEqual([
      expect.objectContaining({ source: "doc_target.pdf", page: 1, chunk: 0, distance: expect.closeTo(0.4, 6) }),
      expect.objectContaining({ source: "doc_target.pdf", page: 2, chunk: 1 }),
      expect.objectContaining({ source: "doc_target.pdf", page: 3, chunk: 2 }),
      expect.objectContaining({ source: "doc_target.pdf", page: 4, chunk: 3 }),
      expect.objectContaining({ source: "doc_target.pdf", page: 5, chunk: 4 }),
    ])
    expect(await index.search("query", { topK: 3, sourceFilter: "doc_target.pdf" })).toHaveLength(3)
    expect(await index.search("query", { topK: 5, sourceFilter: "doc_target.pdf", maxDistance: 0.3 })).toEqual([])
    expect(await index.search("query", { topK: 20, maxDistance: 0.3 })).toHaveLength(10)
    expect(await index.search("query", { topK: 20, maxDistance: 0.5 })).toHaveLength(15)
    expect(await index.stats()).toEqual({ documents: 2, chunks: 15, dims: 8, model: "fixed", stale: false })
    expect(endpoint.requests.every((request) => request.authorization === null)).toBe(true)
  })

  test("a probe and batches of 64 requests index a large file; the model and dimensions come from the endpoint", async () => {
    const big = await write("big_manual.pdf", buildPdf(Array.from({ length: 130 }, (_, i) => ({ text: `page ${i} of the big manual` }))))
    const index = remote()
    endpoint.respond = (input) => vectorAnswer(input)
    const from = endpoint.requests.length
    const stats = await index.index({ files: [big] })
    expect(endpoint.requests.slice(from).map((request) => request.body.input.length)).toEqual([1, 64, 64, 2])
    expect(endpoint.requests.slice(from).map((request) => request.body.model)).toEqual(["model-b", "model-b", "model-b", "model-b"])
    expect(stats).toEqual({ documents: 1, chunks: 130, dims: 8, model: "model-b", stale: false })
    expect((await index.list())[0]).toMatchObject({ source: "big_manual.pdf", title: "Big Manual", pages: 130, chunks: 130 })
    // A query that was never embedded is one request.
    const before = endpoint.requests.length
    const hits = await index.search("page 7 of the big manual!")
    expect(hits).toHaveLength(5)
    expect(hits.every((hit) => hit.source === "big_manual.pdf")).toBe(true)
    expect(endpoint.requests.length).toBe(before + 1)
    expect(endpoint.requests.at(-1)?.body.input).toEqual(["page 7 of the big manual!"])
    expect(endpoint.requests.at(-1)?.authorization).toBe("Bearer k")
    // The same query is embedded once; a query equal to a chunk never reaches the endpoint.
    await index.search("page 7 of the big manual!")
    expect(endpoint.requests.length).toBe(before + 1)
    expect((await index.search("page 7 of the big manual"))[0]).toMatchObject({ page: 8, chunk: 7, distance: expect.closeTo(0, 5) })
    expect(endpoint.requests.length).toBe(before + 1)
    delete files["big_manual.pdf"]
    endpoint.respond = fixedVectors.respond
  })

  test("a model switch marks the index stale: nothing is searched until every file is indexed again", async () => {
    endpoint.respond = (input) => vectorAnswer(input, 512)
    const index = offline()
    await index.index({ files: [files["notes.rst"]!, files["cooking.txt"]!] }, { reindex: true })
    // Same dimensions, another embedding: the vectors stay on disk but are never compared with the new ones.
    await index.setEmbedding({ type: "openai", baseUrl: `${endpoint.url}/v1`, model: "same-width", apiKey: "k" })
    expect(await index.stats()).toEqual({ documents: 2, chunks: 2, dims: 512, model: "offline", stale: true })
    expect(await index.search("profinet")).toEqual([])
    expect((await index.list()).map((document) => document.chunks)).toEqual([1, 1])
    await index.index({ files: [files["notes.rst"]!, files["cooking.txt"]!] })
    expect(index.progress()).toMatchObject({ indexed: 2, skipped: 0 })
    expect(await index.stats()).toEqual({ documents: 2, chunks: 2, dims: 512, model: "same-width", stale: false })
    expect(await index.search("scl blocks")).toHaveLength(2)
    // The same model at another endpoint is another embedding too.
    await index.setEmbedding({ type: "openai", baseUrl: `${endpoint.url}/elsewhere/v1`, model: "same-width" })
    expect(await index.stats()).toMatchObject({ stale: true, chunks: 2, model: "same-width" })
    expect(await index.search("scl blocks")).toEqual([])
    // Switching back makes the stored vectors usable again without indexing.
    await index.setEmbedding({ type: "openai", baseUrl: `${endpoint.url}/v1/`, model: "same-width" })
    expect(await index.stats()).toMatchObject({ stale: false })
    expect(await index.search("scl blocks")).toHaveLength(2)
  })

  test("a dimension change drops the vectors first", async () => {
    endpoint.respond = (input) => vectorAnswer(input)
    const index = offline()
    await index.index({ files: [files["notes.rst"]!, files["cooking.txt"]!] }, { reindex: true })
    // The width of an OpenAI-compatible embedding is unknown until it answers, so the vectors are only marked stale;
    // the next index() drops them with everything else.
    await index.setEmbedding({ type: "openai", baseUrl: `${endpoint.url}/v1`, model: "narrow" })
    expect(await index.stats()).toEqual({ documents: 2, chunks: 2, dims: 512, model: "offline", stale: true })
    await index.index({ files: [files["notes.rst"]!, files["cooking.txt"]!] })
    expect(await index.stats()).toEqual({ documents: 2, chunks: 2, dims: 8, model: "narrow", stale: false })
    expect((await index.search("Notes about SCL blocks."))[0]?.distance).toBeCloseTo(0, 5)
    // The built-in embedding is a different embedding too, and its width is known: the narrow vectors are dropped
    // first, while the documents stay listed until they are indexed again.
    await index.setEmbedding({ type: "none" })
    expect(await index.stats()).toEqual({ documents: 2, chunks: 0, dims: 8, model: "narrow", stale: true })
    expect((await index.list()).map((document) => [document.source, document.chunks])).toEqual([
      ["cooking.txt", 0],
      ["notes.rst", 0],
    ])
    expect((await Bun.file(path.join(indexDir, "vectors.bin")).arrayBuffer()).byteLength).toBe(0)
    expect(await index.search("scl blocks")).toEqual([])
    await index.index({ files: [files["notes.rst"]!, files["cooking.txt"]!] })
    expect(await index.stats()).toEqual({ documents: 2, chunks: 2, dims: 512, model: "offline", stale: false })
  })

  test("settings that changed while the app was closed make the index stale too", async () => {
    const index = offline()
    await index.index({ files: [files["notes.rst"]!] }, { reindex: true })
    const reopened = remote()
    expect(await reopened.stats()).toEqual({ documents: 1, chunks: 1, dims: 512, model: "offline", stale: true })
    expect(await reopened.search("scl")).toEqual([])
    await reopened.index({ files: [files["notes.rst"]!] })
    expect(reopened.progress()).toMatchObject({ indexed: 1, skipped: 0 })
    expect(await reopened.stats()).toEqual({ documents: 1, chunks: 1, dims: 8, model: "model-b", stale: false })
    expect(await reopened.search("scl")).toHaveLength(1)
  })

  test("an unreachable or failing endpoint fails the run and the search without touching the index", async () => {
    const index = offline()
    await index.index({ files: [files["notes.rst"]!] }, { reindex: true })
    await index.setEmbedding({ type: "openai", baseUrl: "http://127.0.0.1:9/v1", model: "nowhere" })
    await expect(index.index({ files: [files["notes.rst"]!] })).rejects.toThrow()
    expect(index.progress()).toMatchObject({ active: false, phase: "done" })
    expect(await index.stats()).toEqual({ documents: 1, chunks: 1, dims: 512, model: "offline", stale: true })
    await index.setEmbedding({ type: "none" })
    expect(await index.stats()).toMatchObject({ stale: false, chunks: 1 })

    endpoint.status = 500
    await expect(remote().index({ files: [files["notes.rst"]!] })).rejects.toThrow("HTTP 500")
    endpoint.status = 200
    await remote().index({ files: [files["notes.rst"]!] })
    endpoint.status = 500
    await expect(remote().search("scl")).rejects.toThrow("HTTP 500")
    endpoint.status = 200
    await offline().index({ files: [files["notes.rst"]!] }, { reindex: true })
  })
})

describe("tool texts", () => {
  test("formatResults", () => {
    const hits: readonly SearchHit[] = [
      { source: "tia_manual.pdf", title: "TIA Manual", page: 42, chunk: 0, text: "Configure PROFINET communication", distance: 0.15 },
      { source: "notes.txt", title: "", page: 1, chunk: 3, text: "Second excerpt\nwith two lines", distance: 0.5 },
    ]
    expect(formatResults("PROFINET setup", hits)).toBe(
      '📚 Found 2 relevant excerpts for: "PROFINET setup"\n\n' +
        "--- Excerpt 1 ---\n📖 Source: TIA Manual (tia_manual.pdf), Page 42 (relevance: 0.85)\nConfigure PROFINET communication\n\n" +
        "--- Excerpt 2 ---\n📖 Source: notes.txt, Page 1 (relevance: 0.50)\nSecond excerpt\nwith two lines\n\n",
    )
    expect(formatResults("PROFINET setup", [])).toBe("No relevant documentation found for the query.")
    expect(formatResults("q", [{ ...hits[0]!, distance: 0 }])).toContain("Page 42 (relevance: 1.00)")
    expect(formatResults("q", [{ ...hits[0]!, distance: 1.234567 }])).toContain("(relevance: -0.23)")
    expect(formatResults("q", [hits[0]!]).endsWith("\n\n")).toBe(true)
    expect(formatResults("q", [hits[0]!]).startsWith("📚 Found 1 relevant excerpts for: \"q\"\n\n--- Excerpt 1 ---\n")).toBe(true)
  })

  test("formatDocList", () => {
    const docs: readonly DocInfo[] = [
      { source: "s7-1500_manual.pdf", title: "S7 1500 Manual", pages: 10, chunks: 3, indexedAt: "2026-12-03T10:00:00.000Z" },
      { source: "profinet_guide.md", title: "PROFINET Guide", pages: 2, chunks: 1, indexedAt: "2026-12-03T10:00:01.000Z" },
    ]
    expect(formatDocList(docs)).toBe(
      "Indexed documents (2):\n- s7-1500_manual.pdf (S7 1500 Manual) — 3 chunks, 10 pages\n- profinet_guide.md (PROFINET Guide) — 1 chunks, 2 pages",
    )
    expect(formatDocList([])).toBe("No documents are currently indexed.")
    expect(formatDocList([{ ...docs[0]!, title: "" }])).toContain("- s7-1500_manual.pdf (s7-1500_manual.pdf) — 3 chunks, 10 pages")
  })
})
