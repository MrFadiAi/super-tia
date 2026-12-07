import { Show } from "solid-js"
import { showToast } from "@opencode/ui/toast"
import { createCopyFeedback } from "@opencode/session-ui/copy"
import { usePlugin } from "@opencode/plugin/gui"
import type { MountedSession } from "@opencode/plugin/gui"
import type definition from "./index"
import type { StoredCode } from "./code-store"

/**
 * The "See code" tab: the last code block the user opened with "See code" from the timeline of this session, wide,
 * with a copy button. The block lives in the plugin's window-local store (code-store.ts) — a fresh window shows the
 * empty state, since the layout restores the tab but the code never persists.
 */
export default function Code(props: { session: () => MountedSession; block: () => StoredCode | undefined }) {
  const ctx = usePlugin<typeof definition>()

  const copy = createCopyFeedback({
    write: ctx.system.copy,
    onError: () => showToast({ title: ctx.t("common.requestFailed") }),
  })

  const copyCode = () => {
    const current = props.block()

    if (current) copy.copy(current.code)
  }

  return (
    <div class="tia-code" data-testid="tia-code">
      <Show
        when={props.block()}
        fallback={<div class="tia-code-empty">{ctx.t("code.empty")}</div>}
        keyed
      >
        {(current) => (
          <>
            <div class="tia-code-head">
              <span class="tia-code-language">{current.language}</span>
              <span class="tia-code-spacer" />
              <ctx.ui.Button variant="contrast" onClick={copyCode}>
                {copy.copied() ? ctx.t("code.copied") : ctx.t("code.copy")}
              </ctx.ui.Button>
              <ctx.ui.Button variant="contrast" onClick={() => ctx.layout.close("tia:code", props.session())}>
                {ctx.t("code.close")}
              </ctx.ui.Button>
            </div>
            <div class="tia-code-body" data-scrollable>
              <ctx.ui.Code content={current.code} language={current.language} />
            </div>
          </>
        )}
      </Show>
    </div>
  )
}
