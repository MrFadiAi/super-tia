import { Show } from "solid-js"
import type { JSX } from "solid-js"
import { usePlugin } from "@opencode/plugin/gui"
import { message } from "./api"
import type definition from "./index"

/** What TIA Portal or the worker said when a read failed; nothing when all went well. */
export function Failed(props: { error: unknown }) {
  const ctx = usePlugin<typeof definition>()

  return (
    <Show when={props.error !== undefined}>
      <p class="tia-error tia-small" role="alert">
        {ctx.t("portal.failed", { message: message(props.error) })}
      </p>
    </Show>
  )
}

/** The name of a section of the panel over its content. */
export function Heading(props: { children: JSX.Element }) {
  return <h3 class="tia-title">{props.children}</h3>
}
