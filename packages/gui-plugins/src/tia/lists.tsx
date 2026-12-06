import { createSignal, For, Show } from "solid-js"
import { createLatest, usePlugin } from "@opencode/plugin/gui"
import { uuid } from "@opencode/util/uuid"
import type { Binding } from "@opencode/schema/supertia"
import { type Block, type Plc, type TagTable } from "./api"
import type definition from "./index"
import { Failed, Heading } from "./parts"
import { read, type Call } from "./state"

/** What the sections share: the session's calls, its binding and the PLC that is picked. */
type Shared = {
  call: Call
  binding: () => Binding | undefined | null
  plcs: () => Plc[] | undefined
  plc: () => string | undefined
  setPlc: (name: string | undefined) => void
  firstPlc: () => string | undefined
}

/** What a screen of an HMI panel holds, as `browse_hmi_screens` lists it: an item with the tags it is bound to. */
type ScreenItem = { name: string; typeName: string; tagBindings: { propertyName?: string; tagName?: string }[] }

/** A hardware item: a device or a rack with what is in it. */
type Item = { name: string; typeIdentifier: string; positionNumber?: number; address?: string | null; items?: Item[] }

const CAP = 500

/** The PLC the section reads: the one that is picked, else the first of the project. */
const chosen = (props: Shared) => props.plc() ?? props.firstPlc()

/** The picker of a PLC above the Blocks, Tags and Hardware sections. */
function PlcPicker(props: Shared) {
  const ctx = usePlugin<typeof definition>()

  return (
    <ctx.ui.Select<string>
      label={ctx.t("portal.plc")}
      options={(props.plcs() ?? []).map((item) => ({
        value: item.deviceName,
        label: item.plcName !== item.deviceName ? `${item.deviceName} (${item.plcName})` : item.deviceName,
      }))}
      value={chosen(props)}
      onChange={props.setPlc}
      disabled={(props.plcs()?.length ?? 0) < 2}
    />
  )
}

/** What a section offers to the chat: a note that names the objects, with the text of an action in the composer. */
function offer(ctx: ReturnType<typeof usePlugin<typeof definition>>, subject: string, label: string, subtitle: string, text?: string) {
  const screen = ctx.screen.current()

  if (!screen) return
  screen.composer.attach({
    type: "note",
    origin: ctx.id,
    commentID: uuid(),
    label,
    title: label,
    subtitle,
    icon: ctx.icons.tia,
    subject,
    comment: "",
  })

  if (text) screen.composer.setText(text)
  screen.composer.focus()
}

/** The blocks of one PLC: pick blocks, then send them to the chat or ask something about them. */
export function Blocks(props: Shared) {
  const ctx = usePlugin<typeof definition>()
  const [picked, setPicked] = createSignal<readonly string[]>([])

  const blocks = createLatest(
    () => chosen(props),
    (plc, signal) => read<Block[]>(props.call("list_blocks", { plcName: plc }, { signal })),
  )

  const list = () => blocks.latest ?? []

  const toggle = (block: string) =>
    setPicked((current) => (current.includes(block) ? current.filter((item) => item !== block) : [...current, block]))

  /** The picked blocks of the PLC in the bound project: what a note about them says; undefined when there is none. */
  const about = () => {
    const binding = props.binding()
    const plc = chosen(props)

    if (!binding || !plc || picked().length === 0) return undefined

    return {
      subject: ctx.t("portal.blocks.subject", { names: picked().join(", "), plc, project: binding.project }),
      plc,
      names: picked().join(", "),
    }
  }

  const ask = (action: "explain" | "review" | "read") => {
    const current = about()

    if (!current) return
    offer(
      ctx,
      current.subject,
      ctx.t("portal.blocks.selected", { count: picked().length }),
      current.plc,
      ctx.t(`portal.blocks.${action}Prompt`, { plc: current.plc, names: current.names }),
    )
  }

  const send = () => {
    const current = about()

    if (!current) return
    offer(ctx, current.subject, ctx.t("portal.blocks.selected", { count: picked().length }), current.plc)
  }

  return (
    <div class="tia-stack" data-testid="tia-blocks">
      <Heading>{ctx.t("portal.section.blocks")}</Heading>
      <PlcPicker {...props} />
      <Failed error={blocks.error} />
      <Show when={!blocks.loading && list().length === 0}>
        <span class="tia-muted tia-small">{ctx.t("portal.blocks.empty")}</span>
      </Show>
      <Show when={list().length > 0}>
        <div class="tia-row tia-wrap">
          <span class="tia-small tia-muted tia-grow">{ctx.t("portal.blocks.count", { count: list().length })}</span>
          <ctx.ui.Button size="small" variant="ghost" onClick={send} disabled={picked().length === 0}>
            {ctx.t("portal.blocks.send")}
          </ctx.ui.Button>
          <ctx.ui.Button size="small" variant="ghost" onClick={() => ask("explain")} disabled={picked().length === 0}>
            {ctx.t("portal.blocks.explain")}
          </ctx.ui.Button>
          <ctx.ui.Button size="small" variant="ghost" onClick={() => ask("review")} disabled={picked().length === 0}>
            {ctx.t("portal.blocks.review")}
          </ctx.ui.Button>
          <ctx.ui.Button size="small" variant="ghost" onClick={() => ask("read")} disabled={picked().length === 0}>
            {ctx.t("portal.blocks.read")}
          </ctx.ui.Button>
        </div>
        <div class="tia-list" style={{ "max-height": "480px" }}>
          <For each={list().slice(0, CAP)}>
            {(block) => (
              <button
                type="button"
                role="checkbox"
                aria-checked={picked().includes(block.name)}
                class="tia-item"
                style={{ "justify-content": "flex-start" }}
                onClick={() => toggle(block.name)}
                title={block.path}
              >
                <span class="tia-grow truncate">
                  {block.name}
                  <Show when={block.number > 0}>
                    <span class="tia-faint"> {block.number}</span>
                  </Show>
                </span>
                <span class="tia-badge">{block.programmingLanguage}</span>
                <Show when={block.isConsistent === false}>
                  <span class="tia-badge" data-tone="danger">{ctx.t("portal.blocks.inconsistent")}</span>
                </Show>
                <Show when={block.isKnowHowProtected}>
                  <span class="tia-badge" data-tone="warning">{ctx.t("portal.blocks.protected")}</span>
                </Show>
                <Show when={block.isStale}>
                  <span class="tia-badge" data-tone="warning">{ctx.t("portal.blocks.stale")}</span>
                </Show>
              </button>
            )}
          </For>
        </div>
      </Show>
    </div>
  )
}

/** The tag tables of one PLC with every tag, to look a name or an address up and offer it to the chat. */
export function Tags(props: Shared) {
  const ctx = usePlugin<typeof definition>()
  const [filter, setFilter] = createSignal("")

  const tables = createLatest(
    () => chosen(props),
    (plc, signal) => read<TagTable[]>(props.call("list_tag_tables", { plcName: plc }, { signal })),
  )

  const rows = () => {
    const needle = filter().trim().toLowerCase()

    return (tables.latest ?? [])
      .flatMap((table) => table.tags.map((tag) => ({ ...tag, table: table.name })))
      .filter((tag) => !needle || `${tag.name} ${tag.comment ?? ""} ${tag.logicalAddress}`.toLowerCase().includes(needle))
      .slice(0, CAP)
  }

  const offer_ = (row: { name: string; table: string }) => {
    const binding = props.binding()

    if (!binding) return
    offer(
      ctx,
      `${ctx.t("portal.section.tags")}: ${row.name} (${ctx.t("portal.tags.in", { table: row.table })})`,
      row.name,
      row.table,
    )
  }

  return (
    <div class="tia-stack" data-testid="tia-tags">
      <Heading>{ctx.t("portal.section.tags")}</Heading>
      <PlcPicker {...props} />
      <Failed error={tables.error} />
      <Show when={tables.latest && tables.latest.length === 0}>
        <span class="tia-muted tia-small">{ctx.t("portal.tags.empty")}</span>
      </Show>
      <Show when={(tables.latest?.length ?? 0) > 0}>
        <div style={{ width: "min(100%, 320px)" }}>
          <ctx.ui.TextInput
            type="search"
            label={ctx.t("portal.tags.filter")}
            placeholder={ctx.t("portal.tags.filter")}
            value={filter()}
            onInput={setFilter}
          />
        </div>
        <span class="tia-faint">
          {ctx.t("portal.tags.found", { count: rows().length })}
          {rows().length === CAP ? ` (${CAP})` : ""}
        </span>
        <div style={{ overflow: "auto" }}>
          <table class="tia-table">
            <thead>
              <tr>
                <th>{ctx.t("portal.tags.name")}</th>
                <th>{ctx.t("portal.tags.type")}</th>
                <th>{ctx.t("portal.tags.address")}</th>
                <th>{ctx.t("portal.tags.comment")}</th>
                <th>{ctx.t("portal.tags.table")}</th>
              </tr>
            </thead>
            <tbody>
              <For each={rows()}>
                {(row) => (
                  <tr data-pickable="true" onClick={() => offer_(row)}>
                    <td>{row.name}</td>
                    <td class="tia-muted">{row.dataType}</td>
                    <td class="tia-mono">{row.logicalAddress}</td>
                    <td class="tia-muted">{row.comment ?? ""}</td>
                    <td class="tia-faint" title={row.table} style={{ "max-width": "140px", overflow: "hidden", "text-overflow": "ellipsis", "white-space": "nowrap" }}>
                    {row.table}
                  </td>
                  </tr>
                )}
              </For>
            </tbody>
          </table>
        </div>
      </Show>
    </div>
  )
}

/** The devices, their racks and modules, and the subnets of the project. */
export function Hardware(props: Shared) {
  const ctx = usePlugin<typeof definition>()

  const config = createLatest(
    () => chosen(props),
    (plc, signal) =>
      read<{ devices: Item[]; subnets: { name: string; typeIdentifier?: string; connectedNodeNames?: string[] }[] }>(
        props.call("read_hardware_config", { plcName: plc }, { signal }),
      ),
  )

  return (
    <div class="tia-stack" data-testid="tia-hardware">
      <Heading>{ctx.t("portal.hardware.title")}</Heading>
      <PlcPicker {...props} />
      <Failed error={config.error} />
      <Show when={config.latest && config.latest.devices.length === 0}>
        <span class="tia-muted tia-small">{ctx.t("portal.hardware.empty")}</span>
      </Show>
      <For each={config.latest?.devices ?? []}>
        {(device) => (
          <div class="tia-stack" style={{ gap: "2px" }}>
            <div class="tia-row">
              <ctx.ui.Icon name="cube" size="small" />
              <span class="tia-grow truncate">{device.name}</span>
              <span class="tia-badge">{short(device.typeIdentifier)}</span>
            </div>
            <Items items={device.items ?? []} depth={1} send={(item) => offer(ctx, `${ctx.t("portal.hardware.title")}: ${item} (${device.name})`, item, device.name)} />
          </div>
        )}
      </For>
      <Show when={(config.latest?.subnets.length ?? 0) > 0}>
        <div class="tia-faint">{config.latest!.subnets.map((subnet) => subnet.name).join(" · ")}</div>
      </Show>
    </div>
  )
}

/** The items of a device, each with what is in it, indented by its level. */
function Items(props: { items: Item[]; depth: number; send: (name: string) => void }) {
  return (
    <For each={props.items}>
      {(item) => (
        <div style={{ "margin-left": `${props.depth * 10}px` }}>
          <button type="button" class="tia-item" style={{ "justify-content": "flex-start", "text-align": "left" }} onClick={() => props.send(item.name)} title={item.typeIdentifier}>
            <span class="tia-grow truncate">
              {item.positionNumber ? <span class="tia-faint">{item.positionNumber}: </span> : null}
              {item.name}
            </span>
            <span class="tia-badge">{short(item.typeIdentifier)}</span>
            <Show when={item.address}>
              <span class="tia-mono">{item.address}</span>
            </Show>
          </button>
          <Items items={item.items ?? []} depth={props.depth + 1} send={props.send} />
        </div>
      )}
    </For>
  )
}

const short = (type: string | undefined) => (type ? type.slice(type.lastIndexOf("/") + 1) : "")

/** The Unified panels of the project with their screens; a screen's items go to the chat. */
export function Hmi(props: Shared) {
  const ctx = usePlugin<typeof definition>()
  const [screen, setScreen] = createSignal<{ device: string; screen: string }>()

  const devices = createLatest(
    () => true,
    (_key, signal) =>
      read<{ deviceName: string; typeIdentifier?: string; screens: { screenName: string; itemCount?: number }[] }[]>(
        props.call("browse_hmi_screens", { mode: "list" }, { signal }),
      ),
  )

  const current = () => screen()

  // The detail mode answers a list with one panel, whose `screens` holds the screen with its items.
  const detail = createLatest(
    () => (current() ? `${current()!.device}\n${current()!.screen}` : undefined),
    (key, signal) => {
      const [device, name] = key.split("\n")

      return read<{ screens: { items: ScreenItem[] }[] }[]>(
        props.call("browse_hmi_screens", { mode: "detail", deviceName: device, screenName: name }, { signal }),
      ).then((answer) => answer[0]?.screens[0]?.items ?? [])
    },
  )

  const offer_ = (item: { name: string; typeName: string }) => {
    const binding = props.binding()

    if (!binding || !current()) return
    offer(
      ctx,
      ctx.t("portal.hmi.subject", { screen: current()!.screen, panel: current()!.device, project: binding.project }),
      `${item.name} (${item.typeName})`,
      current()!.screen,
    )
  }

  return (
    <div class="tia-stack" data-testid="tia-hmi">
      <Heading>{ctx.t("portal.section.hmi")}</Heading>
      <Failed error={devices.error} />

      <Show when={devices.latest && devices.latest.length === 0}>
        <span class="tia-muted tia-small">{ctx.t("portal.hmi.empty")}</span>
      </Show>
      <For each={devices.latest ?? []}>
        {(device) => (
          <div class="tia-stack" style={{ gap: "2px" }}>
            <div class="tia-row">
              <ctx.ui.Icon name="monitor" size="small" />
              <span class="tia-grow truncate">{device.deviceName}</span>
              <span class="tia-faint">{ctx.t("portal.hmi.count", { count: device.screens.length })}</span>
            </div>
            <div class="tia-list">
              <For each={device.screens}>
                {(item) => (
                  <>
                    <button
                      type="button"
                      class="tia-item"
                      aria-selected={current()?.device === device.deviceName && current()?.screen === item.screenName}
                      aria-expanded={current()?.device === device.deviceName && current()?.screen === item.screenName}
                      onClick={() => setScreen(current()?.device === device.deviceName && current()?.screen === item.screenName ? undefined : { device: device.deviceName, screen: item.screenName })}
                    >
                      <span class="tia-grow truncate">{item.screenName}</span>
                      <Show when={item.itemCount !== undefined && item.itemCount !== null}>
                        <span class="tia-faint">{ctx.t("portal.hmi.items", { count: item.itemCount ?? 0 })}</span>
                      </Show>
                    </button>
                    <Show when={current()?.device === device.deviceName && current()?.screen === item.screenName}>
                      <Failed error={detail.error} />
                      <Show when={detail.loading}>
                        <span class="tia-faint" style={{ padding: "0 8px 4px 20px" }}>
                          {ctx.t("common.loading")}
                        </span>
                      </Show>
                      <div class="tia-list" style={{ "margin-bottom": "4px", "margin-left": "12px" }} data-testid="tia-hmi-items">
                        <For each={(detail.latest ?? []).slice(0, CAP)}>
                          {(screenItem) => (
                            <button type="button" class="tia-item" style={{ "justify-content": "flex-start", "text-align": "left" }} onClick={() => offer_(screenItem)}>
                              <span class="tia-grow truncate">{screenItem.name}</span>
                              <span class="tia-badge">{screenItem.typeName}</span>
                              <Show when={screenItem.tagBindings.length > 0}>
                                <span class="tia-faint">{screenItem.tagBindings.map((binding) => binding.tagName ?? "").join(", ")}</span>
                              </Show>
                            </button>
                          )}
                        </For>
                      </div>
                    </Show>
                  </>
                )}
              </For>
            </div>
          </div>
        )}
      </For>
    </div>
  )
}
