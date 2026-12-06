import { createSignal, For, onCleanup, Show } from "solid-js"
import { createKeyed, createLatest, type ServerRef, usePlugin } from "@opencode/plugin/gui"
import type { Embedding, Hit, Progress } from "@opencode/schema/supertia"
import { baseName, message } from "./api"
import type definition from "./index"
import { serverKey, useServer } from "./state"

/** How often the progress of an indexing run is read while it goes on. */
const POLL_MS = 1000

/** How many excerpts a search of the box shows. */
const TOP = 8

/** What an OpenAI-compatible embedding on this computer usually is: Ollama. */
const OLLAMA = "http://localhost:11434/v1"

const EXTENSIONS = ["pdf", "txt", "md", "rst", "html"]

type Endpoint = Extract<Embedding, { type: "openai" }>

/** The endpoint the form edits: the draft, else a new one with the usual address. */
const endpoint = (value: Embedding | undefined): Endpoint => (value?.type === "openai" ? value : { type: "openai", baseUrl: OLLAMA, model: "" })

/** Distance 0 (identical) to 2 (unrelated) as a share of how close the excerpt is. */
const relevance = (distance: number) => `${Math.round(Math.max(0, Math.min(1, 1 - distance / 2)) * 100)}%`

/** A part of the page: what a change of it ended with is said under its rows. */
type Part = "index" | "embedding" | "sources" | "search"

/**
 * The documentation search of TIA Agent (settings page): how text is embedded, which documents are indexed, the
 * indexing itself with its progress, and a box to try the search. Everything goes through Super Tia's RPC on the
 * server.
 */
export default function DocsPage(props: { server: () => ServerRef | undefined }) {
  const ctx = usePlugin<typeof definition>()
  const [edited, setEdited] = createSignal(0)
  const [tick, setTick] = createSignal(0)
  const [busy, setBusy] = createSignal(false)
  const [said, setSaid] = createSignal<{ part: Part; text: string; failed?: boolean } | undefined>()
  /** The embedding as the user edits it; undefined while the form shows what is in use. */
  const [draft, setDraft] = createSignal<Embedding>()
  const [path, setPath] = createSignal("")
  const [query, setQuery] = createSignal("")
  /** The excerpts of the last search; undefined before the first and after one that failed. */
  const [hits, setHits] = createSignal<readonly Hit[]>()

  const { call } = useServer(props.server)
  // The settings are read again after a change; the index after a change and, below, while a run goes on.
  const status = createLatest(serverKey(props.server, edited), (_key, signal) => call(signal).status())
  const docs = createLatest(serverKey(props.server, tick), (_key, signal) => call(signal).docsStatus())

  // While a run goes on in the server, its progress is read again every second.
  createKeyed(
    () => docs.latest?.progress.active === true,
    () => {
      const timer = setInterval(() => setTick((count) => count + 1), POLL_MS)
      onCleanup(() => clearInterval(timer))
    },
  )

  const settings = () => status.latest?.settings
  const embedding = () => draft() ?? settings()?.docs.embedding
  const sources = () => docs.latest?.sources ?? []
  const documents = () => docs.latest?.documents ?? []
  const progress = () => docs.latest?.progress
  const running = () => progress()?.active === true
  const stale = () => docs.latest?.stats.stale === true
  const open = () => embedding()?.type === "openai"
  const idle = () => busy() || !settings()
  const nothing = () => !docs.latest || (sources().length === 0 && documents().length === 0)

  const complete = () => {
    const current = draft()

    return current?.type !== "openai" || (!!current.baseUrl.trim() && !!current.model.trim())
  }

  const stats = () =>
    docs.latest
      ? ctx.t("docs.stats", {
          documents: docs.latest.stats.documents,
          chunks: docs.latest.stats.chunks,
          embedding: docs.latest.stats.model === "offline" ? ctx.t("docs.embedding.offline") : docs.latest.stats.model,
        })
      : ctx.t("common.loading")

  /** How far the run is: the files it is done with, of all of them. */
  const percent = (run: Progress) => (run.total > 0 ? Math.min(100, Math.round(((run.indexed + run.skipped + run.errors) / run.total) * 100)) : 0)

  /** Runs one change of a part, reads everything again, and says what became of it under that part. */
  const change = async (part: Part, run: () => Promise<string | undefined>) => {
    setBusy(true)
    setSaid(undefined)

    try {
      const text = await run()
      setEdited((count) => count + 1)
      setTick((count) => count + 1)

      if (text) setSaid({ part, text })
    } catch (cause) {
      setSaid({ part, text: message(cause), failed: true })
    } finally {
      setBusy(false)
    }
  }

  /** Writes the settings with a change of the documentation part; undefined fields stay as they are. */
  const withDocs = (part: Part, patch: { embedding?: Embedding; sources?: readonly string[] }) =>
    change(part, async () => {
      await call().settings({ ...settings()!, docs: { ...settings()!.docs, ...patch } })

      return undefined
    })

  const use = () => {
    const current = draft()

    if (current) void withDocs("embedding", { embedding: current }).then(() => setDraft(undefined))
  }

  const edit = (patch: Partial<Omit<Endpoint, "type">>) => setDraft({ ...endpoint(draft()), ...patch })
  const withSources = (next: readonly string[]) => void withDocs("sources", { sources: next }).then(() => setPath(""))

  const add = async (paths: readonly string[]) => {
    const known = new Set(sources())
    const next = paths.filter((item) => item && !known.has(item))

    if (next.length > 0) await withSources([...sources(), ...next])
  }

  /** Asks for folders or files with the system's dialog (the desktop app only) and adds what was picked. */
  const browse = async (directory: boolean) => {
    const picked = ctx.desktop ? await ctx.desktop.pick({ directory, multiple: true, title: ctx.t("docs.sources.title"), extensions: EXTENSIONS }) : []
    await add(picked)
  }

  /** Starts indexing; the tool's answer is written for the agent, so the page says nothing and shows the progress instead. */
  const index = (reindex?: boolean) => void change("index", async () => {
    await call().docsIndex(undefined, reindex)

    return undefined
  })

  const search = async () => {
    setBusy(true)
    setSaid(undefined)
    setHits(undefined)

    try {
      setHits((await call().docsSearch({ query: query().trim(), top_k: TOP })).hits)
    } catch (cause) {
      setSaid({ part: "search", text: message(cause), failed: true })
    } finally {
      setBusy(false)
    }
  }

  /** What went wrong in the reads, and what a change of the part ended with; nothing while all went well. */
  const Outcome = (props: { part: Part }) => (
    <>
      <Show when={props.part === "index" && (status.error ?? docs.error)}>
        {(cause) => (
          <p class="tia-error tia-small" role="alert">
            {message(cause())}
          </p>
        )}
      </Show>
      <Show when={said()?.part === props.part && said()}>
        {(current) => (
          <p classList={{ "tia-small": true, "tia-error": current().failed }} role={current().failed ? "alert" : "status"}>
            {current().text}
          </p>
        )}
      </Show>
    </>
  )

  /** The menu that asks for folders or files; it says why it is off where the system dialog is missing. */
  const Browse = () => (
    <Show when={ctx.desktop} fallback={<span title={ctx.t("common.unavailable.help")}><ctx.ui.Menu trigger="button" label={ctx.t("docs.sources.browse")} disabled items={[]} /></span>}>
      <ctx.ui.Menu
        trigger="button"
        label={ctx.t("docs.sources.browse")}
        disabled={busy()}
        items={[
          { label: ctx.t("docs.sources.folder"), onSelect: () => void browse(true) },
          { label: ctx.t("docs.sources.files"), onSelect: () => void browse(false) },
        ]}
      />
    </Show>
  )

  return (
    <ctx.ui.SettingsLayout
      title={ctx.t("docs.title")}
      description={ctx.t("docs.description")}
      actions={
        <Show when={busy()}>
          <ctx.ui.Loader size="small" />
        </Show>
      }
    >
      <Show when={!props.server()}>
        <p class="tia-error tia-small" role="alert">
          {ctx.t("common.serverMissing")}
        </p>
      </Show>

      <ctx.ui.SettingsSection footer={<Outcome part="index" />}>
        <ctx.ui.SettingsRow id="tia-docs" title={ctx.t("docs.index.title")} description={stats()}>
          <div class="tia-stack" data-testid="tia-doc-index">
            <Show when={running()}>
              <div class="tia-progress" role="progressbar" aria-valuenow={percent(progress()!)} aria-valuemin={0} aria-valuemax={100}>
                <div style={{ width: `${percent(progress()!)}%` }} />
              </div>
              <span class="tia-small tia-muted" role="status">
                {ctx.t("docs.indexing", { phase: progress()!.phase, done: progress()!.indexed, total: progress()!.total, chunks: progress()!.chunks })}
              </span>
              <Show when={progress()!.errors + progress()!.skipped > 0}>
                <span class="tia-small tia-muted">{ctx.t("docs.progress.skipped", { errors: progress()!.errors, skipped: progress()!.skipped })}</span>
              </Show>
            </Show>
            <Show when={stale()}>
              <p class="tia-warning tia-small" role="alert">
                {ctx.t("docs.stale")}
              </p>
            </Show>
            <div class="tia-row">
              <ctx.ui.Button size="small" variant="contrast" disabled={idle() || running() || sources().length === 0} onClick={() => index()}>
                {ctx.t("docs.index")}
              </ctx.ui.Button>
              <ctx.ui.Button size="small" variant="neutral" disabled={idle() || running() || nothing()} onClick={() => index(true)}>
                {ctx.t("docs.reindex")}
              </ctx.ui.Button>
            </div>
          </div>
        </ctx.ui.SettingsRow>
      </ctx.ui.SettingsSection>

      <ctx.ui.SettingsSection footer={<Outcome part="embedding" />}>
        <ctx.ui.SettingsRow
          id="tia-docs-embedding"
          title={ctx.t("docs.embedding.source")}
          description={open() ? ctx.t("docs.embedding.openai.help") : ctx.t("docs.embedding.offline.help")}
        >
          <ctx.ui.Select<"offline" | "openai">
            label={ctx.t("docs.embedding.source")}
            value={open() ? "openai" : "offline"}
            disabled={busy()}
            onChange={(value) => setDraft(value === "openai" ? endpoint(undefined) : { type: "none" })}
            options={[
              { value: "offline", label: ctx.t("docs.embedding.offline") },
              { value: "openai", label: ctx.t("docs.embedding.openai") },
            ]}
          />
        </ctx.ui.SettingsRow>
        <Show when={open()}>
          <ctx.ui.SettingsRow title={ctx.t("docs.embedding.url")}>
            <div class="tia-stack" style={{ width: "clamp(240px, 36vw, 420px)" }}>
              <ctx.ui.TextInput label={ctx.t("docs.embedding.url")} type="url" value={endpoint(draft()).baseUrl} onInput={(value) => edit({ baseUrl: value })} disabled={busy()} />
            </div>
          </ctx.ui.SettingsRow>
          <ctx.ui.SettingsRow title={ctx.t("docs.embedding.model")}>
            <div class="tia-stack" style={{ width: "clamp(240px, 36vw, 420px)" }}>
              <ctx.ui.TextInput label={ctx.t("docs.embedding.model")} placeholder="nomic-embed-text" value={endpoint(draft()).model} onInput={(value) => edit({ model: value })} disabled={busy()} />
            </div>
          </ctx.ui.SettingsRow>
          <ctx.ui.SettingsRow title={ctx.t("docs.embedding.key")}>
            <div class="tia-stack" style={{ width: "clamp(240px, 36vw, 420px)" }}>
              <ctx.ui.TextInput label={ctx.t("docs.embedding.key")} type="password" value={endpoint(draft()).apiKey ?? ""} onInput={(value) => edit({ apiKey: value || undefined })} disabled={busy()} />
            </div>
          </ctx.ui.SettingsRow>
        </Show>
        <Show when={draft()}>
          <ctx.ui.SettingsRow title={ctx.t("docs.embedding.save")} id="tia-docs-embedding-save">
            <div class="tia-row">
              <ctx.ui.Button size="small" variant="contrast" disabled={busy() || !complete()} onClick={use}>
                {ctx.t("docs.embedding.save")}
              </ctx.ui.Button>
              <ctx.ui.Button size="small" variant="neutral" disabled={busy()} onClick={() => setDraft(undefined)}>
                {ctx.t("common.cancel")}
              </ctx.ui.Button>
            </div>
          </ctx.ui.SettingsRow>
        </Show>
      </ctx.ui.SettingsSection>

      <ctx.ui.SettingsSection title={ctx.t("docs.sources.title")} footer={<Outcome part="sources" />}>
        <ctx.ui.SettingsRow id="tia-docs-sources" title={ctx.t("docs.sources.input")} description={ctx.t("docs.sources.input.help")}>
          <div class="tia-stack" style={{ width: "clamp(240px, 38vw, 420px)" }}>
            <div class="tia-stack">
              <ctx.ui.TextInput
                label={ctx.t("docs.sources.input")}
                placeholder={ctx.t("docs.sources.placeholder")}
                value={path()}
                onInput={setPath}
                onSubmit={(value) => void add([value.trim()])}
                disabled={busy() || !settings()}
              />
              <div class="tia-row" style={{ "justify-content": "flex-end" }}>
              <ctx.ui.Button size="small" variant="neutral" disabled={busy() || !path().trim() || !settings()} onClick={() => void add([path().trim()])}>
                {ctx.t("docs.sources.add")}
              </ctx.ui.Button>
              <Browse />
              </div>
            </div>
            <div class="tia-stack" style={{ gap: "2px" }} data-testid="tia-doc-sources">
              <For each={sources()}>
                {(source) => (
                  <div class="tia-row">
                    <span class="tia-grow truncate" title={source}>
                      {source}
                    </span>
                    <ctx.ui.Tooltip value={ctx.t("docs.sources.remove")}>
                      <ctx.ui.IconButton icon="close" size="small" label={ctx.t("docs.sources.remove")} disabled={busy() || !settings()} onClick={() => withSources(sources().filter((item) => item !== source))} />
                    </ctx.ui.Tooltip>
                  </div>
                )}
              </For>
            </div>
          </div>
        </ctx.ui.SettingsRow>
        <Show when={docs.latest && documents().length === 0}>
          <ctx.ui.SettingsRow title={ctx.t("docs.empty")} />
        </Show>
        <Show when={documents().length > 0}>
          <ctx.ui.SettingsRow title={ctx.t("docs.indexed")}>
            <div style={{ overflow: "auto", width: "clamp(260px, 40vw, 440px)" }}>
              <table class="tia-table" data-testid="tia-doc-documents">
                <thead>
                  <tr>
                    <th>{ctx.t("docs.table.source")}</th>
                    <th>{ctx.t("docs.table.pages")}</th>
                    <th>{ctx.t("docs.table.chunks")}</th>
                    <th>{ctx.t("docs.table.indexed")}</th>
                  </tr>
                </thead>
                <tbody>
                  <For each={documents()}>
                    {(document) => (
                      <tr>
                        <td title={document.source}>{document.title || baseName(document.source)}</td>
                        <td class="tia-muted">{document.pages}</td>
                        <td class="tia-muted">{document.chunks}</td>
                        <td class="tia-faint">{new Date(document.indexedAt).toLocaleString(ctx.locale.locale())}</td>
                      </tr>
                    )}
                  </For>
                </tbody>
              </table>
            </div>
          </ctx.ui.SettingsRow>
        </Show>
      </ctx.ui.SettingsSection>

      <ctx.ui.SettingsSection footer={<Outcome part="search" />}>
        <ctx.ui.SettingsRow id="tia-docs-search" title={ctx.t("docs.search.title")}>
          <div class="tia-stack" style={{ width: "clamp(240px, 38vw, 420px)" }}>
            <div class="tia-stack">
              <ctx.ui.TextInput
                type="search"
                label={ctx.t("docs.search.placeholder")}
                placeholder={ctx.t("docs.search.placeholder")}
                value={query()}
                onInput={setQuery}
                onSubmit={() => void search()}
                disabled={busy()}
              />
              <div class="tia-row" style={{ "justify-content": "flex-end" }}>
              <ctx.ui.Button size="small" variant="contrast" disabled={busy() || !query().trim()} onClick={() => void search()}>
                {ctx.t("docs.search.button")}
              </ctx.ui.Button>
              </div>
            </div>
            <div class="tia-stack" style={{ gap: "6px" }} data-testid="tia-doc-hits">
              <For each={hits()}>
                {(hit) => (
                  <div class="tia-stack" style={{ gap: "2px" }}>
                    <div class="tia-row">
                      <span class="tia-grow truncate" title={hit.title}>
                        {hit.title || baseName(hit.source)}
                      </span>
                      <span class="tia-faint">{ctx.t("docs.search.result", { page: hit.page, relevance: relevance(hit.distance) })}</span>
                    </div>
                    <div class="tia-note tia-small">{hit.text}</div>
                  </div>
                )}
              </For>
            </div>
            <Show when={hits()?.length === 0}>
              <span class="tia-small tia-muted">{ctx.t("docs.search.empty")}</span>
            </Show>
          </div>
        </ctx.ui.SettingsRow>
      </ctx.ui.SettingsSection>
    </ctx.ui.SettingsLayout>
  )
}
