// Embeddings (decision D10 of the spec). `none` is a built-in offline embedding that needs no configuration: a
// deterministic hashed bag of words, so cosine similarity ranks chunks by shared wording. `openai` asks any
// OpenAI-compatible /embeddings endpoint (Ollama on the same PC included) for real semantic vectors. Both yield
// L2-normalised vectors, which is why search uses cosine distance = 1 - dot product.
import { CJK_CHARACTER, lexicalTokens } from "./tokenize.js"
import type { EmbeddingConfig } from "./types.js"

/** Model id recorded for the built-in embedding. */
export const OFFLINE_MODEL = "offline"
export const OFFLINE_DIMS = 512
/** Texts per request to an OpenAI-compatible endpoint. */
export const OPENAI_BATCH_SIZE = 64
const REQUEST_TIMEOUT_MS = 300_000
// Features of the offline embedding: words and numbers of at least two characters, or a single CJK character.
const WORD = /^[\p{L}\p{N}]{2,}$/u
const isFeature = (token: string) => WORD.test(token) || CJK_CHARACTER.test(token)

export type Embedder = {
  /** A model id, or "offline". */
  readonly model: string
  /** The /embeddings URL asked, or null for the built-in embedding. */
  readonly endpoint: string | null
  /** What the index records as the producer of its vectors: "offline", or "<endpoint> <model>". */
  readonly identity: string
  /** Null until an OpenAI-compatible endpoint has answered once. */
  readonly dims: number | null
  /** One L2-normalised vector per text, in the order of the texts, or an error. */
  embed(texts: readonly string[]): Promise<Float32Array[]>
  /** The dimensions, asking the endpoint once when they are not known yet. */
  probe(): Promise<number>
}

export function createEmbedder(config: EmbeddingConfig): Embedder {
  if (config.type === "none") return offlineEmbedder
  const baseUrl = config.baseUrl.trim()
  const model = config.model.trim()
  if (baseUrl === "" || model === "") throw new TypeError("An OpenAI-compatible embedding needs a base URL and a model")
  const apiKey = config.apiKey?.trim()
  return openAiEmbedder(normalizeEmbeddingsUrl(baseUrl), model, apiKey === "" ? undefined : apiKey)
}

/** ".../v1", ".../v1/" and ".../v1/embeddings" all become ".../v1/embeddings". */
export function normalizeEmbeddingsUrl(baseUrl: string): string {
  return `${baseUrl.replace(/\/+$/, "").replace(/\/embeddings$/i, "")}/embeddings`
}

const offlineEmbedder: Embedder = {
  model: OFFLINE_MODEL,
  endpoint: null,
  identity: OFFLINE_MODEL,
  dims: OFFLINE_DIMS,
  embed: async (texts) => texts.map(offlineVector),
  probe: async () => OFFLINE_DIMS,
}

/**
 * The offline embedding of a text: lower-cased words and the pairs of neighbouring words (bigrams), hashed into
 * OFFLINE_DIMS dimensions with the sign of the hash, weighted by sub-linear term frequency, L2-normalised. Two texts
 * are close when they share words and word pairs; it finds wording, not meaning (docs/search.md lists the limits).
 */
export function offlineVector(text: string): Float32Array {
  const words = lexicalTokens(text)
    .filter((entry) => isFeature(entry.token))
    .map((entry) => entry.token.toLowerCase())
  const counts = new Map<string, number>()
  const count = (feature: string) => counts.set(feature, (counts.get(feature) ?? 0) + 1)
  words.forEach((word, index) => {
    count(word)
    if (index > 0) count(`${words[index - 1]} ${word}`)
  })
  const vector = new Float32Array(OFFLINE_DIMS)
  for (const [feature, frequency] of counts) {
    const hash = hash32(feature)
    const dimension = hash % OFFLINE_DIMS
    const weight = (1 + Math.log(frequency)) * (hash >>> 31 ? 1 : -1)
    vector[dimension] = (vector[dimension] ?? 0) + weight
  }
  const norm = Math.sqrt(vector.reduce((sum, value) => sum + value * value, 0))
  return norm === 0 ? vector : vector.map((value) => value / norm)
}

// FNV-1a over the UTF-16 code units, finished with MurmurHash3's 32-bit mixer so that every bit of the digest is
// well spread: the low bits pick the dimension, the top bit picks the sign.
function hash32(text: string): number {
  let hash = 0x811c9dc5
  for (let i = 0; i < text.length; i++) {
    hash ^= text.charCodeAt(i)
    hash = Math.imul(hash, 0x01000193)
  }
  hash ^= hash >>> 16
  hash = Math.imul(hash, 0x85ebca6b)
  hash ^= hash >>> 13
  hash = Math.imul(hash, 0xc2b2ae35)
  hash ^= hash >>> 16
  return hash >>> 0
}

function openAiEmbedder(endpoint: string, model: string, apiKey: string | undefined): Embedder {
  const cache = new Map<string, Float32Array>()
  const headers: Record<string, string> = { "content-type": "application/json" }
  if (apiKey !== undefined) headers.authorization = `Bearer ${apiKey}`
  let dims: number | null = null

  const request = async (batch: readonly string[]): Promise<Float32Array[]> => {
    const response = await fetch(endpoint, {
      method: "POST",
      headers,
      body: JSON.stringify({ model, input: batch }),
      signal: AbortSignal.timeout(REQUEST_TIMEOUT_MS),
    })
    if (!response.ok) throw new Error(`Embedding endpoint answered HTTP ${response.status}: ${(await response.text()).slice(0, 500)}`)
    const vectors = parseEmbeddings(await response.json(), batch.length, model)
    const length = vectors[0]?.length ?? 0
    if (dims !== null && dims !== length) throw new Error(`Embedding model '${model}' changed its dimensions from ${dims} to ${length}`)
    dims = length
    return vectors
  }

  // The same text always embeds to the same vector under the same model, so every text is embedded once, per process.
  const cached = (text: string) => {
    const vector = cache.get(text)
    if (vector === undefined) throw new Error(`No embedding was stored for a text of ${text.length} characters`)
    return vector
  }

  const embed = async (texts: readonly string[]): Promise<Float32Array[]> => {
    const misses = [...new Set(texts)].filter((text) => !cache.has(text))
    for (let start = 0; start < misses.length; start += OPENAI_BATCH_SIZE) {
      const batch = misses.slice(start, start + OPENAI_BATCH_SIZE)
      const vectors = await request(batch)
      batch.forEach((text, index) => cache.set(text, vectors[index]!))
    }
    return texts.map(cached)
  }

  return {
    model,
    endpoint,
    identity: `${endpoint} ${model}`,
    get dims() {
      return dims
    },
    embed,
    probe: async () => {
      if (dims !== null) return dims
      return (await embed(["__warmup__"]))[0]?.length ?? 0
    },
  }
}

/**
 * Validates an OpenAI-compatible embeddings response and returns its vectors in input order. Exactly one vector per
 * input is required: a short or partial response would misalign texts and vectors, and storing that silently would
 * corrupt the index, so it fails loudly instead.
 */
export function parseEmbeddings(value: unknown, expected: number, model: string): Float32Array[] {
  const data = isRecord(value) && Array.isArray(value.data) ? value.data : null
  if (data === null || data.length !== expected) {
    throw new Error(
      `Embedding model '${model}' returned ${data?.length ?? 0} vectors for ${expected} inputs — counts must match. ` +
        "Refusing to store a misaligned batch (would corrupt the index).",
    )
  }
  const items = data.map((item, position) => {
    const record = isRecord(item) ? item : {}
    const embedding = Array.isArray(record.embedding) && record.embedding.every(isFiniteNumber) ? Float32Array.from(record.embedding) : null
    if (embedding === null || embedding.length === 0) throw new Error(`Embedding model '${model}' returned no numbers for input ${position}`)
    // Providers may answer out of order and mark the position with `index`; without one the position in the list counts.
    const index = typeof record.index === "number" && Number.isInteger(record.index) ? record.index : position
    return { index, embedding }
  })
  if (items.some((item) => item.index < 0 || item.index >= expected) || new Set(items.map((item) => item.index)).size !== expected) {
    throw new Error(`Embedding model '${model}' returned duplicate or out-of-range indices for ${expected} inputs`)
  }
  const vectors = items.sort((a, b) => a.index - b.index).map((item) => item.embedding)
  if (vectors.some((vector) => vector.length !== vectors[0]?.length)) {
    throw new Error(`Embedding model '${model}' returned vectors of different lengths`)
  }
  return vectors
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value)
}

function isFiniteNumber(value: unknown): value is number {
  return typeof value === "number" && Number.isFinite(value)
}
