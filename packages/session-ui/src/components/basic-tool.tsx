import { createEffect, createMemo, createSignal, For, Match, onCleanup, Show, Switch, type Accessor, type JSX } from "solid-js"
import { Option, Schema } from "effect"
import { useI18n } from "@opencode/ui/context/i18n"
import { Collapsible } from "@opencode/ui/collapsible"
import type { IconProps } from "@opencode/ui/icon"
import { TextShimmer } from "@opencode/ui/text-shimmer"
import { createDisclosure } from "./disclosure"

export type TriggerTitle = {
  title: string
  titleClass?: string
  subtitle?: string
  subtitleClass?: string
  args?: string[]
  argsClass?: string
  action?: JSX.Element
}

const isTriggerTitle = (value: TriggerTitle | JSX.Element): value is TriggerTitle =>
  value instanceof Object && !("nodeType" in value) && "title" in value

export interface BasicToolProps {
  icon: IconProps["name"]
  trigger: TriggerTitle | JSX.Element | ((open: Accessor<boolean>) => JSX.Element)
  children?: JSX.Element
  /** Declare known content without constructing lazy JSX to test its presence. */
  hasContent?: boolean
  status?: string
  /** When the pending call began — the part's time.created — so the elapsed counter measures the call, not the row's time on screen. */
  started?: number
  /** Completed-call markers beside the title: a truncation badge or a no-data note. Built by the caller via i18n. */
  markers?: JSX.Element
  /** Reassurance revealed beside the elapsed counter once the pending call passes a minute; composed via i18n by the caller. */
  pendingHint?: string
  hideDetails?: boolean
  defaultOpen?: boolean
  open?: boolean
  onOpenChange?: (open: boolean) => void
  forceOpen?: boolean
  allowOpenWhilePending?: boolean
  defer?: boolean
  locked?: boolean
  rail?: boolean
  onSubtitleClick?: () => void
  onTriggerClick?: JSX.EventHandlerUnion<HTMLElement, MouseEvent>
  onTriggerKeyDown?: JSX.EventHandlerUnion<HTMLElement, KeyboardEvent>
  triggerHref?: string
  triggerAsLink?: boolean
  clickable?: boolean
  compact?: boolean
  /** Rendered beside the trigger rather than inside it, so it can be its own button. Shown on hover or focus. */
  action?: JSX.Element
}

export function BasicTool(props: BasicToolProps) {
  const i18n = useI18n()
  const pending = () => props.status === "streaming" || props.status === "running"
  const hasChildren = () => props.hasContent ?? (props.defer ? "children" in props : props.children)

  const [now, setNow] = createSignal(Date.now())
  const [pendingSince, setPendingSince] = createSignal<number>()

  const disclosure = createDisclosure({
    open: () => props.open,
    defaultOpen: () => props.defaultOpen ?? false,
    forceOpen: () => props.forceOpen ?? false,
    defer: () => props.defer ?? false,
    queue: "deferred",
    locked: () => props.locked ?? false,
    pending,
    allowOpenWhilePending: () => props.allowOpenWhilePending ?? false,
    onOpenChange: (open) => props.onOpenChange?.(open),
  })

  const open = disclosure.open

  // The trigger prop is read once here: in Solid a JSX-valued prop rebuilds its element on every read, and callers
  // count those constructions.
  const triggerInfo = createMemo(() => {
    const value = props.trigger

    if (value instanceof Function) return { content: value(open), counted: true }

    return { content: value, counted: isTriggerTitle(value) }
  })

  const triggerContent = createMemo(() => triggerInfo().content)

  const triggerTitle = createMemo(() => {
    const value = triggerContent()

    return isTriggerTitle(value) ? value : undefined
  })

  const triggerElement = () => {
    const value = triggerContent()

    return isTriggerTitle(value) ? undefined : value
  }

  // Aggregate rows (context groups, thought runs, the task card) keep their own summaries, so the counter
  // shows only on single-call rows: a structured title or a trigger function.
  const counted = () => triggerInfo().counted

  // Ticks while the row is pending, so it can show how long the call has been going.
  createEffect(() => {
    if (!counted() || !pending()) {
      setPendingSince(undefined)

      return
    }

    setPendingSince((previous) => previous ?? Date.now())
    setNow(Date.now())
    const timer = setInterval(() => setNow(Date.now()), 1000)
    onCleanup(() => clearInterval(timer))
  })

  // Seconds since the pending call began. The counter formats it, and the hint reveals once it passes a minute.
  const pendingSeconds = createMemo(() => {
    if (!counted() || !pending()) return undefined

    const started = props.started ?? pendingSince()

    if (started === undefined) return undefined

    return Math.max(0, Math.floor((now() - started) / 1000))
  })

  const elapsed = createMemo(() => {
    const total = pendingSeconds()

    if (total === undefined) return undefined

    const numfmt = new Intl.NumberFormat(i18n.locale())
    const pad = new Intl.NumberFormat(i18n.locale(), { minimumIntegerDigits: 2 })

    if (total < 60) return i18n.t("ui.message.duration.seconds", { count: numfmt.format(total) })

    if (total < 3600)
      return i18n.t("ui.message.duration.minutesSeconds", {
        minutes: numfmt.format(Math.floor(total / 60)),
        seconds: pad.format(total % 60),
      })

    return i18n.t("ui.message.duration.hoursMinutes", {
      hours: numfmt.format(Math.floor(total / 3600)),
      minutes: pad.format(Math.floor(total / 60) % 60),
    })
  })

  // The hint explains a wait that is long but alive; it reveals beside the counter once the call passes a minute.
  const showHint = createMemo(() => (pendingSeconds() ?? 0) >= 60 && !!props.pendingHint)

  const trigger = () => (
    <div
      data-component="tool-trigger"
      data-clickable={props.clickable ? "true" : undefined}
      data-hide-details={props.hideDetails ? "true" : undefined}
    >
      <div data-slot="basic-tool-tool-trigger-content">
        <div data-slot="basic-tool-tool-info">
          <Switch>
            <Match when={triggerTitle()}>
              {(title) => (
                <div data-slot="basic-tool-tool-info-structured">
                  <div data-slot="basic-tool-tool-info-main">
                    <span
                      data-slot="basic-tool-tool-title"
                      classList={{
                        [title().titleClass ?? ""]: !!title().titleClass,
                      }}
                    >
                      <TextShimmer text={title().title} active={pending()} />
                    </span>
                    <Show when={!pending() || title().subtitle || title().args?.length}>
                      <Show when={title().subtitle}>
                        <span
                          data-slot="basic-tool-tool-subtitle"
                          classList={{
                            [title().subtitleClass ?? ""]: !!title().subtitleClass,
                            clickable: !!props.onSubtitleClick,
                          }}
                          onClick={(e) => {
                            if (props.onSubtitleClick) {
                              e.stopPropagation()
                              props.onSubtitleClick()
                            }
                          }}
                        >
                          {title().subtitle}
                        </span>
                      </Show>
                      <Show when={title().args?.length}>
                        <For each={title().args}>
                          {(arg) => (
                            <span
                              data-slot="basic-tool-tool-arg"
                              classList={{
                                [title().argsClass ?? ""]: !!title().argsClass,
                              }}
                            >
                              {arg}
                            </span>
                          )}
                        </For>
                      </Show>
                    </Show>
                  </div>
                  <Show when={!pending() && title().action}>
                    <span data-slot="basic-tool-tool-action">{title().action}</span>
                  </Show>
                </div>
              )}
            </Match>
            <Match when={true}>{triggerElement()}</Match>
          </Switch>
          <Show when={elapsed()}>
            {/* aria-hidden: the name of the row stays stable, and the shimmer title already says the call is pending. */}
            <span data-slot="basic-tool-tool-elapsed" aria-hidden="true">
              {elapsed()}
            </span>
            <Show when={showHint()}>
              {/* aria-hidden like the counter: it explains the wait without changing what the row says it is. */}
              <span data-slot="basic-tool-tool-hint" aria-hidden="true">
                {props.pendingHint}
              </span>
            </Show>
          </Show>
          <Show when={props.markers}>
            <span data-slot="basic-tool-tool-marker">{props.markers}</span>
          </Show>
        </div>
      </div>
      <Show when={hasChildren() && !props.hideDetails && disclosure.canToggle()}>
        <Collapsible.Arrow />
      </Show>
    </div>
  )

  return (
    <Collapsible
      open={open()}
      onOpenChange={props.locked ? undefined : disclosure.setOpen}
      class="tool-collapsible"
      data-compact={props.compact ? "true" : undefined}
      data-rail={props.rail === false ? "false" : undefined}
      data-has-action={props.action ? "true" : undefined}
    >
      <Show
        when={!props.locked && (props.triggerAsLink || props.triggerHref)}
        fallback={
          <Show
            when={!props.locked}
            fallback={
              <div
                data-slot="collapsible-trigger"
                data-locked
                data-hide-details={props.hideDetails ? "true" : undefined}
              >
                {trigger()}
              </div>
            }
          >
            <Collapsible.Trigger
              data-hide-details={props.hideDetails ? "true" : undefined}
              onClick={props.onTriggerClick}
            >
              {trigger()}
            </Collapsible.Trigger>
          </Show>
        }
      >
        <Collapsible.Trigger
          as="a"
          href={props.triggerHref}
          role={!props.triggerHref && props.clickable ? "button" : undefined}
          tabIndex={!props.triggerHref && props.clickable ? 0 : undefined}
          data-hide-details={props.hideDetails ? "true" : undefined}
          onClick={props.onTriggerClick}
          onKeyDown={props.onTriggerKeyDown}
        >
          {trigger()}
        </Collapsible.Trigger>
      </Show>
      <Show when={props.action}>{(action) => <span data-slot="basic-tool-action">{action()}</span>}</Show>
      <Show when={hasChildren() && !props.hideDetails}>
        <Show
          when={props.locked && open() && !props.defer}
          fallback={
            <Collapsible.Content>
              <Show when={!props.defer || disclosure.mounted()}>{props.children}</Show>
            </Collapsible.Content>
          }
        >
          <div data-slot="collapsible-content" data-expanded="">
            {props.children}
          </div>
        </Show>
      </Show>
    </Collapsible>
  )
}

// SAFETY: tool input is an open per-tool record. GenericTool shows arbitrary keys and decodes each value it reads.
// oxlint-disable-next-line anti-slop/no-unsafe-dictionary-type -- see SAFETY above
type GenericToolInput = Record<string, unknown>

const labelKeys = ["description", "query", "url", "path", "pattern", "name"]

const labelValue = Schema.decodeUnknownOption(Schema.NonEmptyString)

const argValue = Schema.decodeUnknownOption(Schema.Union([Schema.String, Schema.Number, Schema.Boolean]))

function label(input: GenericToolInput | undefined) {
  return labelKeys.flatMap((key) => Option.toArray(labelValue(input?.[key])))[0]
}

function args(input: GenericToolInput | undefined) {
  if (!input) return []

  return Object.entries(input)
    .filter(([key]) => !labelKeys.includes(key))
    .flatMap(([key, value]) => Option.toArray(argValue(value)).map((arg) => `${key}=${arg}`))
    .slice(0, 3)
}

export function GenericTool(props: {
  tool: string
  status?: string
  hideDetails?: boolean
  input?: GenericToolInput
  action?: JSX.Element
  started?: number
  markers?: JSX.Element
  pendingHint?: string
}) {
  const i18n = useI18n()

  return (
    <BasicTool
      icon="mcp"
      status={props.status}
      started={props.started}
      trigger={{
        title: i18n.t("ui.basicTool.called", { tool: props.tool }),
        subtitle: label(props.input),
        args: args(props.input),
      }}
      hideDetails={props.hideDetails}
      action={props.action}
      markers={props.markers}
      pendingHint={props.pendingHint}
    />
  )
}
