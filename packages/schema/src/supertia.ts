export * as Supertia from "./supertia.js"

/**
 * Super Tia's RPC: what the TIA plugin of the app asks the Super Tia server plugin for. The app reads the state of
 * the TIA Portal worker and of the session's binding, calls the worker's tools for its screens, and changes the
 * settings; the agent reaches the same through Super Tia's own tools. The schemas are Standard Schemas too, so
 * Promise clients can call them.
 */
import { Schema } from "effect"
import { Rpc } from "./rpc.js"

export type Language = typeof Language.Type
/** The PLC programming languages the guide agent proposes code in. */
export const Language = Schema.Literals(["scl", "stl"])

export type Embedding = typeof Embedding.Type
/**
 * How the documentation search turns text into vectors: `none` is the built-in offline embedding that needs no
 * configuration; `openai` asks any OpenAI-compatible `/embeddings` endpoint (Ollama on the same PC included).
 */
export const Embedding = Schema.Union([
  Schema.Struct({ type: Schema.Literal("none") }),
  Schema.Struct({
    type: Schema.Literal("openai"),
    baseUrl: Schema.String,
    model: Schema.String,
    apiKey: Schema.optional(Schema.String),
  }),
])

export type Settings = typeof Settings.Type
/** What the user set for Super Tia. */
export const Settings = Schema.Struct({
  languages: Schema.Array(Language),
  /** The TIA Portal version a tool call uses when it names none and the session is bound to no project. */
  defaultVersion: Schema.optional(Schema.Int),
  docs: Schema.Struct({
    embedding: Embedding,
    /** The folders and files that were indexed last, to index them again after a change. */
    sources: Schema.Array(Schema.String),
  }),
})

export type Binding = typeof Binding.Type
/** A session bound to a TIA Portal project. The project and version constraints are enforced where
 * bindings are written (the tia_bind tool and the app's binding RPC), not as schema filters: the
 * filters changed the decoded type under the plugin's read paths. */
export const Binding = Schema.Struct({
  project: Schema.String,
  projectPath: Schema.optional(Schema.String),
  tiaVersion: Schema.Int,
  plcDevices: Schema.optional(Schema.Array(Schema.String)),
  hmiDevices: Schema.optional(Schema.Array(Schema.String)),
  plcNameMap: Schema.optional(Schema.Record(Schema.String, Schema.String)),
})

export type Preset = typeof Preset.Type
/** An MCP server the app adds with one token or key: what it is, and which secret it needs, if any. */
export const Preset = Schema.Struct({
  id: Schema.String,
  name: Schema.String,
  description: Schema.String,
  secret: Schema.optional(Schema.String),
  /** True when the configuration already has this server: the app shows it as added instead of offering it again. */
  added: Schema.optional(Schema.Boolean),
})

export type Secret = typeof Secret.Type
/** What a preset needs from the user. */
export const Secret = Schema.Struct({ id: Schema.String, name: Schema.String, help: Schema.String })

export type Worker = typeof Worker.Type
/** Where this Super Tia finds its TIA Portal worker. */
export const Worker = Schema.Struct({
  found: Schema.Boolean,
  /** The program that is started as the MCP server `tia-portal`; absent when none was found. */
  server: Schema.optional(Schema.String),
  /** Why none was found: "not-windows" or "not-found". */
  reason: Schema.optional(Schema.String),
  /** The places that were looked for the worker, when none was found. */
  searched: Schema.optional(Schema.Array(Schema.String)),
})

export type Server = typeof Server.Type
/** The state of the MCP server `tia-portal` that holds the TIA Portal tools. */
export const Server = Schema.Struct({
  name: Schema.String,
  /** "connected", "pending", "disabled", "failed" or "needs_auth". */
  status: Schema.String,
  error: Schema.optional(Schema.String),
})

export type Status = typeof Status.Type
/** The state of Super Tia: the worker, the TIA Portal tools, the settings, and the binding of the session asked for. */
export const Status = Schema.Struct({
  worker: Worker,
  /** Absent while the MCP server `tia-portal` is not registered. */
  server: Schema.optional(Server),
  settings: Settings,
  /** The binding of the session the caller named; null when it is bound to no project. */
  binding: Schema.NullOr(Binding),
})

export type Progress = typeof Progress.Type
/** How far an indexing run of the documentation is. */
export const Progress = Schema.Struct({
  active: Schema.Boolean,
  /** "loading", "reading", "embedding", "saving" or "done". */
  phase: Schema.String,
  total: Schema.Number,
  indexed: Schema.Number,
  skipped: Schema.Number,
  errors: Schema.Number,
  chunks: Schema.Number,
})

export type DocsStats = typeof DocsStats.Type
/** The figures of the documentation index. */
export const DocsStats = Schema.Struct({
  documents: Schema.Number,
  chunks: Schema.Number,
  dims: Schema.Number,
  /** The embedding that produced the stored vectors: a model id, or "offline" for the built-in. */
  model: Schema.String,
  /** True when the configured embedding differs from the one that produced the stored vectors. */
  stale: Schema.Boolean,
})

export type Document = typeof Document.Type
/** One indexed document of the documentation. */
export const Document = Schema.Struct({
  source: Schema.String,
  title: Schema.String,
  pages: Schema.Number,
  chunks: Schema.Number,
  indexedAt: Schema.String,
})

export type Hit = typeof Hit.Type
/** One excerpt the documentation search found. */
export const Hit = Schema.Struct({
  source: Schema.String,
  title: Schema.String,
  page: Schema.Number,
  chunk: Schema.Number,
  text: Schema.String,
  /** Cosine distance, 0 (identical) to 2 (unrelated). */
  distance: Schema.Number,
})

const object = Schema.Record(Schema.String, Schema.Unknown)

/**
 * The methods of the RPC. Every method answers in the Location the client names, so a setting is one server's and a
 * binding is one session's.
 * - `status`: the state of Super Tia, with the binding of `sessionID` when given.
 * - `tool`: one call into the worker, as the agent's tools make it: `tool` names a tool of the MCP server `tia-portal`
 *   (for example `list_blocks`, `merge_status`, `browse_project_tree`) or one of Super Tia's own tools. A tool that
 *   writes needs `approve: true`, which the app gives only after the user answered its question.
 * - `settings`: replaces the settings; the answer is what is in use now.
 * - `binding`: binds the session to a project, or unbinds it with null; `forget: true` also clears the binding the app remembers, so new sessions start unbound again.
 * - `rules`: the text of the global rules file; with `text`, that becomes the file's content.
 * - `presets`: the MCP presets and the secrets they can need.
 * - `presetAdd`: adds a preset (as the tool `tia_add_preset`).
 * - `importPreview`: what an import from TIA Agent would take over, told without keys (as `tia_import`).
 * - `importApply`: takes it over (as `tia_import_apply`).
 * - `docsStatus`: the documentation index: its documents, its figures, how far an indexing run is, and its sources.
 * - `docsIndex`: starts indexing files or folders; without `paths`, the sources of the last run.
 * - `docsSearch`: searches the index, as the tool `search_docs` does, and also gives the hits as data.
 */
export const Definition = Rpc.define({
  id: "opencode.supertia",
  methods: {
    status: {
      input: Schema.toStandardSchemaV1(Schema.Struct({ sessionID: Schema.optional(Schema.String) })),
      output: Schema.toStandardSchemaV1(Status),
    },
    tool: {
      input: Schema.toStandardSchemaV1(
        Schema.Struct({
          tool: Schema.String,
          args: Schema.optional(object),
          sessionID: Schema.optional(Schema.String),
          approve: Schema.optional(Schema.Boolean),
        }),
      ),
      output: Schema.toStandardSchemaV1(Schema.Struct({ text: Schema.String })),
    },
    settings: {
      input: Schema.toStandardSchemaV1(Schema.Struct({ settings: Settings })),
      output: Schema.toStandardSchemaV1(Schema.Struct({ settings: Settings })),
    },
    binding: {
      input: Schema.toStandardSchemaV1(
        Schema.Struct({ sessionID: Schema.String, binding: Schema.NullOr(Binding), forget: Schema.optional(Schema.Boolean) }),
      ),
      output: Schema.toStandardSchemaV1(Schema.Struct({ binding: Schema.NullOr(Binding) })),
    },
    rules: {
      input: Schema.toStandardSchemaV1(Schema.Struct({ text: Schema.optional(Schema.String) })),
      output: Schema.toStandardSchemaV1(Schema.Struct({ text: Schema.String, file: Schema.String })),
    },
    presets: {
      input: Schema.toStandardSchemaV1(Schema.Struct({})),
      output: Schema.toStandardSchemaV1(
        Schema.Struct({
          mcp: Schema.Array(Preset),
          secrets: Schema.Array(Secret),
          glm: Schema.Struct({ catalogue: Schema.Boolean, anthropic: Schema.Boolean }),
        }),
      ),
    },
    presetAdd: {
      input: Schema.toStandardSchemaV1(Schema.Struct({ preset: Schema.String, token: Schema.optional(Schema.String) })),
      output: Schema.toStandardSchemaV1(Schema.Struct({ text: Schema.String })),
    },
    importPreview: {
      input: Schema.toStandardSchemaV1(Schema.Struct({ folder: Schema.optional(Schema.String) })),
      output: Schema.toStandardSchemaV1(Schema.Struct({ text: Schema.String })),
    },
    importApply: {
      input: Schema.toStandardSchemaV1(
        Schema.Struct({ folder: Schema.optional(Schema.String), model: Schema.optional(Schema.Boolean), rules: Schema.optional(Schema.Boolean) }),
      ),
      output: Schema.toStandardSchemaV1(Schema.Struct({ text: Schema.String })),
    },
    docsStatus: {
      input: Schema.toStandardSchemaV1(Schema.Struct({})),
      output: Schema.toStandardSchemaV1(
        Schema.Struct({
          progress: Progress,
          stats: DocsStats,
          documents: Schema.Array(Document),
          sources: Schema.Array(Schema.String),
        }),
      ),
    },
    docsIndex: {
      input: Schema.toStandardSchemaV1(
        Schema.Struct({ paths: Schema.optional(Schema.Array(Schema.String)), reindex: Schema.optional(Schema.Boolean) }),
      ),
      output: Schema.toStandardSchemaV1(Schema.Struct({ text: Schema.String })),
    },
    docsSearch: {
      input: Schema.toStandardSchemaV1(
        Schema.Struct({
          query: Schema.String,
          top_k: Schema.optional(Schema.Number),
          source_filter: Schema.optional(Schema.String),
          max_distance: Schema.optional(Schema.Number),
        }),
      ),
      output: Schema.toStandardSchemaV1(Schema.Struct({ text: Schema.String, hits: Schema.Array(Hit) })),
    },
  },
  events: {
    /** Published in the Location on every change of the settings or of a session's binding. */
    changed: {
      schema: Schema.toStandardSchemaV1(Schema.Struct({ sessionID: Schema.optional(Schema.String) })),
    },
  },
})
