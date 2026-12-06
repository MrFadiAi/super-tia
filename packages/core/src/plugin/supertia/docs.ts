export * as SuperTiaDocsPlugin from "./docs.js"

import { ToolFailure } from "@opencode/ai/effect"
import type { Context } from "@opencode/plugin/effect/plugin"
import { collectFiles, rememberSources } from "@opencode/supertia/docs/sources"
import {
  createDocsIndex,
  formatDocList,
  formatResults,
  type DocInfo,
  type EmbeddingConfig,
  type IndexProgress,
  type IndexStats,
  type SearchHit,
} from "@opencode/supertia/docs/index"
import { Effect, Schema } from "effect"
import { readdir } from "node:fs/promises"
import path from "node:path"
import { KEYS, INITIAL, SuperTiaSettings } from "./settings.js"

const failure = (message: string, error?: unknown) => new ToolFailure({ message, error })

/** A tool's effect: anything that fails gets the one line that says what could not be done. */
const tool = <A>(effect: Effect.Effect<A, unknown, never>, what: string) =>
  effect.pipe(
    Effect.mapError((error) => failure(what, error)),
    Effect.catchDefect((defect) => failure(what, defect)),
  )

const text = (value: string) => ({ output: { text: value }, content: value })

/** The line about an indexing run, for `list_indexed_docs`; empty when none runs. */
export function progressText(progress: IndexProgress) {
  if (!progress.active) return ""
  const done = progress.indexed + progress.skipped + progress.errors
  const phase: Record<IndexProgress["phase"], string> = {
    loading: "starting",
    reading: `reading file ${Math.min(progress.total, done + 1)} of ${progress.total}`,
    embedding: `embedding (${done} files read)`,
    saving: `saving (${done} files read)`,
    done: "finishing",
  }
  return `Indexing: ${phase[progress.phase]}; ${progress.indexed} of ${progress.total} files indexed, ${progress.skipped} unchanged, ${progress.errors} failed, ${progress.chunks} chunks.`
}

/** The line about the index, for `list_indexed_docs`. */
export function statsText(stats: IndexStats, embedding: EmbeddingConfig) {
  const how =
    stats.model === "" || stats.documents === 0
      ? embedding.type === "none"
        ? "built-in offline embedding"
        : `${embedding.model} at ${embedding.baseUrl}`
      : stats.model
  return [
    `Index: ${stats.documents} documents, ${stats.chunks} chunks; embedding: ${how}.`,
    stats.stale ? "The embedding changed since the last indexing: search finds nothing until index_docs runs again." : "",
  ]
    .filter(Boolean)
    .join(" ")
}

const list = async (folder: string): Promise<string[]> => (await readdir(folder)).map((name) => path.join(folder, name))

type Query = { query: string; top_k?: number; source_filter?: string; max_distance?: number }

/** GLM sometimes passes numbers as JSON strings; coerce once at the boundary, refuse only non-numeric strings (same tolerance as tiaVersion). */
const coerceNumber = (value: number | string | undefined, name: string): { ok: true; value?: number } | { ok: false; message: string } => {
  if (value === undefined) return { ok: true, value: undefined }
  const parsed = typeof value === "string" ? Number(value.trim()) : value
  return Number.isFinite(parsed)
    ? { ok: true, value: parsed }
    : { ok: false, message: `${name} must be a number (a quoted "${String(value)}" holds no number).` }
}

const searchOptions = (input: Query) => ({
  ...(input.top_k !== undefined ? { topK: input.top_k } : {}),
  ...(input.source_filter?.trim() ? { sourceFilter: input.source_filter } : {}),
  ...(input.max_distance !== undefined ? { maxDistance: input.max_distance } : {}),
})

// ------------------------------------------------------------------ registration

const Text = Schema.Struct({ text: Schema.String })

/** The state of the documentation index as the app shows it. */
export type DocsStatus = {
  readonly progress: IndexProgress
  readonly stats: IndexStats
  readonly documents: readonly DocInfo[]
  readonly sources: readonly string[]
  /** The embedding of the settings, which the next indexing uses. */
  readonly embedding: EmbeddingConfig
}

/** The documentation search for the app's settings: the same index the tools work on. */
export type Docs = {
  readonly status: () => Effect.Effect<DocsStatus, unknown>
  /** Searches the index; the text is what `search_docs` answers, the hits are the same as data. */
  readonly search: (input: Query) => Effect.Effect<{ text: string; hits: readonly SearchHit[] }, unknown>
  /** Starts indexing files or folders (the sources of the last run without paths); the text says what started, or why nothing did. */
  readonly start: (paths: readonly string[] | undefined, reindex: boolean) => Effect.Effect<string, unknown>
  /** The indexing run that goes on, to wait for its figures; undefined when none runs. */
  readonly running: () => Promise<IndexStats> | undefined
}

/**
 * The documentation search of TIA Agent, without Python (decision D10): `search_docs`, `list_indexed_docs` and
 * `index_docs` over the index in Super Tia's data folder. The embedding and the last sources are the settings.
 */
export const register = Effect.fn("SuperTia.docs")(function* (ctx: Context, options: { readonly data: string }) {
  const index = createDocsIndex({ directory: path.join(options.data, "docs"), embedding: INITIAL.docs.embedding })
  let running: Promise<IndexStats> | undefined

  const settings = () =>
    Effect.gen(function* () {
      const stored = yield* ctx.storage.get(KEYS.settings)
      return SuperTiaSettings.settings(stored) ?? INITIAL
    })

  // The index works with the embedding of the settings now (the settings page can change it while the server runs).
  const prepare = () =>
    Effect.gen(function* () {
      const current = yield* settings()
      yield* Effect.tryPromise(() => index.setEmbedding(current.docs.embedding))
      return current
    })

  const docs: Docs = {
    status: () =>
      Effect.gen(function* () {
        const current = yield* prepare()
        const documents = yield* Effect.tryPromise(() => index.list())
        const stats = yield* Effect.tryPromise(() => index.stats())
        return { progress: index.progress(), stats, documents, sources: current.docs.sources, embedding: current.docs.embedding }
      }),
    search: (input) =>
      Effect.gen(function* () {
        const current = yield* prepare()
        const hits = yield* Effect.tryPromise(() => index.search(input.query, searchOptions(input)))
        const stats = yield* Effect.tryPromise(() => index.stats())
        const hint =
          stats.documents === 0
            ? " Nothing is indexed yet: call index_docs with the folder of the manuals."
            : stats.stale
              ? ` ${statsText(stats, current.docs.embedding)}`
              : ""
        return { text: formatResults(input.query, hits) + hint, hits }
      }),
    start: (paths, reindex) =>
      Effect.gen(function* () {
        const current = yield* prepare()
        const sources = paths?.length ? paths : current.docs.sources
        if (!sources.length) return "No documentation to index: pass paths (files or folders), for example the folder of the TIA Portal manuals."
        const files = yield* Effect.tryPromise(() => collectFiles(sources, list))
        if (!files.length) return `No PDF, TXT, MD, RST or HTML files were found under: ${sources.join(", ")}.`
        if (running) return "An indexing run is in progress; list_indexed_docs shows how far it is."

        yield* ctx.storage.set(KEYS.settings, SuperTiaSettings.Info.make({ ...current, docs: { ...current.docs, sources: rememberSources(sources, files) } }))
        const what = `${files.length} files from ${sources.length === 1 ? sources[0] : `${sources.length} sources`}`
        running = index.index({ files }, { reindex }).finally(() => {
          running = undefined
        })
        return `Indexing started: ${what}. list_indexed_docs shows how far it is; search_docs works on what is indexed so far once the first files are stored.`
      }),
    running: () => running,
  }

  yield* ctx.tool.transform((editor) => {
    editor.add({
      name: "search_docs",
      options: { codemode: false },
      description:
        "Search indexed TIA Portal and PLC programming documentation for relevant information: official manuals, reference material, programming guidelines, hardware configuration details and best practices about TIA Portal, S7-1200/S7-1500, SCL, STL or IEC 61131-3. Returns excerpts with source and page. Index documents with index_docs first; list_indexed_docs shows what is indexed.",
      input: Schema.Struct({
        query: Schema.String,
        top_k: Schema.optional(Schema.Union([Schema.Number, Schema.String])),
        source_filter: Schema.optional(Schema.String),
        max_distance: Schema.optional(Schema.Union([Schema.Number, Schema.String])),
      }),
      output: Text,
      execute: (input) => {
        const topK = coerceNumber(input.top_k, "top_k")
        const maxDistance = coerceNumber(input.max_distance, "max_distance")
        if (!topK.ok) return Effect.succeed(text(topK.message))
        if (!maxDistance.ok) return Effect.succeed(text(maxDistance.message))
        return docs.search({
          query: input.query,
          ...(topK.value !== undefined ? { top_k: topK.value } : {}),
          ...(input.source_filter?.trim() ? { source_filter: input.source_filter } : {}),
          ...(maxDistance.value !== undefined ? { max_distance: maxDistance.value } : {}),
        }).pipe(Effect.map((result) => text(result.text)), (effect) => tool(effect, "The documentation search failed"))
      },
    })

    editor.add({
      name: "list_indexed_docs",
      options: { codemode: false },
      description:
        "List the indexed TIA Portal and PLC documents available to search_docs, each with its source file name, chunk count and page count, and how far an indexing run is. Use it to pick a source_filter for search_docs. Read-only.",
      input: Schema.Struct({}),
      output: Text,
      execute: () =>
        docs.status().pipe(
          Effect.map((state) =>
            text(
              [
                progressText(state.progress),
                formatDocList(state.documents),
                statsText(state.stats, state.embedding),
                ...(state.sources.length ? [`Sources for index_docs: ${state.sources.join(", ")}`] : []),
              ]
                .filter(Boolean)
                .join("\n"),
            ),
          ),
          (effect) => tool(effect, "The index could not be read"),
        ),
    })

    editor.add({
      name: "index_docs",
      options: { codemode: false },
      description:
        "Index documentation for search_docs: PDF, TXT, MD, RST and HTML files, given as files or folders (a folder is read recursively); without paths the sources of the last run are indexed again. Files that did not change are skipped. The indexing runs on: list_indexed_docs shows how far it is (wait = true waits here until it is done). Reads the files only.",
      input: Schema.Struct({
        paths: Schema.optional(Schema.Array(Schema.String)),
        reindex: Schema.optional(Schema.Boolean),
        wait: Schema.optional(Schema.Boolean),
      }),
      output: Text,
      execute: (input) =>
        Effect.gen(function* () {
          const said = yield* docs.start(input.paths, input.reindex === true)
          const run = docs.running()
          if (!input.wait || !run) return text(said)
          // Waiting: the answer is the figures of the run instead of the note that it goes on.
          const stats = yield* Effect.tryPromise(() => run)
          const what = said.slice("Indexing started: ".length).split(". ")[0]
          return text(`Indexed ${what}: ${statsText(stats, (yield* settings()).docs.embedding)}`)
        }).pipe((effect) => tool(effect, "The documentation could not be indexed")),
    })
  })

  return docs
})
