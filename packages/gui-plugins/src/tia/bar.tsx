import { createSignal, onCleanup, Show } from "solid-js"
import { createKeyed, type Context, type MountedSession, usePlugin } from "@opencode/plugin/gui"
import type { Status } from "@opencode/schema/supertia"
import { api, message, ready, unloaded } from "./api"
import { busyRowsOf, type BusyRow } from "./busy"
import { focusText } from "./focus"
import type definition from "./index"

/**
 * The session's TIA Portal project in the timeline title row: a chip with the TIA Portal version and the project. A
 * click opens the project picker, to choose or change the project; unbinding is in the TIA Portal panel. A session
 * bound to no project shows the chip without them. In the compact form (the title needs the room) the chip keeps
 * the version alone.
 */
export default function Bar(props: { session: () => MountedSession; compact: () => boolean; openPicker: (ctx: Context) => void }) {
  const ctx = usePlugin<typeof definition>()
  const [status, setStatus] = createSignal<Status | undefined>()
  const [failed, setFailed] = createSignal<string | undefined>()
  const [busy, setBusy] = createSignal<readonly BusyRow[]>([])

  // Read for each session the row shows; a change of the settings or of a binding in this workspace is read again.
  createKeyed(
    () => props.session().key,
    () => {
      const session = props.session()
      const controller = new AbortController()
      onCleanup(() => controller.abort())
      const call = api(session.server, session.location?.directory, controller.signal)
      let waited = false
      let listening = false

      const listen = () => {
        // The subscription waits until the plugin answers: a server that is still loading its
        // plugins answers every listen with "rpc.unavailable", and the client would reconnect in
        // a hot loop (hundreds of 400s a second) that starves the very load it waits for.
        if (listening) return
        listening = true
        onCleanup(call.changes(() => void read()))
      }

      const read = () =>
        call.status(session.id).then((value) => {
          setStatus(value)
          listen()
        }, (cause: unknown) => {
          // A session shown while the server still loads its plugins is read again once the TIA one answers.
          if (!unloaded(cause) || waited) return setFailed(message(cause))
          waited = true
          void ready(session.server, session.location?.directory).then(() => void read())
        })

      void read()

      // The A1 busy chain, made visible: poll the worker's busy state modestly while the row is shown,
      // so a chat can see that another chat's long call holds the worker (the extract incident). The
      // worker_status call is host-local — it never touches TIA Portal and never takes the busy gate.
      const tick = () => {
        void call.tool("worker_status").then(
          (answer) => setBusy(busyRowsOf(answer.text)),
          () => setBusy([]),
        )
      }

      tick()
      const poll = setInterval(tick, 4000)
      onCleanup(() => clearInterval(poll))
    },
    { equals: (previous, next) => previous === next },
  )

  const bound = () => status()?.binding

  const label = () => {
    const binding = bound()

    if (!binding) return ctx.t("bar.chipUnbound")

    if (props.compact()) return ctx.t("bar.chip", { version: binding.tiaVersion })
    const base = `${ctx.t("bar.chip", { version: binding.tiaVersion })} · ${binding.project}`
    // The focused devices ride the chip, so a device-scoped chat is distinguishable from a
    // project-only one at a glance (the lift incident: the two looked identical).
    const focus = focusText(binding)

    return focus ? `${base}${ctx.t("bar.focusSuffix", { devices: focus })}` : base
  }

  const busyLabel = () =>
    busy()
      .map((row) => {
        const waiting = row.waiting > 0 ? ctx.t("bar.busyWaiting", { count: String(row.waiting) }) : ""

        return ctx.t("bar.busy", { version: String(row.version), method: row.method }) + waiting
      })
      .join(" · ")

  const title = () => {
    const binding = bound()

    if (failed()) return ctx.t("portal.failed", { message: failed() ?? "" })

    const base = binding
      ? ctx.t("bound.title", { version: String(binding.tiaVersion), project: binding.project })
      : ctx.t("unbound.title")

    const busyText = busy()

    if (busyText.length === 0) return base

    return base + "\n" + busyText.map((row) => ctx.t("bar.busyTitle", { version: String(row.version), method: row.method, seconds: String(row.seconds), count: String(row.waiting) })).join("\n")
  }

  return (
    <ctx.ui.Tooltip value={title()}>
      <button type="button" class="tia-bar" data-bound={!!bound()} data-testid="tia-bar" onClick={() => props.openPicker(ctx)}>
        <ctx.ui.Icon name={ctx.icons.tia} size="small" />
        <span class="truncate">{label()}</span>
        <Show when={busy().length > 0}>
          <span class="tia-bar-busy truncate">{busyLabel()}</span>
        </Show>
      </button>
    </ctx.ui.Tooltip>
  )
}
