import { Option, Schema } from "effect"
import { For, Show } from "solid-js"
import type { PermissionRequest } from "@opencode/client/promise"
import { Button } from "@opencode/ui/button"
import { DockPrompt } from "@opencode/session-ui/dock-prompt"
import { Icon } from "@opencode/ui/icon"
import { useLanguage } from "@/runtime/i18n/language"
import type { PermissionDockDecision } from "./permission-machine"

const decodeToolInput = Schema.decodeUnknownOption(Schema.Record(Schema.String, Schema.Unknown))

const isString = Schema.is(Schema.String)

type TiaContextRow = { readonly label: string | undefined; readonly value: string }

export function SessionPermissionDock(props: {
  request: PermissionRequest
  responding: boolean
  onDecide: (response: PermissionDockDecision) => void
}) {
  const language = useLanguage()

  const toolDescription = () => {
    const key = `settings.permissions.tool.${props.request.action}.description`
    // SAFETY: an action without a curated description returns the key itself, which the check below detects.
    const value = language.t(key as Parameters<typeof language.t>[0])

    if (value === key) return ""

    return value
  }

  const decodedInput = () => Option.getOrUndefined(decodeToolInput(props.request.metadata?.input))

  const input = () =>
    Object.entries(decodedInput() ?? {}).map(([key, item]) => `${key}: ${isString(item) ? item : JSON.stringify(item)}`)

  // Super Tia's worker tools (the TIA Portal MCP server and the merge roll-out) carry their target in a few known
  // input fields: label those instead of the raw code dump. The raw list stays for every other shape, and secrets
  // (safetyToken, password) and content blobs never reach these rows.
  const contextRows = () => {
    const action = props.request.action
    const input = decodedInput()

    if (!input || !(action.startsWith("tia") || action.startsWith("merge_"))) return undefined

    const project = [input.projectPath, input.projectName, input.projectDirectory].filter(isString).at(0)
    const devices = Array.isArray(input.plcDevices) ? input.plcDevices.filter(isString).join(", ") : undefined
    const plc = [input.plcName, devices, input.deviceName].filter(isString).at(0)
    const objects = [input.blockPath, input.screenName, input.typeName, input.groupPath].filter(isString).at(0)
    const table = [input.tableName, input.name].filter(isString)
    const objectValue = objects ?? (table.length > 0 ? table.join(" / ") : undefined)
    const count = Array.isArray(input.operations) ? input.operations.length : 0

    const operation =
      input.confirm === true || input.yes === true
        ? language.t("notification.permission.operation.apply")
        : input.confirm === false || input.yes === false
          ? language.t("notification.permission.operation.preview")
          : isString(input.action) ? input.action : undefined

    const rows: TiaContextRow[] = []

    if (project) rows.push({ label: language.t("notification.permission.context.project"), value: project })

    if (plc) rows.push({ label: language.t("notification.permission.context.plc"), value: plc })

    if (objectValue || count > 0)
      rows.push({
        label: language.t("notification.permission.context.objects"),
        value: objectValue ?? language.plural("notification.permission.context.operations", count),
      })

    if (operation) rows.push({ label: language.t("notification.permission.context.operation"), value: operation })

    return rows.length > 0 ? rows : undefined
  }

  return (
    <DockPrompt
      kind="permission"
      header={
        <div data-slot="permission-row" data-variant="header">
          <span data-slot="permission-icon">
            <Icon name="warning" size="normal" />
          </span>
          <div data-slot="permission-header-title">{language.t("notification.permission.title")}</div>
        </div>
      }
      footer={
        <>
          <div />
          <div data-slot="permission-footer-actions">
            <Button variant="ghost" size="normal" onClick={() => props.onDecide("reject")} disabled={props.responding}>
              {language.t("ui.permission.deny")}
            </Button>
            <Show when={props.request.save?.length}>
              <Button
                variant="neutral"
                size="normal"
                onClick={() => props.onDecide("always")}
                disabled={props.responding}
              >
                {language.t("ui.permission.allowAlways")}
              </Button>
            </Show>
            <Show when={props.request.metadata?.required !== true}>
              <Button
                variant="neutral"
                size="normal"
                onClick={() => props.onDecide("session")}
                disabled={props.responding}
              >
                {language.t("ui.permission.allowSession")}
              </Button>
            </Show>
            <Button variant="submit" size="normal" onClick={() => props.onDecide("once")} disabled={props.responding}>
              {language.t("ui.permission.allowOnce")}
            </Button>
          </div>
        </>
      }
    >
      <div data-slot="permission-row">
        <span data-slot="permission-spacer" aria-hidden="true" />
        <Show when={toolDescription()} fallback={<code data-slot="permission-action">{props.request.action}</code>}>
          <div data-slot="permission-hint">{toolDescription()}</div>
        </Show>
      </div>

      <Show when={props.request.message}>
        {(message) => (
          <div data-slot="permission-row">
            <span data-slot="permission-spacer" aria-hidden="true" />
            <div data-slot="permission-hint">{message()}</div>
          </div>
        )}
      </Show>

      <Show when={contextRows()}>
        {(rows) => (
          <div data-slot="permission-row">
            <span data-slot="permission-spacer" aria-hidden="true" />
            {/* Scrolls rather than truncates: the user approves these arguments, so all of them must be reachable */}
            <div data-slot="permission-input" data-scrollable>
              <For each={rows()}>
                {(row) => (
                  <div class="flex items-baseline gap-2">
                    <span class="text-13-regular text-text-weak shrink-0">{row.label}</span>
                    <code class="text-text-base break-all">{row.value}</code>
                  </div>
                )}
              </For>
            </div>
          </div>
        )}
      </Show>

      <Show when={!contextRows() && input().length > 0}>
        <div data-slot="permission-row">
          <span data-slot="permission-spacer" aria-hidden="true" />
          {/* Scrolls rather than truncates: the user approves these arguments, so all of them must be reachable */}
          <div data-slot="permission-input" data-scrollable>
            <For each={input()}>{(line) => <code class="text-text-weak break-all">{line}</code>}</For>
          </div>
        </div>
      </Show>

      <Show when={props.request.resources.length > 0}>
        <div data-slot="permission-row">
          <span data-slot="permission-spacer" aria-hidden="true" />
          <div data-slot="permission-patterns">
            <For each={props.request.resources}>
              {(pattern) => <code class="text-text-base break-all">{pattern}</code>}
            </For>
          </div>
        </div>
      </Show>
    </DockPrompt>
  )
}
