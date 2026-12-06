// The index on disk: one folder with three files, each replaced atomically (written to a temporary file in the folder,
// then renamed; the manifest goes last because it is the commit point).
// - index.json   the manifest: which embedding produced the vectors, whether the index is stale, and the documents
//                with title, page count, chunk count, content hash and indexing time
// - chunks.json  the chunk texts as a flat list in vector row order: { source, page, chunk, text }
// - vectors.bin  the float32 rows in the same order, `dims` floats per row
// The documents in the manifest own the rows in order: a document's chunks follow the previous document's. A missing,
// unreadable or inconsistent folder is an empty index (reported with console.warn, never a crash); the next save
// replaces it.
import { mkdir, open, rename } from "node:fs/promises"
import path from "node:path"
import type { Document } from "./extract.js"

export const MANIFEST_FILE = "index.json"
export const CHUNKS_FILE = "chunks.json"
export const VECTORS_FILE = "vectors.bin"
const FORMAT_VERSION = 1

export type ChunkRecord = { readonly page: number; readonly chunk: number; readonly text: string }
export type EmbeddingRecord = {
  readonly model: string
  readonly dims: number
  /** The /embeddings URL that produced the vectors, or null for the built-in embedding. */
  readonly endpoint: string | null
}
export type DocumentRecord = {
  readonly source: string
  readonly title: string
  readonly pages: number
  readonly hash: string
  readonly indexedAt: string
  readonly chunks: readonly ChunkRecord[]
  /** One row of `dims` floats per chunk. */
  readonly vectors: Float32Array
}
export type IndexState = {
  readonly embedding: EmbeddingRecord | null
  readonly stale: boolean
  readonly documents: readonly DocumentRecord[]
}
export type NewDocument = {
  readonly document: Document
  readonly hash: string
  readonly chunks: readonly ChunkRecord[]
  readonly vectors: readonly Float32Array[]
}

export type Store = {
  /** The state on disk, loaded once; every write replaces it. */
  read(): Promise<IndexState>
  write(state: IndexState): Promise<void>
}

export const EMPTY_STATE: IndexState = { embedding: null, stale: false, documents: [] }

export function createStore(directory: string): Store {
  let current: IndexState | undefined
  let loading: Promise<IndexState> | undefined
  return {
    async read() {
      if (current) return current
      loading ??= load(directory).then((state) => (current = state))
      return loading
    },
    async write(state) {
      await save(directory, state)
      current = state
    },
  }
}

/** What an embedder's `identity` must equal for the stored vectors to be comparable with its vectors. */
export function embeddingIdentity(record: EmbeddingRecord): string {
  return record.endpoint === null ? record.model : `${record.endpoint} ${record.model}`
}

export function totalChunks(state: IndexState): number {
  return state.documents.reduce((total, document) => total + document.chunks.length, 0)
}

/** The state without the documents named in `sources`. */
export function withoutDocuments(state: IndexState, sources: Iterable<string>): IndexState {
  const removed = new Set(sources)
  return { ...state, documents: state.documents.filter((document) => !removed.has(document.source)) }
}

/** The state with `added` stored: a document whose source is already indexed replaces the earlier one, also when
 * both are part of the same batch (the file indexed last wins). */
export function withDocuments(state: IndexState, added: readonly NewDocument[]): IndexState {
  const records = added.map(record)
  const kept = withoutDocuments(state, records.map((document) => document.source)).documents
  return { ...state, documents: [...kept, ...new Map(records.map((document) => [document.source, document])).values()] }
}

function record(entry: NewDocument): DocumentRecord {
  const width = entry.vectors[0]?.length ?? 0
  const vectors = new Float32Array(entry.chunks.length * width)
  entry.vectors.forEach((vector, index) => vectors.set(vector, index * width))
  return {
    source: entry.document.source,
    title: entry.document.title,
    pages: entry.document.pageCount,
    hash: entry.hash,
    indexedAt: new Date().toISOString(),
    chunks: entry.chunks,
    vectors,
  }
}

type ManifestDocument = { readonly source: string; readonly title: string; readonly pages: number; readonly chunks: number; readonly hash: string; readonly indexedAt: string }
type Manifest = { readonly embedding: EmbeddingRecord | null; readonly stale: boolean; readonly documents: readonly ManifestDocument[] }

async function load(directory: string): Promise<IndexState> {
  const manifestFile = Bun.file(path.join(directory, MANIFEST_FILE))
  if (!(await manifestFile.exists())) return EMPTY_STATE
  const manifest = parseManifest(await readJson(manifestFile))
  if (manifest === null) {
    console.warn(`docs index: ${manifestFile.name} is unreadable; treating the index as empty`)
    return EMPTY_STATE
  }
  if (manifest.documents.length === 0) return { embedding: manifest.embedding, stale: manifest.stale, documents: [] }
  const dims = manifest.embedding?.dims
  const expected = manifest.documents.reduce((total, document) => total + document.chunks, 0)
  const chunks = dims === undefined ? null : parseChunks(await readJson(Bun.file(path.join(directory, CHUNKS_FILE))))
  const bytes = dims === undefined || chunks === null ? undefined : await readBytes(Bun.file(path.join(directory, VECTORS_FILE)))
  // Rows and chunks beyond the manifest's total are an interrupted later save; the manifest is the commit point.
  if (dims === undefined || chunks === null || bytes === undefined || chunks.length < expected || bytes.byteLength < expected * dims * 4) {
    console.warn(`docs index: ${directory} holds no consistent index (manifest, chunks and vectors do not match); treating it as empty`)
    return EMPTY_STATE
  }
  const vectors = new Float32Array(bytes.buffer, bytes.byteOffset, expected * dims)
  // Every stored chunk names its document; one that does not belongs to another, inconsistent save.
  let checked = 0
  const owned = manifest.documents.every((document) => {
    const slices = chunks.slice(checked, checked + document.chunks)
    checked += document.chunks
    return slices.every((chunk) => chunk.source === document.source)
  })
  if (!owned) {
    console.warn(`docs index: ${directory} holds chunks that do not belong to their documents; treating the index as empty`)
    return EMPTY_STATE
  }
  let offset = 0
  const documents = manifest.documents.map((document) => {
    const vectorsOf = vectors.subarray(offset * dims, (offset + document.chunks) * dims)
    const chunksOf = chunks.slice(offset, offset + document.chunks).map(({ page, chunk, text }) => ({ page, chunk, text }))
    offset += document.chunks
    return { ...document, chunks: chunksOf, vectors: vectorsOf }
  })
  return { embedding: manifest.embedding, stale: manifest.stale, documents }
}

async function save(directory: string, state: IndexState): Promise<void> {
  await mkdir(directory, { recursive: true })
  const rows = path.join(directory, VECTORS_FILE)
  const file = await open(`${rows}.tmp`, "w")
  for (const document of state.documents) {
    if (document.chunks.length > 0) await file.write(document.vectors)
  }
  await file.close()
  await rename(`${rows}.tmp`, rows)
  await writeAtomically(
    path.join(directory, CHUNKS_FILE),
    JSON.stringify(state.documents.flatMap((document) => document.chunks.map((chunk) => ({ source: document.source, ...chunk })))),
  )
  const manifest: Manifest = {
    embedding: state.embedding,
    stale: state.stale,
    documents: state.documents.map((document) => ({
      source: document.source,
      title: document.title,
      pages: document.pages,
      chunks: document.chunks.length,
      hash: document.hash,
      indexedAt: document.indexedAt,
    })),
  }
  await writeAtomically(path.join(directory, MANIFEST_FILE), JSON.stringify({ version: FORMAT_VERSION, ...manifest }, null, 2))
}

async function writeAtomically(file: string, data: string): Promise<void> {
  await Bun.write(`${file}.tmp`, data)
  await rename(`${file}.tmp`, file)
}

/** The parsed JSON, or undefined when the file is missing or unreadable. */
async function readJson(file: ReturnType<typeof Bun.file>): Promise<unknown> {
  try {
    return await file.json()
  } catch {
    return undefined
  }
}

async function readBytes(file: ReturnType<typeof Bun.file>): Promise<Uint8Array | undefined> {
  try {
    return new Uint8Array(await file.arrayBuffer())
  } catch {
    return undefined
  }
}

function parseManifest(value: unknown): Manifest | null {
  if (!isRecord(value) || value.version !== FORMAT_VERSION || typeof value.stale !== "boolean" || !Array.isArray(value.documents)) return null
  const documents = value.documents.map(parseManifestDocument).filter((document): document is ManifestDocument => document !== null)
  const embedding = parseEmbeddingRecord(value.embedding)
  if (embedding === undefined || documents.length !== value.documents.length) return null
  return { embedding, stale: value.stale, documents }
}

function parseManifestDocument(value: unknown): ManifestDocument | null {
  if (!isRecord(value)) return null
  const { source, title, hash, indexedAt, pages, chunks } = value
  if (typeof source !== "string" || typeof title !== "string" || typeof hash !== "string" || typeof indexedAt !== "string") return null
  if (!isCount(pages) || !isCount(chunks)) return null
  return { source, title, hash, indexedAt, pages, chunks }
}

// undefined when invalid, null when no embedding is recorded.
function parseEmbeddingRecord(value: unknown): EmbeddingRecord | null | undefined {
  if (value === null) return null
  if (!isRecord(value) || typeof value.model !== "string" || value.model === "") return undefined
  if (!isCount(value.dims) || value.dims === 0 || !(value.endpoint === null || typeof value.endpoint === "string")) return undefined
  return { model: value.model, dims: value.dims, endpoint: value.endpoint }
}

// A chunk as stored in chunks.json: the record plus the source of the document that owns it.
type StoredChunk = ChunkRecord & { readonly source: string }

function parseChunks(value: unknown): readonly StoredChunk[] | null {
  if (!Array.isArray(value)) return null
  const chunks = value.map(parseChunk).filter((chunk): chunk is StoredChunk => chunk !== null)
  return chunks.length === value.length ? chunks : null
}

function parseChunk(value: unknown): StoredChunk | null {
  if (!isRecord(value) || typeof value.source !== "string" || typeof value.text !== "string") return null
  if (!isCount(value.page) || !isCount(value.chunk)) return null
  return { source: value.source, page: value.page, chunk: value.chunk, text: value.text }
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value)
}

function isCount(value: unknown): value is number {
  return typeof value === "number" && Number.isInteger(value) && value >= 0
}
