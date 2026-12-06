// The documentation search engine (docs/search.md): files -> pages -> chunks -> embeddings -> an index on disk, and
// cosine search over it. This module is the public API; the others are its parts.
import { CHUNK_OVERLAP, CHUNK_SIZE, chunkText } from "./chunk.js"
import { documentFromBytes, isSupportedFile, sourceName, type Document } from "./extract.js"
import { createEmbedder } from "./embed.js"
import { rankChunks } from "./search.js"
import {
  createStore,
  embeddingIdentity,
  totalChunks,
  withDocuments,
  withoutDocuments,
  type ChunkRecord,
  type EmbeddingRecord,
  type IndexState,
  type NewDocument,
} from "./store.js"
import type { DocsIndex, EmbeddingConfig, IndexProgress, IndexStats } from "./types.js"

export { formatDocList, formatResults } from "./format.js"
export type { DocInfo, DocsIndex, EmbeddingConfig, IndexProgress, IndexStats, SearchHit } from "./types.js"

/** Files per read-embed-save batch of an indexing run. */
export const FILES_PER_BATCH = 50

const IDLE_PROGRESS: IndexProgress = { active: false, phase: "done", total: 0, indexed: 0, skipped: 0, errors: 0, chunks: 0 }

export function createDocsIndex(input: { readonly directory: string; readonly embedding: EmbeddingConfig }): DocsIndex {
  const store = createStore(input.directory)
  let embedder = createEmbedder(input.embedding)
  let progress: IndexProgress = IDLE_PROGRESS
  let onProgress: ((progress: IndexProgress) => void) | undefined

  // Reports the progress of the run when the phase or a count changed.
  const report = (change: Partial<IndexProgress>) => {
    const next: IndexProgress = { ...progress, ...change }
    if (sameProgress(next, progress)) return
    progress = next
    onProgress?.(next)
  }
  // The configured embedding differs from the one recorded in the index — also when the settings changed while the
  // app was closed, which setEmbedding never saw.
  const isStale = (state: IndexState) =>
    state.stale || (state.embedding !== null && embeddingIdentity(state.embedding) !== embedder.identity)
  const statsOf = (state: IndexState): IndexStats => ({
    documents: state.documents.length,
    chunks: totalChunks(state),
    dims: state.embedding?.dims ?? embedder.dims ?? 0,
    model: state.embedding?.model ?? embedder.model,
    stale: isStale(state),
  })
  const cleared = (state: IndexState): IndexState => ({ embedding: state.embedding, stale: false, documents: [] })

  return {
    async index(source, options) {
      if (progress.active) throw new Error("An indexing run is already in progress")
      const files = source.files.filter(isSupportedFile)
      onProgress = options?.onProgress
      report({ active: true, phase: "loading", total: files.length, indexed: 0, skipped: 0, errors: 0, chunks: 0 })
      try {
        let state = await store.read()
        // Every document is indexed again after `reindex`, and when the stored vectors came from another embedding.
        const drop = options?.reindex === true || isStale(state)
        let skipped = 0
        let errors = 0
        let indexed = 0
        let chunks = 0
        if (files.length > 0) {
          const record = { model: embedder.model, dims: await embedder.probe(), endpoint: embedder.endpoint }
          const keep = !drop && sameRecord(state.embedding, record)
          state = { embedding: record, stale: false, documents: keep ? state.documents : [] }
          if (!keep) await store.write(state)
          const known = new Map(state.documents.map((document) => [document.source, document.hash]))
          for (let start = 0; start < files.length; start += FILES_PER_BATCH) {
            const pending: PendingDocument[] = []
            report({ phase: "reading" })
            for (const file of files.slice(start, start + FILES_PER_BATCH)) {
              try {
                const bytes = new Uint8Array(await Bun.file(file).arrayBuffer())
                const hash = Bun.SHA256.hash(bytes, "hex")
                // Unchanged content under a known source name is not indexed again.
                if (known.get(sourceName(file)) === hash) {
                  skipped += 1
                  report({ skipped })
                  continue
                }
                const document = await documentFromBytes(file, bytes)
                const chunksOfFile = chunkRecords(document)
                // A file that yields no text has nothing to store; it counts as skipped, as before.
                if (chunksOfFile.length === 0) {
                  skipped += 1
                  report({ skipped })
                  continue
                }
                pending.push({ document, hash, chunks: chunksOfFile })
                chunks += chunksOfFile.length
                report({ chunks })
              } catch (error) {
                console.warn(`docs index: ${file}: ${message(error)}`)
                errors += 1
                report({ errors })
              }
            }
            if (pending.length === 0) continue
            report({ phase: "embedding" })
            const vectors = await embedder.embed(pending.flatMap((entry) => entry.chunks.map((chunk) => chunk.text)))
            report({ phase: "saving" })
            state = withDocuments(state, withVectors(pending, vectors))
            await store.write(state)
            pending.forEach((entry) => known.set(entry.document.source, entry.hash))
            indexed += pending.length
            report({ indexed })
          }
        }
        return statsOf(state)
      } finally {
        report({ active: false, phase: "done" })
      }
    },

    async search(query, options) {
      const topK = options?.topK ?? 5
      if (!Number.isInteger(topK) || topK < 1) throw new RangeError(`topK must be a positive integer, got ${topK}`)
      const maxDistance = options?.maxDistance
      if (maxDistance !== undefined && (!Number.isFinite(maxDistance) || maxDistance < 0 || maxDistance > 2)) {
        throw new RangeError(`maxDistance must be between 0 and 2, got ${maxDistance}`)
      }
      const state = await store.read()
      // Vectors of another embedding are never compared with the configured one.
      if (query.trim() === "" || state.embedding === null || state.documents.length === 0 || isStale(state)) return []
      const vector = (await embedder.embed([query]))[0]
      if (vector === undefined || vector.length !== state.embedding.dims) return []
      const sourceFilter = options?.sourceFilter?.trim()
      return rankChunks(state, vector, { topK, sourceFilter: sourceFilter === "" || sourceFilter === undefined ? undefined : sourceFilter, maxDistance })
    },

    async list() {
      return (await store.read()).documents
        .map((document) => ({
          source: document.source,
          title: document.title,
          pages: document.pages,
          chunks: document.chunks.length,
          indexedAt: document.indexedAt,
        }))
        .sort((a, b) => b.indexedAt.localeCompare(a.indexedAt) || a.source.localeCompare(b.source))
    },

    stats: async () => statsOf(await store.read()),

    async remove(source) {
      const state = await store.read()
      if (!state.documents.some((document) => document.source === source)) return
      await store.write(withoutDocuments(state, [source]))
    },

    async clear() {
      const state = await store.read()
      if (state.documents.length === 0 && !state.stale) return
      await store.write(cleared(state))
    },

    async setEmbedding(config) {
      const next = createEmbedder(config)
      const state = await store.read()
      // The same embedding keeps the current embedder, and with it the texts embedded so far.
      if (next.identity !== embedder.identity) embedder = next
      const differs = state.embedding !== null && embeddingIdentity(state.embedding) !== next.identity
      // A dimension change: vectors of another width are dropped first. The documents stay listed without chunks
      // until the next index() indexes them again.
      const dimsChanged = differs && next.dims !== null && next.dims !== state.embedding.dims
      const updated: IndexState = dimsChanged
        ? { ...state, stale: true, documents: state.documents.map((document) => ({ ...document, chunks: [], vectors: new Float32Array(0) })) }
        : { ...state, stale: differs }
      if (updated.stale !== state.stale || dimsChanged) await store.write(updated)
    },

    progress: () => progress,
  }
}

type PendingDocument = {
  readonly document: Document
  readonly hash: string
  readonly chunks: readonly ChunkRecord[]
}

function withVectors(pending: readonly PendingDocument[], vectors: readonly Float32Array[]): NewDocument[] {
  let offset = 0
  return pending.map((entry) => {
    const own = vectors.slice(offset, offset + entry.chunks.length)
    offset += entry.chunks.length
    return { ...entry, vectors: own }
  })
}

function chunkRecords(document: Document): ChunkRecord[] {
  let index = 0
  return document.pages.flatMap((page) =>
    chunkText(page.text, { size: CHUNK_SIZE, overlap: CHUNK_OVERLAP }).map((text) => ({ page: page.page, chunk: index++, text })),
  )
}

function sameRecord(record: EmbeddingRecord | null, other: EmbeddingRecord): boolean {
  return record?.model === other.model && record.dims === other.dims && record.endpoint === other.endpoint
}

function sameProgress(a: IndexProgress, b: IndexProgress): boolean {
  return (
    a.active === b.active &&
    a.phase === b.phase &&
    a.total === b.total &&
    a.indexed === b.indexed &&
    a.skipped === b.skipped &&
    a.errors === b.errors &&
    a.chunks === b.chunks
  )
}

function message(error: unknown): string {
  return error instanceof Error ? error.message : String(error)
}
