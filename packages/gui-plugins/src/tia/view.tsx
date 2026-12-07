import { lazy, Match, Suspense, Switch } from "solid-js"
import type { Context, MountedSession } from "@opencode/plugin/gui"
import type { StoredCode } from "./code-store"
import { usePlugin } from "@opencode/plugin/gui"
import type definition from "./index"

const Browser = lazy(() => import("./browser"))

const Rollout = lazy(() => import("./rollout"))

const Download = lazy(() => import("./download"))

const Code = lazy(() => import("./code"))

/** One tab of the TIA Portal panel: the browser, the roll-out or the batch download of the session on screen. */
export default function View(props: { tab: () => string; session: () => MountedSession; block: () => StoredCode | undefined; openPicker: (ctx: Context) => void }) {
  const ctx = usePlugin<typeof definition>()
  const openPicker = () => props.openPicker(ctx)
  const Fallback = () => <div class="tia-loading">{ctx.t("common.loading")}</div>

  return (
    <div class="tia-panel" data-testid="tia-panel" data-tab={props.tab()} data-scrollable>
      <Switch>
        <Match when={props.tab() === "rollout"}>
          <Suspense fallback={<Fallback />}>
            <Rollout session={props.session} />
          </Suspense>
        </Match>
        <Match when={props.tab() === "download"}>
          <Suspense fallback={<Fallback />}>
            <Download session={props.session} />
          </Suspense>
        </Match>
        <Match when={props.tab() === "code"}>
          <Suspense fallback={<Fallback />}>
            <Code session={props.session} block={props.block} />
          </Suspense>
        </Match>
        <Match when={true}>
          <Suspense fallback={<Fallback />}>
            <Browser session={props.session} openPicker={openPicker} />
          </Suspense>
        </Match>
      </Switch>
    </div>
  )
}
