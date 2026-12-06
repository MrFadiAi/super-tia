import { describe, expect, test } from "bun:test"
import { chunkText } from "../../src/docs/chunk.js"
import { countTokens, lexicalTokens } from "../../src/docs/tokenize.js"

const sentenceIndices = (chunk: string) => Array.from(chunk.matchAll(/Sentence (\d+)/g), (match) => Number(match[1]))
const sentences = Array.from({ length: 40 }, (_, i) => `Sentence ${i} about PLC motors and drives.`).join("\n\n")

describe("tokenizer", () => {
  test("counts words, numbers, punctuation, operators and line breaks the documented way", () => {
    expect(countTokens("")).toBe(0)
    expect(countTokens("Hello world")).toBe(2)
    expect(countTokens("the")).toBe(1)
    expect(countTokens("configuration")).toBe(2)
    expect(countTokens("s7-1500_manual.pdf")).toBe(9)
    expect(countTokens("x==y")).toBe(3)
    expect(countTokens("a\n\nb")).toBe(3)
    expect(countTokens("a\n\n\n\nb")).toBe(4)
    expect(countTokens("a  b")).toBe(2)
    expect(countTokens("漢字")).toBe(2)
    expect(countTokens("In the device view, select the PROFINET interface of the CPU.")).toBe(13)
  })

  test("keeps whole words and splits runs only where a BPE vocabulary would", () => {
    expect(lexicalTokens("6ES7 515-2AM02-0AB0").map((entry) => entry.token)).toEqual(["6", "ES", "7", " ", "515", "-", "2", "AM", "02", "-", "0", "AB", "0"])
    expect(lexicalTokens("漢字abc").map((entry) => entry.token)).toEqual(["漢", "字", "abc"])
    expect(lexicalTokens("Straße gehört")).toEqual([
      { token: "Straße", cost: 1 },
      { token: " ", cost: 0 },
      { token: "gehört", cost: 1 },
    ])
  })
})

describe("chunkText", () => {
  test("a short text is one chunk and an empty text none", () => {
    expect(chunkText("Short text")).toEqual(["Short text"])
    expect(chunkText("")).toEqual([])
    expect(chunkText(" \n\n  ")).toEqual([])
  })

  test("a text that fits stays one chunk", () => {
    const text = "First paragraph.\n\nSecond paragraph.\n\nThird paragraph."
    expect(chunkText(text, { size: 500 })).toEqual([text])
  })

  test("small paragraphs join the current chunk while it fits (the blank line costs one token)", () => {
    const paragraphs = ["One two three four.", "Five six seven eight.", "Nine ten eleven twelve."]
    expect(countTokens("One two three four.\n\nFive six seven eight.")).toBe(11)
    expect(chunkText(paragraphs.join("\n\n"), { size: 12, overlap: 0 })).toEqual(["One two three four.\n\nFive six seven eight.", "Nine ten eleven twelve."])
  })

  test("long text produces several chunks, none over the limit", () => {
    const paragraphs = Array.from({ length: 10 }, (_, i) => `Paragraph ${i} with some content about PLC programming topic ${i}.`.repeat(5))
    const chunks = chunkText(paragraphs.join("\n\n"), { size: 30, overlap: 10 })
    expect(chunks.length).toBeGreaterThanOrEqual(2)
    chunks.forEach((chunk) => expect(countTokens(chunk)).toBeLessThanOrEqual(30))
  })

  test("consecutive chunks overlap by sentences, and do not with overlap zero", () => {
    const overlapping = chunkText(sentences, { size: 40, overlap: 20 })
    expect(overlapping.length).toBeGreaterThan(1)
    overlapping.slice(1).forEach((chunk, index) => {
      const current = sentenceIndices(overlapping[index]!)
      const next = sentenceIndices(chunk)
      expect(current.length).toBeGreaterThan(0)
      expect(next.length).toBeGreaterThan(0)
      expect(Math.min(...next)).toBeLessThanOrEqual(Math.max(...current))
    })
    const disjoint = chunkText(sentences, { size: 40, overlap: 0 })
    disjoint.slice(1).forEach((chunk, index) => {
      expect(Math.min(...sentenceIndices(chunk))).toBeGreaterThan(Math.max(...sentenceIndices(disjoint[index]!)))
    })
  })

  test("the size is a hard ceiling for word-splittable text, with or without overlap", () => {
    const words = Array.from({ length: 200 }, (_, i) => `word${i}`).join(" ")
    for (const overlap of [0, 5, 20]) {
      const chunks = chunkText(words, { size: 30, overlap })
      expect(chunks.length).toBeGreaterThan(1)
      chunks.forEach((chunk) => expect(countTokens(chunk)).toBeLessThanOrEqual(30))
    }
    const paragraphs = Array.from({ length: 60 }, (_, i) => `Paragraph ${i} ${"filler ".repeat(i % 7)}ends here.`).join("\n\n")
    chunkText(paragraphs, { size: 50, overlap: 20 }).forEach((chunk) => expect(countTokens(chunk)).toBeLessThanOrEqual(50))
  })

  test("a sentence longer than the limit is split at word boundaries", () => {
    const runon = Array.from({ length: 100 }, (_, i) => `token${i}`).join(" ")
    const chunks = chunkText(runon, { size: 20, overlap: 0 })
    expect(chunks.length).toBeGreaterThan(1)
    chunks.forEach((chunk) => expect(countTokens(chunk)).toBeLessThanOrEqual(20))
    expect(chunks.join(" ")).toBe(runon)
  })

  test("an unsplittable word overshoots by itself and is never cut or dropped", () => {
    const long = "x".repeat(400)
    const chunks = chunkText(`${"a ".repeat(10)}${long} b c`, { size: 20, overlap: 5 })
    expect(chunks).toContain(long)
    chunks.filter((chunk) => chunk !== long).forEach((chunk) => expect(countTokens(chunk)).toBeLessThanOrEqual(20))
    expect(countTokens(long)).toBe(40)
    expect(chunkText(long, { size: 20 })).toEqual([long])
  })

  test("every unique marker survives chunking", () => {
    const text = Array.from({ length: 30 }, (_, i) => `Unique${i} content about PLCs.`).join("\n\n")
    const joined = chunkText(text, { size: 40, overlap: 10 }).join(" ")
    Array.from({ length: 30 }, (_, i) => `Unique${i}`).forEach((marker) => expect(joined).toContain(marker))
  })

  test("no chunk is empty or whitespace-only", () => {
    const cases: readonly [string, number, number][] = [
      [Array.from({ length: 100 }, (_, i) => `word${i}`).join(" "), 30, 10],
      [Array.from({ length: 50 }, (_, i) => `P${i} ends.`).join("\n\n"), 20, 5],
      ["noPunctuationJustWords ".repeat(50), 30, 0],
      ["edge\n\n\n\n   \n\ncase", 500, 0],
      ["a\n\n\n\nb\n\n  \n\nc", 3, 1],
    ]
    cases.forEach(([text, size, overlap]) => {
      const chunks = chunkText(text, { size, overlap })
      expect(chunks.length).toBeGreaterThanOrEqual(1)
      chunks.forEach((chunk) => expect(chunk.trim()).not.toBe(""))
    })
  })

  test("the overlap keeps whole sentences of the previous chunk", () => {
    const paragraphs = Array.from({ length: 12 }, (_, i) => `Paragraph ${i} sentence one. Paragraph ${i} sentence two. Paragraph ${i} sentence three.`).join("\n\n")
    const chunks = chunkText(paragraphs, { size: 40, overlap: 20 })
    chunks.slice(1).forEach((chunk, index) => {
      const previous = chunks[index]!
      const firstSentences = chunk.split("\n\n")[0]?.split(". ").filter((sentence) => sentence !== "") ?? []
      expect(firstSentences.length).toBeGreaterThan(0)
      firstSentences.forEach((sentence) => expect(previous).toContain(sentence.trim().replace(/[. ]+$/, "")))
    })
  })
})
