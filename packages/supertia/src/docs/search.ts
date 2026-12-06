// Cosine distance over every chunk. A few ten thousand chunks need no index structure: the scan is a few
// milliseconds. The source filter restricts the candidates before the top-k cut, never after (the Python host cut
// first, so a source whose chunks sat just outside the global top-k came back short or empty).
import type { IndexState } from "./store.js"
import type { SearchHit } from "./types.js"

export type RankOptions = {
  readonly topK: number
  readonly sourceFilter?: string
  readonly maxDistance?: number
}

export function rankChunks(state: IndexState, query: Float32Array, options: RankOptions): SearchHit[] {
  const dims = query.length
  const candidates = state.documents.filter((document) => options.sourceFilter === undefined || document.source === options.sourceFilter)
  const hits = candidates.flatMap((document) =>
    document.chunks.map((chunk, index) => ({
      source: document.source,
      title: document.title,
      page: chunk.page,
      chunk: chunk.chunk,
      text: chunk.text,
      // Stored vectors are L2-normalised and so is the query: cosine distance is 1 - dot product, clamped against
      // floating point drift.
      distance: Math.min(2, Math.max(0, 1 - dot(document.vectors, index * dims, query))),
    })),
  )
  return hits
    .sort((a, b) => a.distance - b.distance)
    .slice(0, options.topK)
    .filter((hit) => options.maxDistance === undefined || hit.distance <= options.maxDistance)
}

function dot(vector: Float32Array, offset: number, query: Float32Array): number {
  let sum = 0
  for (let i = 0; i < query.length; i++) sum += vector[offset + i]! * query[i]!
  return sum
}
