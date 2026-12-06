// Public types of the documentation search engine (docs/search.md).

/** How chunks and queries are embedded. `none` is the built-in offline embedding that needs no configuration. */
export type EmbeddingConfig =
  | { readonly type: "none" }
  | { readonly type: "openai"; readonly baseUrl: string; readonly model: string; readonly apiKey?: string }

export type IndexProgress = {
  readonly active: boolean
  readonly phase: "loading" | "reading" | "embedding" | "saving" | "done"
  /** Files of the run. */
  readonly total: number
  /** Files stored (new or re-indexed). */
  readonly indexed: number
  /** Unchanged files that were not re-indexed (files that yield no text count as skipped too). */
  readonly skipped: number
  readonly errors: number
  /** Chunks of the files that were read so far. */
  readonly chunks: number
}

export type DocInfo = {
  readonly source: string
  readonly title: string
  readonly pages: number
  readonly chunks: number
  readonly indexedAt: string
}

export type SearchHit = {
  readonly source: string
  readonly title: string
  readonly page: number
  readonly chunk: number
  readonly text: string
  /** Cosine distance, 0 (identical) to 2 (unrelated). */
  readonly distance: number
}

export type IndexStats = {
  readonly documents: number
  readonly chunks: number
  /** Dimensions of the stored vectors; 0 when nothing is embedded yet and the endpoint has not been asked. */
  readonly dims: number
  /** The embedding that produced the stored vectors: a model id, or "offline" for the built-in. */
  readonly model: string
  /** True when the configured embedding differs from the one that produced the stored vectors: search returns nothing until the next `index()`. */
  readonly stale: boolean
}

export type DocsIndex = {
  /** Indexes files; sources are stored by file name, so two files with the same name share a source (the one indexed last wins). */
  index(
    source: { readonly files: readonly string[] },
    options?: { readonly reindex?: boolean; readonly onProgress?: (progress: IndexProgress) => void },
  ): Promise<IndexStats>
  search(
    query: string,
    options?: { readonly topK?: number; readonly sourceFilter?: string; readonly maxDistance?: number },
  ): Promise<SearchHit[]>
  /** Indexed documents, newest first. */
  list(): Promise<readonly DocInfo[]>
  stats(): Promise<IndexStats>
  remove(source: string): Promise<void>
  clear(): Promise<void>
  /** Marks the index stale when the embedding differs from the stored one; the next `index()` then re-indexes every file. */
  setEmbedding(config: EmbeddingConfig): Promise<void>
  /** The state of the last or running `index()`. */
  progress(): IndexProgress
}
