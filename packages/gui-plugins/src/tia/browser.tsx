import { createSignal, For, Match, Show, Switch } from "solid-js"
import type { Types } from "effect"
import { createLatest, usePlugin, type MountedSession } from "@opencode/plugin/gui"
import type { Binding } from "@opencode/schema/supertia"
import { uuid } from "@opencode/util/uuid"
import { api, type Args, type Plc, type ProjectStatus } from "./api"
import type definition from "./index"
import { Blocks, Hardware, Hmi, Tags } from "./lists"
import { Failed, Heading } from "./parts"
import { caller, read, useStatus, type Call } from "./state"

type Section = "project" | "blocks" | "tags" | "hardware" | "hmi"

const SECTIONS: readonly Section[] = ["project", "blocks", "tags", "hardware", "hmi"]

/** A node of the project tree, as `browse_project_tree` gives it; `details.Path` is where it sits. */
type Node = { name: string; nodeType: string; details?: Record<string, string> }

/** The node types that hold other nodes: never sent to the chat themselves. */
const FOLDERS: readonly string[] = ["Device", "PlcSoftware", "SoftwareUnit", "BlockFolder", "TagTableFolder", "TypeFolder", "SystemBlockFolder"]

/**
 * The TIA Portal panel of a session: what the session is bound to, and five sections to look into the project:
 * Project (its PLCs and its tree), Blocks, Tags, Hardware and HMI. Every section reads the bound project through
 * the worker and offers what it shows to the chat.
 */
export default function Browser(props: { session: () => MountedSession; openPicker: () => void }) {
  const ctx = usePlugin<typeof definition>()
  const status = useStatus(props.session)
  const call = caller(props.session)
  const [section, setSection] = createSignal<Section>("project")
  const [plc, setPlc] = createSignal<string>()

  const binding = () => status.latest()?.binding

  // The PLCs of the bound project, read again when the session or its project changes.
  const plcs = createLatest(
    () => (binding() ? `${props.session().key}\n${binding()!.project}\n${binding()!.tiaVersion}` : undefined),
    (_key, signal) => read<Plc[]>(call("list_plcs", {}, { signal })),
  )

  const firstPlc = () => plcs.latest?.[0]?.deviceName

  const unbind = () => {
    const session = props.session()
    // forget: the binding the app remembers goes too, so the panel, the chip and a new session all let go of
    // the project (with only the session key cleared, status would keep answering with the remembered one).
    void api(session.server, session.location?.directory)
      .binding(session.id, null, true)
      .then(
        () => status.refresh(),
        (cause) => ctx.toast.show({ title: ctx.t("common.failed"), description: String(cause), variant: "error" }),
      )
  }

  const shared = { call, binding, plcs: () => plcs.latest, plc, setPlc, firstPlc }

  return (
    <div class="tia-stack" data-testid="tia-browser">
      <div class="tia-row">
        <ctx.ui.Icon name={ctx.icons.tia} size="normal" />
        <div class="tia-stack" style={{ gap: "0" }}>
          <Show when={binding()} fallback={<span class="tia-small">{ctx.t("portal.notBound")}</span>}>
            {(current) => (
              <>
                <span class="tia-title truncate">{current().project}</span>
                <span class="tia-small tia-muted">
                  TIA Portal V{current().tiaVersion}
                  <Show when={current().plcDevices?.length}> · {current().plcDevices!.join(", ")}</Show>
                </span>
              </>
            )}
          </Show>
        </div>
        <ctx.ui.Tooltip value={ctx.t("common.refresh")}>
          <ctx.ui.IconButton icon="refresh" label={ctx.t("common.refresh")} onClick={status.refresh} />
        </ctx.ui.Tooltip>
        <Show
          when={binding()}
          fallback={
            <ctx.ui.Button size="small" variant="contrast" onClick={props.openPicker} disabled={status.latest()?.worker.found === false}>
              {ctx.t("portal.bind")}
            </ctx.ui.Button>
          }
        >
          <ctx.ui.Menu
            label={ctx.t("portal.changeBinding")}
            trigger="button"
            placement="bottom-end"
            items={[
              { label: ctx.t("bar.change"), icon: ctx.icons.tia, onSelect: props.openPicker },
              { type: "separator" },
              { label: ctx.t("portal.unbind"), icon: "close", onSelect: unbind },
            ]}
          />
        </Show>
      </div>
      <Show when={status.latest()?.worker.found === false}>
        <p class="tia-error tia-small" role="alert">
          {ctx.t("picker.noWorker")}
        </p>
      </Show>
      <Show when={status.latest()?.server && status.latest()?.server?.status !== "connected"}>
        <p class="tia-warning tia-small" role="alert">
          {ctx.t("settings.status.server")}: {status.latest()?.server?.error ?? status.latest()?.server?.status}
        </p>
      </Show>
      <Show when={binding()}>
        <div class="tia-tabs" role="tablist">
          <For each={SECTIONS}>
            {(name) => (
              <button type="button" role="tab" aria-selected={section() === name} class="tia-tab" onClick={() => setSection(name)}>
                {ctx.t(`portal.section.${name}`)}
              </button>
            )}
          </For>
        </div>
        <Failed error={status.error()} />
        <Switch>
          <Match when={section() === "blocks"}>
            <Blocks {...shared} />
          </Match>
          <Match when={section() === "tags"}>
            <Tags {...shared} />
          </Match>
          <Match when={section() === "hardware"}>
            <Hardware {...shared} />
          </Match>
          <Match when={section() === "hmi"}>
            <Hmi {...shared} />
          </Match>
          <Match when={true}>
            <Project call={call} binding={binding} plcs={() => plcs.latest} firstPlc={firstPlc} />
          </Match>
        </Switch>
      </Show>
    </div>
  )
}

/** The project section: its file and state, its PLCs, and its tree. */
function Project(props: { call: Call; binding: () => Binding | undefined | null; plcs: () => Plc[] | undefined; firstPlc: () => string | undefined }) {
  const ctx = usePlugin<typeof definition>()
  const [tree, setTree] = createSignal(false)
  const version = () => props.binding()?.tiaVersion

  const info = createLatest(
    () => version(),
    (tiaVersion, signal) => read<{ project?: ProjectStatus }>(props.call("get_project_status", { tiaVersion }, { signal })).then((answer) => answer.project),
  )

  return (
    <div class="tia-stack">
      <Heading>{ctx.t("portal.section.project")}</Heading>
      <dl class="tia-kv">
        <dt>{ctx.t("portal.project.path")}</dt>
        <dd>
          <Show when={info.latest?.path} fallback={<span class="tia-faint">{ctx.t("common.loading")}</span>}>
            {info.latest?.path}
          </Show>
        </dd>
        <dt>{ctx.t("picker.project")}</dt>
        <dd>
          <Show when={info.latest?.isModified !== undefined} fallback={<span class="tia-faint">…</span>}>
            <span class="tia-badge" data-tone={info.latest?.isModified ? "warning" : "success"}>
              {info.latest?.isModified ? ctx.t("portal.project.modified") : ctx.t("portal.project.saved")}
            </span>
          </Show>
        </dd>
      </dl>
      <Failed error={info.error} />
      <Heading>{ctx.t("portal.project.plcs")}</Heading>
      <Show when={props.plcs()} fallback={<div class="tia-faint">{ctx.t("common.loading")}</div>}>
        {(list) => (
          <Show when={list().length > 0} fallback={<span class="tia-muted tia-small">{ctx.t("portal.project.noPlcs")}</span>}>
            <div class="tia-list" data-testid="tia-plcs">
              <For each={list()}>
                {(item) => (
                  <div class="tia-row" style={{ padding: "4px 8px" }}>
                    <ctx.ui.Icon name="cube" size="small" />
                    <span class="tia-grow truncate" title={item.plcName !== item.deviceName ? item.plcName : item.deviceName}>
                      {item.deviceName}
                      <Show when={item.plcName !== item.deviceName}>
                        <span class="tia-muted"> ({item.plcName})</span>
                      </Show>
                    </span>
                    <span class="tia-faint">
                      {item.blockCount} · {item.tagTableCount}
                    </span>
                  </div>
                )}
              </For>
            </div>
          </Show>
        )}
      </Show>
      <button type="button" class="tia-chip" aria-pressed={tree()} onClick={() => setTree(!tree())}>
        {ctx.t("portal.tree")}
      </button>
      <Show when={tree()}>
        <Tree call={props.call} />
      </Show>
    </div>
  )
}

/** One page of the project tree, as `browse_project_tree` gives it. */
type Page = { nodes: Node[]; nextCursor?: string | null }

/** The most nodes one read of the tree takes, so that a huge PLC cannot hold the panel for long. */
const TREE_CAP = 4000

/**
 * Reads the tree page by page: `first` is the call's arguments, and every page after the first passes the cursor the
 * one before answered, until the worker has no more or `TREE_CAP` nodes are read.
 */
async function browse(call: Call, first: Args, signal: AbortSignal) {
  const nodes: Node[] = []
  let cursor: string | undefined

  do {
    const args: Types.Mutable<Args> = { ...first }

    if (cursor) args.cursor = cursor
    const page = await read<Page>(call("browse_project_tree", args, { signal }))

    nodes.push(...page.nodes)
    cursor = page.nextCursor ?? undefined
  } while (cursor && nodes.length < TREE_CAP && !signal.aborted)

  return nodes
}

/** The project tree: the root devices; what a device holds is read when it is opened. */
function Tree(props: { call: Call }) {
  const ctx = usePlugin<typeof definition>()

  const roots = createLatest(() => true, (_key, signal) => browse(props.call, { depth: 1, maxNodes: 200 }, signal))

  return (
    <div class="tia-stack" style={{ gap: "2px" }} data-testid="tia-tree">
      <Failed error={roots.error} />
      <Show when={!roots.loading && !roots.latest}>
        <span class="tia-faint">{ctx.t("common.loading")}</span>
      </Show>
      <For each={roots.latest ?? []}>{(node) => <NodeView node={node} call={props.call} />}</For>
    </div>
  )
}

/** A device of the tree: opened, it shows everything under it, each line indented by its depth under the device. */
function NodeView(props: { node: Node; call: Call }) {
  const ctx = usePlugin<typeof definition>()
  const [open, setOpen] = createSignal(false)
  const path = () => props.node.details?.Path ?? props.node.name

  // The worker tells the tree flat and in order from the device on. A device and its PLC software share a path, so
  // the device itself is left out and the depth is counted from the path; the PLC software is the first level.
  const kids = createLatest(
    () => (open() ? path() : undefined),
    async (start, signal) => {
      const nodes = (await browse(props.call, { depth: 6, startPath: start, maxNodes: 500 }, signal)).filter(
        (node) => node.details?.Path !== start || node.nodeType !== "Device",
      )

      const base = start.split("/").length

      return nodes.map((node) => ({ node, level: (node.details?.Path ?? start).split("/").length - base + 1 }))
    },
  )

  /** Puts a note of an object in the chat: the agent reads it by its path in the tree. */
  const send = (node: Node) => {
    const screen = ctx.screen.current()

    if (!screen) return
    screen.composer.attach({
      type: "note",
      origin: ctx.id,
      commentID: uuid(),
      label: node.name,
      title: node.name,
      subtitle: ctx.t("panel.portal"),
      icon: ctx.icons.tia,
      subject: `${ctx.t("portal.tree")} ${node.details?.Path ?? node.name}`,
      comment: "",
    })
    screen.composer.focus()
  }

  return (
    <div>
      <div class="tia-row" style={{ gap: "4px", "min-height": "22px" }}>
        <button type="button" class="tia-faint" aria-expanded={open()} aria-label={props.node.name} onClick={() => setOpen(!open())} style={{ padding: "0", border: "0", background: "transparent", cursor: "pointer", width: "14px" }}>
          {open() ? "▾" : "▸"}
        </button>
        <span class="tia-grow truncate" title={path()}>
          {props.node.name}
        </span>
        <span class="tia-faint">{props.node.nodeType}</span>
      </div>
      <Show when={open()}>
        <Failed error={kids.error} />
        <Show when={kids.loading}>
          <span class="tia-faint" style={{ "margin-left": "18px" }}>
            {ctx.t("common.loading")}
          </span>
        </Show>
        <div class="tia-stack" style={{ gap: "2px", "margin-bottom": "4px" }} data-testid="tia-tree-nodes">
          <For each={kids.latest ?? []}>
            {({ node, level }) => (
              <div class="tia-row" style={{ gap: "4px", "min-height": "20px", "margin-left": `${level * 12}px` }}>
                <span class="tia-grow truncate" title={node.details?.Path}>
                  {node.name}
                </span>
                <span class="tia-faint">{node.nodeType}</span>
                <Show when={!FOLDERS.includes(node.nodeType)}>
                  <ctx.ui.Tooltip value={ctx.t("portal.blocks.send")}>
                    <ctx.ui.IconButton icon="comment" size="small" label={ctx.t("portal.blocks.send")} onClick={() => send(node)} />
                  </ctx.ui.Tooltip>
                </Show>
              </div>
            )}
          </For>
          <Show when={(kids.latest?.length ?? 0) >= TREE_CAP}>
            <span class="tia-faint">{ctx.t("portal.tree.more", { count: TREE_CAP })}</span>
          </Show>
        </div>
      </Show>
    </div>
  )
}
