import { For } from "solid-js"
import type { IconName } from "@opencode/plugin/gui"
import { usePlugin } from "@opencode/plugin/gui"
import type definition from "./index"
import { openPicker, openTab } from "./picker"
import { target } from "./state"
import type { Tab } from "./tabs"

/** One row of the section: an icon and a label, as the app's own sidebar buttons look. */
function Row(props: { icon: IconName; label: string; run: () => void; disabled?: boolean; name: string }) {
  const ctx = usePlugin<typeof definition>()

  return (
    <button
      type="button"
      class="tia-nav-row"
      data-titlebar-tab-action
      data-testid={`tia-nav-${props.name}`}
      aria-label={props.label}
      disabled={props.disabled}
      onClick={() => props.run()}
    >
      <ctx.ui.Icon name={props.icon} size="small" />
      <span class="min-w-0 truncate">{props.label}</span>
    </button>
  )
}

/**
 * The TIA Portal section of the app's left menu: the column beside the sessions of Home, and the sidebar of a layout
 * with the tabs at the side. It is the way into everything of TIA Agent and TiaMerge: the project, the panel, the
 * roll-out, the batch download, the manuals and the settings of TIA Portal. Where there is no session on screen, the
 * three of the panel start with the project picker: the chat it starts gets the tab.
 */
export default function Nav(props: { home?: boolean }) {
  const ctx = usePlugin<typeof definition>()

  const tabs: { tab: Tab; icon: IconName; label: string }[] = [
    { tab: "portal", icon: "code-lines", label: ctx.t("nav.portal") },
    { tab: "rollout", icon: "repeat", label: ctx.t("panel.rollout") },
    { tab: "download", icon: "cloud-upload", label: ctx.t("panel.download") },
  ]

  return (
    <div class="tia-nav" classList={{ "tia-nav-home": !!props.home }} data-testid="tia-nav">
      <div class="tia-nav-title">{ctx.t("nav.title")}</div>
      <Row
        icon={ctx.icons.tia}
        name="open"
        label={ctx.t("nav.open")}
        disabled={!target(ctx)}
        run={() => void openPicker(ctx)}
      />
      <For each={tabs}>
        {(item) => <Row icon={item.icon} name={item.tab} label={item.label} disabled={!target(ctx)} run={() => openTab(ctx, item.tab)} />}
      </For>
      <Row icon="file-document" name="docs" label={ctx.t("nav.docs")} run={() => ctx.layout.settings("tia-docs")} />
      <Row icon="settings-gear" name="settings" label={ctx.t("nav.settings")} run={() => ctx.layout.settings("tia")} />
    </div>
  )
}
