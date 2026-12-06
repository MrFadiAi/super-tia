import { createSignal, onCleanup } from "solid-js"
import { createKeyed, type Context, type MountedSession, usePlugin } from "@opencode/plugin/gui"
import type { Status } from "@opencode/schema/supertia"
import { api, message, ready, unloaded } from "./api"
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
    },
    { equals: (previous, next) => previous === next },
  )

  const bound = () => status()?.binding

  const label = () => {
    const binding = bound()

    if (!binding) return ctx.t("bar.chipUnbound")

    return props.compact() ? ctx.t("bar.chip", { version: binding.tiaVersion }) : `${ctx.t("bar.chip", { version: binding.tiaVersion })} · ${binding.project}`
  }

  const title = () => {
    const binding = bound()

    if (failed()) return ctx.t("portal.failed", { message: failed() ?? "" })

    return binding ? ctx.t("bound.title", { version: binding.tiaVersion, project: binding.project }) : ctx.t("unbound.title")
  }

  return (
    <ctx.ui.Tooltip value={title()}>
      <button type="button" class="tia-bar" data-bound={!!bound()} data-testid="tia-bar" onClick={() => props.openPicker(ctx)}>
        <ctx.ui.Icon name={ctx.icons.tia} size="small" />
        <span class="truncate">{label()}</span>
      </button>
    </ctx.ui.Tooltip>
  )
}
