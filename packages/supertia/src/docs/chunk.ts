// Splits a page of text into chunks of at most `size` estimated tokens that share `overlap` tokens with the next one.
// Port of the Python host's rules (rag/chunker.py): paragraphs (text split on blank lines) join the current chunk while
// they fit; a paragraph that is too long is split at sentence boundaries and joined with a space; a sentence that is
// still too long is split at word boundaries, and a word is never cut, which is the only way a chunk can exceed the
// limit. The overlap is the last sentences or words of the flushed chunk that fit the budget, and it counts towards the
// size of the chunk it starts, so `size` is a hard ceiling for everything but that one word. A text that fits stays one.
import { countTokens } from "./tokenize.js"

export const CHUNK_SIZE = 500
export const CHUNK_OVERLAP = 100

export type ChunkOptions = {
  readonly size?: number
  readonly overlap?: number
}

type PackOptions = {
  readonly size: number
  readonly overlap: number
  readonly join: (items: readonly string[]) => string
  /** Cost of the separator `join` puts between two items. */
  readonly separatorCost: number
  /** Sub-chunks of an item that exceeds `size` on its own. */
  readonly oversized: (item: string) => readonly string[]
  /** Whether the overlap keeps whole sentences or whole words of a flushed chunk. */
  readonly granularity: "sentences" | "words"
}

const SENTENCE_BOUNDARY = /(?<=[.!?])\s+/
const PARAGRAPH_BOUNDARY = "\n\n"
const nonEmpty = (item: string) => item.trim() !== ""

export function chunkText(text: string, options: ChunkOptions = {}): string[] {
  const size = options.size ?? CHUNK_SIZE
  const overlap = options.overlap ?? CHUNK_OVERLAP
  if (text.trim() === "") return []
  if (countTokens(text) <= size) return [text.trim()]
  const paragraphs = text.split(PARAGRAPH_BOUNDARY).map((paragraph) => paragraph.trim()).filter(nonEmpty)
  return pack(paragraphs, {
    size,
    overlap,
    join: (items) => items.join(PARAGRAPH_BOUNDARY),
    separatorCost: countTokens(PARAGRAPH_BOUNDARY),
    oversized: (paragraph) => splitSentences(paragraph, size, overlap),
    granularity: "sentences",
  })
}

function splitSentences(text: string, size: number, overlap: number): string[] {
  const sentences = text.split(SENTENCE_BOUNDARY).map((sentence) => sentence.trim()).filter(nonEmpty)
  return pack(sentences, {
    size,
    overlap,
    join: (items) => items.join(" "),
    separatorCost: 0,
    oversized: (sentence) => splitWords(sentence, size, overlap),
    granularity: "sentences",
  })
}

function splitWords(text: string, size: number, overlap: number): string[] {
  const words = text.split(/\s+/).filter(nonEmpty)
  return pack(words, {
    size,
    overlap,
    join: (items) => items.join(" "),
    separatorCost: 0,
    // A word is never cut: one that exceeds the limit on its own becomes a chunk by itself.
    oversized: (word) => [word],
    granularity: "words",
  })
}

function pack(items: readonly string[], options: PackOptions): string[] {
  const chunks: string[] = []
  let current: string[] = []
  let tokens = 0
  for (const item of items) {
    const own = countTokens(item)
    if (own > options.size) {
      if (current.length > 0) chunks.push(options.join(current))
      current = []
      tokens = 0
      chunks.push(...options.oversized(item))
      continue
    }
    const cost = own + (current.length > 0 ? options.separatorCost : 0)
    if (current.length > 0 && tokens + cost > options.size) {
      const flushed = options.join(current)
      chunks.push(flushed)
      // The overlap may not push the new chunk over the limit together with the item that caused the flush.
      const kept = tail(flushed, Math.min(options.overlap, options.size - cost), options.granularity)
      current = kept === "" ? [] : [kept]
      tokens = kept === "" ? 0 : countTokens(kept)
    }
    current.push(item)
    tokens += cost
  }
  if (current.length > 0) chunks.push(options.join(current))
  return chunks
}

/** The last sentences or words of `text` that together fit `budget` tokens, joined with a space; empty when none fits. */
function tail(text: string, budget: number, granularity: "sentences" | "words"): string {
  if (budget <= 0) return ""
  const items = (granularity === "sentences" ? text.split(SENTENCE_BOUNDARY) : text.split(/\s+/)).map((item) => item.trim()).filter(nonEmpty)
  const kept: string[] = []
  let tokens = 0
  for (const item of items.reverse()) {
    const cost = countTokens(item)
    if (tokens + cost > budget) break
    kept.unshift(item)
    tokens += cost
  }
  return kept.join(" ").trim()
}
