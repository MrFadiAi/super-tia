import { lazy, onCleanup, Suspense } from "solid-js"
import { CodeBlockAction, Command, createKeyed, type IconName, MenuItem, Panel, type PanelTab, SettingsPage, Slot, Style, type Plugin, TitlebarItem } from "@opencode/plugin/gui"
import { BuiltinSlot, onIdle } from "@opencode/plugin/gui/builtin"
import { api, ready } from "./api"
import { createBlockStore } from "./code-store"
import { openPicker } from "./picker"
import { target } from "./state"
import type definition from "./index"
import styles from "./tia.css?inline"

/**
 * Super Tia's TIA Portal plugin: a side panel (the TIA Portal browser, the roll-out and the batch download), a chip in
 * the session header with the session's TIA Portal project, the TIA Portal section of the left menu, a button in the
 * top bar, two settings pages, and the commands that open them. The project picker opens by itself when the app starts.
 * The screens read and act through Super Tia's RPC on the session's server.
 */
const setup: Plugin.Setup<typeof definition> = (ctx) => {
  const View = lazy(() => import("./view"))
  const Bar = lazy(() => import("./bar"))
  const Settings = lazy(() => import("./settings"))
  const Docs = lazy(() => import("./docs"))
  const Nav = lazy(() => import("./nav"))
  // The chip sits in every session's header and the panel in many: compile them while the app idles.
  onCleanup(onIdle(() => void Bar.preload()))
  onCleanup(onIdle(() => void View.preload()))
  onCleanup(onIdle(() => void Settings.preload()))
  onCleanup(onIdle(() => void Docs.preload()))
  onCleanup(onIdle(() => void Nav.preload()))

  const layout = ctx.layout
  // The settings pages show the server a session is on, else the app's own.
  const server = () => target(ctx)

  ctx.add(SettingsPage, {
    id: "tia",
    icon: ctx.icons.tia,
    get title() {
      return ctx.t("settings.title")
    },
    get entries() {
      return [
        { id: "tia", title: ctx.t("settings.status.title"), description: ctx.t("settings.status.description"), keywords: "worker mcp tia portal" },
        { id: "tia-start", title: ctx.t("settings.start.picker"), description: ctx.t("settings.start.picker.help"), keywords: "start launch picker project open automatically" },
        { id: "tia-approve", title: ctx.t("settings.status.approve"), description: ctx.t("settings.status.approve.help"), keywords: "trust allowlist openness security question always" },
        { id: "tia-doctor", title: ctx.t("settings.status.doctor"), description: ctx.t("settings.status.doctor.help"), keywords: "check computer diagnose runtime" },
        { id: "tia-defaults", title: ctx.t("defaults.title"), description: ctx.t("defaults.version.help"), keywords: "version 16 18 21 languages scl stl" },
        { id: "tia-rules", title: ctx.t("rules.title"), description: ctx.t("rules.description"), keywords: "instructions custom mandatory prompt" },
        { id: "tia-presets", title: ctx.t("presets.title"), description: ctx.t("presets.description"), keywords: "mcp oaphub z.ai search fetch uploader token" },
        { id: "tia-glm", title: ctx.t("glm.title"), description: ctx.t("glm.description"), keywords: "z.ai zhipu glm model provider thinking" },
        { id: "tia-import", title: ctx.t("import.title"), description: ctx.t("import.description"), keywords: "tia agent migrate settings token key rules" },
      ]
    },
    render: () => (
      <Suspense fallback={null}>
        <Settings server={server} />
      </Suspense>
    ),
  })
  ctx.add(SettingsPage, {
    id: "tia-docs",
    icon: "file-document",
    get title() {
      return ctx.t("docs.title")
    },
    get entries() {
      return [
        { id: "tia-docs", title: ctx.t("docs.title"), description: ctx.t("docs.description"), keywords: "documentation manual search index embeddings" },
        { id: "tia-docs-embedding", title: ctx.t("docs.embedding.title"), description: ctx.t("docs.embedding.description"), keywords: "ollama openai vector offline semantic" },
        { id: "tia-docs-sources", title: ctx.t("docs.sources.title"), description: ctx.t("docs.sources.description"), keywords: "pdf folder files index" },
      ]
    },
    render: () => (
      <Suspense fallback={null}>
        <Docs server={server} />
      </Suspense>
    ),
  })

  // The three tabs of the panel, the same objects while nothing changes, with titles that follow the language.
  const portal: PanelTab = {
    id: "portal",
    fallback: true,
    get title() {
      return ctx.t("panel.portal")
    },
  }

  const rollout: PanelTab = {
    id: "rollout",
    get title() {
      return ctx.t("panel.rollout")
    },
  }

  const download: PanelTab = {
    id: "download",
    get title() {
      return ctx.t("panel.download")
    },
  }

  // "See code": the button on TIA-flavored code blocks of the timeline. The clicked block lands in the store below
  // (window-local memory under the session key, replaced per session, never persisted), and the code tab opens wide
  // beside the chat. The layout stores the tab itself; the store never does.
  const shownCode = createBlockStore()

  ctx.add(CodeBlockAction, {
    id: "see-code",
    languages: ["scl", "stl", "xml", "yml", "yaml"],
    icon: "code-lines",
    get title() {
      return ctx.t("code.see")
    },
    run: (input) => {
      const session = input.session ?? ctx.sessions.current()

      if (!session) return
      shownCode.put(session.key, { code: input.code, language: input.language })
      layout.open("tia:code", session, { tab: "select", background: true })
    },
  })

  const code: PanelTab = {
    id: "code",
    get title() {
      return ctx.t("code.tab")
    },
  }

  const tabs = [portal, rollout, download, code]

  ctx.add(Panel, {
    id: "tia",
    region: "side",
    mobile: {
      get title() {
        return ctx.t("panel.portal")
      },
      order: 90,
      kind: "tab",
      icon: ctx.icons.tia,
    },
    list: (input) => tabs.filter((tab) => input.open.includes(tab.id)),
    render: (props) => (
      <Suspense fallback={<div class="tia-loading">{ctx.t("common.loading")}</div>}>
        <View
          tab={() => props.tab.id}
          session={() => props.session}
          block={() => shownCode.get(props.session.key)}
          openPicker={openPicker}
        />
      </Suspense>
    ),
  })

  // The session header shows the session's TIA Portal project; Home and drafts have no header of a session.
  ctx.add(Slot, {
    at: "session.header",
    render: (input) => (
      <Suspense fallback={null}>
        <Bar session={() => input.session} compact={() => input.compact} openPicker={openPicker} />
      </Suspense>
    ),
  })

  // The TIA Portal section of the left menu: the column beside the sessions of Home, and the sidebar of a layout
  // with the tabs at the side.
  const nav = (home: boolean) => (
    <Suspense fallback={null}>
      <Nav home={home} />
    </Suspense>
  )

  ctx.add(BuiltinSlot, { at: "home.sidebar", render: () => nav(true) })
  ctx.add(BuiltinSlot, { at: "navigation.sidebar", render: () => nav(false) })

  // The mark of Super Tia in the top bar, on every screen: one click to the project picker.
  ctx.add(TitlebarItem, () => ({ id: "tia", label: ctx.t("nav.open"), icon: ctx.icons.tia, run: () => void openPicker(ctx) }))

  // Every piece of work begins with a project, so the picker opens by itself when the app starts — but only when
  // nothing is remembered: a remembered binding (connect once) means the app is already connected to a project,
  // and a forgotten one means the user said so. Once per start, once the server is connected and its TIA plugin
  // loaded (calls made earlier fail).
  let started = false
  createKeyed(
    () => {
      const server = target(ctx)

      return server?.connected ? server.id : undefined
    },
    () => {
      const server = target(ctx)

      if (started || !server || !ctx.stores.start.value?.picker) return
      started = true

      // A server that just started loads its plugins in the background: the picker opens once the TIA one answers,
      // and stays closed when a binding is remembered (connect once, disconnect on request).
      void ready(server, undefined)
        .then(async () => {
          const known = await api(server, undefined).status()

          return known?.binding != null
        })
        .then((remembered) => {
          if (!remembered) openPicker(ctx)
        })
        .catch(() => openPicker(ctx))
    },
  )

  /** Opens a tab of the panel for the session on screen; false when there is none. */
  const open = (tab: PanelTab) => {
    const session = ctx.sessions.current()

    if (!session) return false
    layout.open(`tia:${tab.id}`, session, { tab: "select", background: true })

    return true
  }

  const onSession = () => !!ctx.sessions.current()

  // The + menu of the side region lists the three tabs; `opened` follows the strip, so the launcher leaves out what is open.
  const item = (tab: PanelTab, icon: IconName, order: number): MenuItem => ({
    id: `open-${tab.id}`,
    menu: "session.panel",
    order,
    icon,
    get title() {
      return tab.title
    },
    get opened() {
      const session = ctx.sessions.current()

      return !!session && layout.state(`tia:${tab.id}`, session) !== "closed"
    },
    run: () => void open(tab),
  })

  ctx.add(MenuItem, item(portal, ctx.icons.tia, 10))
  ctx.add(MenuItem, item(rollout, "repeat", 11))
  ctx.add(MenuItem, item(download, "cloud-upload", 12))

  const group = ctx.t("cmd.group")
  ctx.add(Command, (): Command => ({
    id: "open",
    title: ctx.t("cmd.panel"),
    group,
    section: "session",
    keywords: "tia portal panel browser blocks tags hardware hmi plc",
    enabled: onSession(),
    run: () => void open(portal),
  }))
  ctx.add(Command, (): Command => ({
    id: "rollout",
    title: ctx.t("cmd.rollout"),
    group,
    section: "session",
    keywords: "tiamerge copy plc software group roll out",
    enabled: onSession(),
    run: () => void open(rollout),
  }))
  ctx.add(Command, (): Command => ({
    id: "download",
    title: ctx.t("cmd.download"),
    group,
    section: "session",
    keywords: "plc download batch push transfer",
    enabled: onSession(),
    run: () => void open(download),
  }))
  ctx.add(Command, () => ({
    id: "scan",
    title: ctx.t("cmd.scan"),
    group,
    keywords: "bind project scan open devices focus",
    enabled: !!server(),
    run: () => void openPicker(ctx),
  }))
  ctx.add(Command, () => ({ id: "settings", title: ctx.t("cmd.settings"), group, keywords: "worker version languages rules presets import", run: () => layout.settings("tia") }))
  ctx.add(Command, () => ({ id: "docs", title: ctx.t("cmd.docs"), group, keywords: "documentation manual index embeddings search", run: () => layout.settings("tia-docs") }))
  ctx.add(Command, () => ({
    id: "approve",
    title: ctx.t("cmd.approve"),
    group,
    keywords: "trust allowlist openness security question always",
    run: () => layout.settings("tia"),
  }))

  ctx.add(Style, styles)
}

export default setup
