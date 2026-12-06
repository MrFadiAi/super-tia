import { createSignal, For, onCleanup, Show } from "solid-js"
import { usePlugin, type MountedSession } from "@opencode/plugin/gui"
import { message } from "./api"
import type definition from "./index"
import { Failed, Heading } from "./parts"
import { caller, read } from "./state"

/** What the worker says of one PLC: ready or not, and how its download went. */
type Result = {
  plcName: string
  mode: string
  ok: boolean
  message: string
  hasDownloadProvider?: boolean
  hasConfiguration?: boolean
  isConsistent?: boolean
  staleBlocks?: string[]
  compiledBlocks?: string[]
  valuesProtected?: number
  valuesRestored?: number
  valueNotes?: string | null
  routes?: string[]
  route?: string | null
  state?: string | null
  errorCount?: number
  warningCount?: number
  errors?: string[]
  warnings?: string[]
  prompts?: { phase?: string; type?: string; message?: string; answer?: string; applied?: boolean; why?: string }[]
}

/** What `download_plcs` answers: one result per PLC and the counts. */
type Summary = { mode: string; total: number; ok: number; failed: number; seconds: number; results: Result[] }

/**
 * Batch Download of a session: check that the PLCs are ready (nothing is written), tick the ones to update, then
 * download to them one after the other. Every PLC is asked for separately, so the panel can stop between two of
 * them and show what each one answered. Only after the user's yes.
 */
export default function Download(props: { session: () => MountedSession }) {
  const ctx = usePlugin<typeof definition>()
  const call = caller(props.session)
  const [results, setResults] = createSignal<Result[] | undefined>()
  const [picked, setPicked] = createSignal<readonly string[]>([])
  const [busy, setBusy] = createSignal(false)
  const [failed, setFailed] = createSignal<string | undefined>()
  const [receipts, setReceipts] = createSignal<readonly Result[]>([])
  const [current, setCurrent] = createSignal<string | undefined>()
  const [stop, setStop] = createSignal(false)
  let alive = true
  onCleanup(() => {
    alive = false
    setStop(true)
  })

  const toggle = (plc: string) =>
    setPicked((now) => (now.includes(plc) ? now.filter((name) => name !== plc) : [...now, plc]))

  const check = async () => {
    setBusy(true)
    setFailed(undefined)

    try {
      const summary = await read<Summary>(call("download_plcs", { confirm: false }))
      setResults(summary.results)
      setPicked(summary.results.filter((item) => item.ok).map((item) => item.plcName))
    } catch (cause) {
      setFailed(message(cause))
    } finally {
      setBusy(false)
    }
  }

  const download = async () => {
    const count = picked().length

    if (!(await ctx.dialogs.confirm({ title: ctx.t("download.confirm.title", { count }), description: ctx.t("download.confirm.text") }))) return
    setBusy(true)
    setStop(false)
    setReceipts([])
    setFailed(undefined)

    try {
      for (const plc of picked()) {
        if (stop() || !alive) break
        setCurrent(plc)
        const summary = await read<Summary>(call("download_plcs", { confirm: true, plcNames: plc }, { approve: true }))
        setReceipts((now) => [...now, ...summary.results])
      }
    } catch (cause) {
      setFailed(message(cause))
    } finally {
      setCurrent(undefined)
      setBusy(false)
    }
  }

  return (
    <div class="tia-stack" data-testid="tia-download">
      <div class="tia-row">
        <ctx.ui.Icon name="cloud-upload" size="normal" />
        <div class="tia-stack" style={{ gap: "0" }}>
          <span class="tia-title">{ctx.t("download.title")}</span>
          <span class="tia-small tia-muted">{ctx.t("download.description")}</span>
        </div>
        <Show when={busy()}>
          <ctx.ui.Loader size="small" />
        </Show>
      </div>
      <Failed error={failed()} />
      <div class="tia-row tia-wrap">
        <ctx.ui.Button variant="neutral" onClick={() => void check()} disabled={busy()} busy={busy() && !current()}>
          {ctx.t("download.check")}
        </ctx.ui.Button>
        <Show
          when={current()}
          fallback={
            <ctx.ui.Button variant="contrast" onClick={() => void download()} disabled={busy() || picked().length === 0}>
              {ctx.t("download.download", { count: picked().length })}
            </ctx.ui.Button>
          }
        >
          <ctx.ui.Button variant="neutral" onClick={() => setStop(true)}>
            {ctx.t("download.stop")}
          </ctx.ui.Button>
        </Show>
        <Show when={current()}>
          {(plc) => (
            <span class="tia-small tia-muted" role="status">
              {ctx.t("download.downloading", { plc: plc() })}
            </span>
          )}
        </Show>
      </div>
      <Show when={(results()?.length ?? 0) > 0}>
        <span class="tia-small tia-muted">
          {ctx.t(busy() && !current() ? "download.checking" : "download.checked", { count: results()!.length })}
        </span>
        <div class="tia-list">
          <For each={results() ?? []}>
            {(item) => (
              <div class="tia-row" style={{ padding: "4px 8px", "align-items": "flex-start" }}>
                <ctx.ui.Switch label={item.plcName} hideLabel checked={picked().includes(item.plcName)} onChange={() => toggle(item.plcName)} disabled={!item.ok || busy()} />
                <div class="tia-stack" style={{ gap: "0", "min-width": "0" }}>
                  <span class="truncate">{item.plcName}</span>
                  <span class="tia-small tia-muted">{item.message}</span>
                  <Show when={(item.staleBlocks?.length ?? 0) > 0}>
                    <span class="tia-badge" data-tone="warning" title={item.staleBlocks!.join(", ")} style={{ "max-width": "100%", overflow: "hidden", "text-overflow": "ellipsis", "white-space": "nowrap" }}>
                      {ctx.t("portal.blocks.inconsistent")}: {item.staleBlocks!.join(", ")}
                    </span>
                  </Show>
                </div>
                <span class="tia-badge" data-tone={item.ok ? "success" : "danger"}>
                  {item.ok ? ctx.t("download.ready") : ctx.t("download.notReady")}
                </span>
              </div>
            )}
          </For>
        </div>
      </Show>
      <Show when={results()?.length === 0}>
        <span class="tia-small tia-muted">{ctx.t("download.none")}</span>
      </Show>
      <Show when={receipts().length > 0}>
        <Heading>{ctx.t("download.result")}</Heading>
        <Show when={stop()}>
          <p class="tia-small tia-muted">{ctx.t("download.stopped")}</p>
        </Show>
        <dl class="tia-kv">
          <For each={receipts()}>
            {(item) => (
              <>
                <dt>{item.plcName}</dt>
                <dd>
                  {item.message}
                  <Show when={item.valuesProtected}>
                    {" "}
                    ({item.valuesProtected} → {item.valuesRestored})
                  </Show>
                  <Show when={(item.warnings?.length ?? 0) > 0}>
                    <div class="tia-warning">{item.warnings!.join(" · ")}</div>
                  </Show>
                  <Show when={(item.errors?.length ?? 0) > 0}>
                    <div class="tia-error">{item.errors!.join(" · ")}</div>
                  </Show>
                </dd>
              </>
            )}
          </For>
        </dl>
      </Show>
    </div>
  )
}
