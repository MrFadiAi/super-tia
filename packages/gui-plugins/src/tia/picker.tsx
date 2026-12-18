import { createSignal, For, onCleanup, Show } from "solid-js"
import type { Types } from "effect"
import type { Context, ServerRef } from "@opencode/plugin/gui"
import { usePlugin } from "@opencode/plugin/gui"
import type { Binding } from "@opencode/schema/supertia"
import { api, baseName, data, failure, message, type OpenProject, ready, unloaded } from "./api"
import { Tia } from "./contract"
import type definition from "./index"
import { target } from "./state"
import { openInChat, type Tab } from "./tabs"

import { cardOf, identityCardOf, upsert, versionsOf, type Card, type IdentitySession } from "./scan"

/** Opens the project picker: for the session on screen, to bind it; on Home, to start a new chat bound to a project. */
/** Opens the project picker. `tab` is the tab of the panel the new chat opens with where the picker starts one. */
export function openPicker(ctx: Context, tab?: Tab) {
  const session = ctx.sessions.current()
  const server = target(ctx)

  if (!server) {
    ctx.toast.show({ title: ctx.t("common.serverMissing"), variant: "error" })

    return
  }

  const dialog = ctx.dialogs.open(() => (
    <Picker
      server={server}
      directory={session?.location?.directory}
      sessionID={session?.id}
      tab={tab}
      focus={session ? undefined : (id) => ctx.tabs.open({ server: server.id, id }, { focus: true })}
      close={() => dialog.close()}
    />
  ))
}

/**
 * Opens a tab of the panel for the session on screen. Where there is no session (Home, or a draft), it opens the
 * project picker first, and the chat that starts there gets the tab.
 */
export function openTab(ctx: Context, tab: Tab) {
  const session = ctx.sessions.current()

  if (session) {
    ctx.layout.open(`tia:${tab}`, session, { tab: "select", background: true })

    return
  }

  openPicker(ctx, tab)
}

/**
 * The TIA Portal projects on this computer: one card per open project with its devices, a device picker, and the
 * button that binds the session (or starts a new chat with it). Reading asks TIA Portal for what is open; nothing is
 * written. A TIA Portal that does not trust Super Tia yet was not read: its card says so and offers the two ways on.
 */
export function Picker(props: {
  server: ServerRef
  directory?: string
  sessionID?: string
  /** Shows the tab of the new session; given only when no session is on screen. */
  focus?: (sessionID: string) => void
  /** Closes this dialog: the session is bound, or the new chat is open. */
  close: () => void
  /** The tab of the panel the new chat opens with; given only where the picker starts a chat. */
  tab?: Tab
}) {
  const ctx = usePlugin<typeof definition>()
  const main = ctx.desktop ? ctx.main(Tia) : undefined
  const [projects, setProjects] = createSignal<Card[] | undefined>()
  const [error, setError] = createSignal<string | undefined>()
  const [chosen, setChosen] = createSignal<number>()
  const [devices, setDevices] = createSignal<readonly string[]>([])
  const [busy, setBusy] = createSignal(false)

  /** The remembered devices of this version's same project from the last finished walk, so the picker can
   * show them while the fresh walk reads. Undefined when the last walk was of another project file. */
  const remembered = (card: Card) => {
    const last = ctx.stores.scans.value?.scans[String(card.version)]

    return last && last.path.length > 0 && last.path === card.status?.path ? last : undefined
  }

  const [scanning, setScanning] = createSignal(false)
  const [said, setSaid] = createSignal<{ text: string; failed?: boolean } | undefined>()
  /** The TIA Portal version that is asked whether Super Tia may connect while the picker waits for the answer. */
  const [asking, setAsking] = createSignal<number>()
  let reading: AbortController | undefined
  /** One line on the device walks of the background stage: scan() and the dialog's close abort them, so a walk
   * that lost its dialog (or was superseded by a new scan) cannot hold the worker's per-version lock for minutes. */
  let walks: AbortController | undefined
  /** A scan that came before the server's TIA plugin was loaded waited for it once. */
  let waited = false
  /** The project file of the card the user picked, so a re-scan that shows another project drops the choice. */
  let pickedPath: string | undefined
  /** The title of the chat this picker binds, read once so the dialog can say which chat it binds. */
  const [bindsTitle, setBindsTitle] = createSignal<string>()
  let alive = true

  // The session's title lands in storage when the session is created, so one guarded read is enough; the
  // dialog works without it (the note stays hidden) when the read fails or there is no session to bind.
  const [bound, setBound] = createSignal(false)

  // The session's title lands in storage when the session is created, so one guarded read is enough; the
  // dialog works without it (the note stays hidden) when the read fails or there is no session to bind.
  if (props.sessionID) {
    void Promise.resolve(props.server.client.session.get({ sessionID: props.sessionID }))
      .then((found) => {
        if (alive && found.title) setBindsTitle(found.title)
      })
      .catch(() => {})
    // Whether the app remembers a binding for this session (its own, or the one it remembers across sessions):
    // the footer offers "Forget" then, the "disconnect" of connect-once.
    void api(props.server, props.directory).status(props.sessionID).then((found) => {
      if (alive) setBound(found?.binding != null)
    }).catch(() => {})
  }

  onCleanup(() => {
    alive = false
    reading?.abort()
    // The device walks die with the dialog too: their answers land nowhere after this (the walk loop checks
    // the reading controller it shares its checkpoints with), and they must not hold the worker any longer.
    walks?.abort()
  })

  const scan = async () => {
    reading?.abort()
    walks?.abort()
    const controller = new AbortController()
    reading = controller
    setBusy(true)
    setScanning(true)
    setError(undefined)

    try {
      const call = api(props.server, props.directory, controller.signal)
      const versions = versionsOf(data<{ installedVersions?: { majorVersion?: number }[] }>((await call.tool("get_tia_version", { installed: true })).text))

      if (!versions) {
        // The worker answered no version list: its own status names the reason (an older worker, or none at all).
        return setError(failure((await call.tool("worker_status")).text) ?? ctx.t("picker.none"))
      }

      // Identity first, per version: whether that TIA Portal runs and which project it has open — the call never
      // attaches to TIA Portal (finding is not connecting), so every version answers within seconds. A version
      // that does not run gets no card and no scan; a running one gets its project card at once, and its devices
      // are read afterwards, in the background.
      let cold = false
      const withDevices = new Set<number>()
      await Promise.all(
        versions.map((version) => {
          const replace = (card?: Card) => setProjects((current) => upsert(current, card, version))

          return (async () => {
            // True when the answer proves the version is not running: no card, no scan. A TIA Portal whose
            // state cannot be read (it is busy) proves nothing — its scan decides.
            let clear = false
            let identity: Card | undefined

            try {
              const answer = await call.tool("get_tia_version", { tiaVersion: version })

              if (controller.signal.aborted) return

              // An error answer is not "not running": the full scan answers for this version alone and shows the text.
              if (!failure(answer.text)) {
                const session = data<{ session?: IdentitySession }>(answer.text)?.session
                clear = session?.running === false
                identity = identityCardOf(version, session)
              }
            } catch (cause) {
              if (controller.signal.aborted) return

              if (unloaded(cause)) cold = true
              // Any other identity failure: the full scan answers for this version alone.
            }

            if (controller.signal.aborted) return

            if (clear) return replace(undefined)

            if (identity) replace(identity)

            withDevices.add(version)
          })()
        }),
      )

      // The selection follows the project: when this scan shows another project for the chosen version
      // (the user closed one and opened another), the old choice and its device ticks are stale.
      const picked = projects()?.find((item) => item.version === chosen())

      if (chosen() !== undefined && (!picked || picked.status?.path !== pickedPath)) {
        setChosen(undefined)
        setDevices([])
      }

      // A scan that ran before the server's Super Tia plugin was loaded waits for it once, then reads again.
      if (cold && !waited) {
        waited = true
        await ready(props.server, props.directory)

        if (controller.signal.aborted) return

        return void scan()
      }

      if (cold) setError(ctx.t("picker.none"))

      // The devices of every version that is running, in the background: the slow attach-and-walk per version
      // must not hold the dialog hostage (a version whose TIA Portal is saving can take minutes). Each answer
      // lands on its own card; a failure is that card's error, and the others keep theirs. The walks keep their
      // own line (walks): a new scan or the dialog's close ends them, so an orphaned walk cannot hold the
      // worker's per-version lock for minutes after it lost its dialog.
      const walking = new AbortController()
      walks = walking
      const walkCall = api(props.server, props.directory, walking.signal)

      for (const version of withDevices) {
        void (async () => {
          try {
            const answer = await walkCall.tool("scan_open_projects", { tiaVersion: version })

            if (controller.signal.aborted) return

            if (failure(answer.text)) {
              return setProjects((current) => {
                const base = current?.find((item) => item.version === version)

                return upsert(current, base ? { ...base, pending: false, error: failure(answer.text) } : { ...cardOf({ version }), error: failure(answer.text) }, version)
              })
            }

            const entry = data<{ projects: OpenProject[] }>(answer.text)?.projects?.[0]

            if (!entry) {
              // The scan saw no project where the identity read saw one — a busy-TIA race. The card stays.
              return setProjects((current) => {
                const base = current?.find((item) => item.version === version)

                return upsert(current, base ? { ...base, pending: false } : undefined, version)
              })
            }

            const complete = entry.needsApproval || (entry.projectName && entry.projectPath)

            const status = complete ? undefined : await walkCall.projectStatus(version).catch(() => undefined)

            if (controller.signal.aborted) return

            const fresh = cardOf({ version, entry, status })

            // The walk finished: remember the devices for the next opening of the picker, so it can show
            // them at once instead of waiting for TIA Portal's enumeration again.
            if (fresh.plcs.length + fresh.hmis.length > 0) {
              void ctx.stores.scans.update((draft) => {
                draft.scans[String(version)] = {
                  path: fresh.status?.path ?? "",
                  plcs: fresh.plcs.map((plc) => ({ device: plc.device, software: plc.software })),
                  hmis: fresh.hmis.map((hmi) => ({ device: hmi.device, software: hmi.software })),
                  checkedAt: new Date().toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" }),
                }
              })
            }

            // The selection follows the project (as in stage 1): a walk that shows another project for the
            // chosen version drops the old choice and its device ticks.
            if (chosen() === version && fresh.status?.path !== pickedPath) {
              setChosen(undefined)
              setDevices([])
            }

            setProjects((current) => upsert(current, fresh, version))
          } catch (cause) {
            if (controller.signal.aborted) return

            setProjects((current) => {
              const base = current?.find((item) => item.version === version)

              return upsert(current, base ? { ...base, pending: false, error: message(cause) } : { ...cardOf({ version }), error: message(cause) }, version)
            })
          }
        })()
      }
    } catch (cause) {
      if (controller.signal.aborted) return

      // A server that just started loads its plugins in the background: a scan that came too early waits
      // and reads again, once.
      if (unloaded(cause) && !waited) {
        waited = true
        await ready(props.server, props.directory)

        if (controller.signal.aborted) return

        return void scan()
      }

      setError(message(cause))
    } finally {
      if (reading === controller) {
        reading = undefined
        setBusy(false)
        setScanning(false)
      }
    }
  }

  void scan()

  /** Approves Super Tia in every installed TIA Portal version (the desktop app; Windows asks for administrator rights), then reads again. */
  const approve = async () => {
    if (!main) return
    setBusy(true)
    setError(undefined)

    try {
      const answer = await main.approve({ dryRun: false })

      if (answer.code !== 0) setError(answer.text.trim() || ctx.t("common.failed"))
      await scan()
    } catch (cause) {
      setError(message(cause))
    } finally {
      setBusy(false)
    }
  }

  /**
   * Lets the TIA Portal of a version ask whether Super Tia may connect: the call waits for the answer under a minute,
   * then everything is read again. "Yes to all" in TIA Portal makes the version trust Super Tia from then on.
   */
  const ask = async (version: number) => {
    setBusy(true)
    setAsking(version)
    setError(undefined)

    try {
      const answer = await api(props.server, props.directory).tool("scan_open_projects", { tiaVersion: version, askTrust: true })

      // Not answered in time: TIA Portal still asks in its window, or it is busy. The person is told to look there.
      if (failure(answer.text)) setError(ctx.t("picker.trust.after", { name: `TIA Portal V${version}` }))
      await scan()
    } catch (cause) {
      setError(message(cause))
    } finally {
      setAsking(undefined)
      setBusy(false)
    }
  }

  const project = () => {
    const version = chosen()

    return version === undefined ? undefined : projects()?.find((item) => item.version === version)
  }

  const title = (item: Card) => baseName(item.status?.path) || item.status?.name || item.displayName

  const toggle = (name: string) =>
    setDevices((current) => (current.includes(name) ? current.filter((device) => device !== name) : [...current, name]))

  /** The binding for the chosen project and the ticked devices; undefined while no project is picked. */
  const binding = (): Binding | undefined => {
    const item = project()

    if (!item) return undefined
    const focused = devices()
    const value: Types.Mutable<Binding> = { project: title(item), tiaVersion: item.version }

    if (item.status?.path) value.projectPath = item.status.path
    const plcDevices = item.plcs.map((plc) => plc.device).filter((name) => focused.includes(name))
    const hmiDevices = item.hmis.map((hmi) => hmi.device).filter((name) => focused.includes(name))
    // The scan's device↔software pairs let the agent's context show both names of a copied device
    // (software first, the device name it actually keys on second).

    const nameMap = Object.fromEntries(
      item.plcs.filter((plc) => plc.software && plc.software !== plc.device && focused.includes(plc.device)).map((plc) => [plc.software, plc.device]),
    )

    if (plcDevices.length > 0) value.plcDevices = plcDevices

    if (hmiDevices.length > 0) value.hmiDevices = hmiDevices

    if (Object.keys(nameMap).length > 0) value.plcNameMap = nameMap

    return value
  }

  /** Binds the session on screen; or, on Home, opens a new chat in the project's folder and binds that one. */
  const take = async () => {
    const value = binding()

    if (!value) return setSaid({ text: ctx.t("picker.project"), failed: true })
    setBusy(true)
    setSaid(undefined)

    try {
      if (props.sessionID) {
        await api(props.server, props.directory).binding(props.sessionID, value)

        // The chip at the top of the session names the project from here on.
        return props.close()
      }

      if (!props.focus) return setSaid({ text: ctx.t("panel.noSession"), failed: true })
      // The chat works in the project's own folder, so exports and notes lie next to the project.
      const folder = value.projectPath ? value.projectPath.replace(/[\\/][^\\/]*$/, "") : props.directory
      const created = await props.server.client.session.create(folder ? { title: value.project, location: { directory: folder } } : { title: value.project })

      await api(props.server, folder).binding(created.id, value)
      props.focus(created.id)

      // The chat that started here opens with the tab it was opened for.
      if (props.tab) void openInChat(ctx, created.id, props.tab)

      props.close()
    } catch (cause) {
      setSaid({ text: message(cause), failed: true })
    } finally {
      setBusy(false)
    }
  }

  /** The "disconnect" of connect-once: the session's binding goes, and the memory across sessions goes too —
   * new sessions start unbound again until a project is picked once more. */
  const forget = async () => {
    if (!props.sessionID) return
    setBusy(true)
    setSaid(undefined)

    try {
      await api(props.server, props.directory).binding(props.sessionID, null, true)
      // The roll-out engine keeps its own memory of the project (the reconnect after a restart): it goes too.
      // Best effort: a worker that is not running now has nothing remembered that survives its next start.
      await api(props.server, props.directory).tool("merge_action", { action: "win.forget_project" }, { approve: true }).catch(() => {})
      setBound(false)
      setSaid({ text: ctx.t("picker.forgot") })
    } catch (cause) {
      setSaid({ text: message(cause), failed: true })
    } finally {
      setBusy(false)
    }
  }

  const working = () => busy() || !!asking()

  return (
    <ctx.ui.Dialog
      title={ctx.t("picker.title")}
      description={ctx.t("picker.description")}
      size="large"
      footer={
        <div class="flex items-center gap-2">
          <Show when={said()}>
            {(current) => (
              <span classList={{ "tia-small": true, grow: true, "tia-error": current().failed }} role={current().failed ? "alert" : "status"}>
                {current().text}
              </span>
            )}
          </Show>
          <Show when={!said() && error()}>
            {(current) => (
              <span class="tia-small tia-error grow" role="alert">
                {current()}
              </span>
            )}
          </Show>
          <ctx.ui.Button variant="ghost" onClick={() => void scan()} disabled={working()} busy={scanning()}>
            {ctx.t("picker.look")}
          </ctx.ui.Button>
          <Show when={props.sessionID && bound()}>
            <ctx.ui.Button variant="ghost" onClick={() => void forget()} disabled={working()}>
              {ctx.t("picker.forget")}
            </ctx.ui.Button>
          </Show>
          {/* While the devices are read, starting is still allowed when nothing is ticked: an unticked binding
              works on every device of the project (the note above says so), so the walk must not hold the user.
              Only ticks that a running walk may make stale hold the button. */}
          <ctx.ui.Button
            variant="contrast"
            onClick={() => void take()}
            disabled={working() || !project() || (project()?.pending === true && devices().length > 0)}
            busy={busy() && !asking()}
          >
            {props.sessionID ? ctx.t("picker.bind") : ctx.t("picker.start")}
          </ctx.ui.Button>
        </div>
      }
    >
      <div class="tia-stack" data-testid="tia-picker">
        <Show when={bindsTitle()}>
          {(current) => <p class="tia-muted tia-small">{ctx.t("picker.bindsChat", { title: current() })}</p>}
        </Show>
        <Show when={scanning()}>
          <div class="tia-row tia-muted" role="status">
            <ctx.ui.Loader size="small" />
            {projects() ? ctx.t("picker.scanning.again") : ctx.t("picker.scanning")}
          </div>
        </Show>
        <Show when={asking()}>
          {(version) => (
            <div class="tia-row tia-muted" role="status">
              <ctx.ui.Loader size="small" />
              {ctx.t("picker.trust.asking", { name: `TIA Portal V${version()}` })}
            </div>
          )}
        </Show>
        <Show when={projects()?.length === 0}>
          <p class="tia-muted">{ctx.t("picker.none")}</p>
        </Show>
        <div class="tia-stack" role="radiogroup" aria-label={ctx.t("picker.project")}>
          <For each={projects()}>
            {(item, index) => (
              <Show
                when={!item.needsApproval}
                fallback={
                  <TrustCard item={item} busy={working()} asking={asking() === item.version} approvable={!!main} approve={() => void approve()} ask={() => void ask(item.version)} />
                }
              >
              <Show
                when={!item.error}
                fallback={
                  <div class="tia-card" style={{ cursor: "default" }}>
                    <div class="tia-row">
                      <ctx.ui.Icon name={ctx.icons.tia} size="small" />
                      <span class="tia-grow truncate">{title(item)}</span>
                      <span class="tia-muted">TIA Portal V{item.version}</span>
                    </div>
                    <Show when={item.error}>
                      {(text) => <div class="tia-error tia-small ms-5">{failure(text()) ?? text()}</div>}
                    </Show>
                  </div>
                }
              >
                <button
                  type="button"
                  role="radio"
                  aria-checked={chosen() === item.version}
                  class="tia-card"
                  onClick={() => {
                    setChosen(item.version)
                    pickedPath = item.status?.path
                    setDevices([])
                    setSaid(undefined)
                  }}
                >
                  <div class="tia-row">
                    <ctx.ui.Icon name={ctx.icons.tia} size="small" />
                    <span class="tia-grow truncate">{title(item)}</span>
                    <span class="tia-muted">TIA Portal V{item.version}</span>
                    <Show when={item.status?.isModified}>
                      <span class="tia-badge" data-tone="warning">{ctx.t("picker.modified")}</span>
                    </Show>
                  </div>
                  <Show when={item.status?.path}>
                    {(path) => (
                      <div class="tia-faint ms-5 truncate" title={path()}>
                        {path()}
                      </div>
                    )}
                  </Show>
                  <Show when={item.error}>
                    {(text) => <div class="tia-error tia-small ms-5">{failure(text()) ?? text()}</div>}
                  </Show>
                </button>
              </Show>
              </Show>
            )}
          </For>
        </div>
        <Show when={project()}>
          {(current) => (
            <div class="tia-stack" style={{ "border-top": "1px solid var(--color-border-weak-base)", "padding-top": "12px" }}>
              <div class="tia-stack" style={{ gap: "2px" }}>
                <span>{ctx.t("picker.devices")}</span>
                <span class="tia-muted tia-small">{ctx.t("picker.devices.help")}</span>
              </div>
              <Show
                when={current().plcs.length + current().hmis.length > 0}
                fallback={
                  <Show
                    when={remembered(current())}
                    fallback={
                      <Show when={current().pending} fallback={<span class="tia-muted tia-small">{ctx.t("picker.noDevices")}</span>}>
                        <span class="tia-muted tia-small tia-pending" role="status" data-testid="tia-picker-devices-pending">
                          {ctx.t("picker.devicesPending")}
                        </span>
                      </Show>
                    }
                  >
                    {(last) => (
                      <div class="tia-stack" style={{ gap: "4px" }}>
                        <div class="tia-row tia-wrap" style={{ gap: "6px" }}>
                          <For each={[...last().plcs, ...last().hmis]}>
                            {(item) => (
                              <button type="button" aria-pressed={devices().includes(item.device)} class="tia-chip" onClick={() => toggle(item.device)}>
                                {item.software || item.device}
                              </button>
                            )}
                          </For>
                        </div>
                        <span class="tia-faint tia-small" role="status" data-testid="tia-picker-devices-remembered">
                          {ctx.t("picker.devicesRemembered", { time: last().checkedAt })}
                        </span>
                        <Show when={current().pending}>
                          <span class="tia-muted tia-small tia-pending" role="status">{ctx.t("picker.devicesChecking")}</span>
                        </Show>
                      </div>
                    )}
                  </Show>
                }
              >
                <Show when={current().plcs.length > 0}>
                  <span class="tia-faint">{ctx.t("picker.plcs")}</span>
                  <div class="tia-row tia-wrap" style={{ gap: "6px" }}>
                    <For each={current().plcs}>
                      {(plc) => (
                        <button type="button" aria-pressed={devices().includes(plc.device)} class="tia-chip" onClick={() => toggle(plc.device)}>
                          {plc.software || plc.device}
                        </button>
                      )}
                    </For>
                  </div>
                </Show>
                <Show when={current().hmis.length > 0}>
                  <span class="tia-faint">{ctx.t("picker.hmis")}</span>
                  <div class="tia-row tia-wrap" style={{ gap: "6px" }}>
                    <For each={current().hmis}>
                      {(hmi) => (
                        <button type="button" aria-pressed={devices().includes(hmi.device)} class="tia-chip" onClick={() => toggle(hmi.device)}>
                          {hmi.software || hmi.device}
                        </button>
                      )}
                    </For>
                  </div>
                </Show>
              </Show>
            </div>
          )}
        </Show>
      </div>
    </ctx.ui.Dialog>
  )
}

/**
 * A TIA Portal that does not trust Super Tia yet: nothing was read from it. Super Tia is approved once (the desktop
 * app, with administrator rights), or TIA Portal asks the person and remembers "Yes to all".
 */
function TrustCard(props: { item: Card; busy: boolean; asking: boolean; approvable: boolean; approve: () => void; ask: () => void }) {
  const ctx = usePlugin<typeof definition>()

  return (
    <div class="tia-card" data-testid="tia-picker-trust" style={{ cursor: "default" }}>
      <div class="tia-row">
        <ctx.ui.Icon name={ctx.icons.tia} size="small" />
        <span class="tia-grow truncate">{props.item.displayName}</span>
        <span class="tia-badge" data-tone="warning">{ctx.t("picker.trust.badge")}</span>
      </div>
      <p class="tia-small tia-warning">{ctx.t("picker.trust", { name: props.item.displayName })}</p>
      <Show
        when={!props.asking}
        fallback={
          <p class="tia-small tia-muted" role="status">
            {ctx.t("picker.trust.asking", { name: props.item.displayName })}
          </p>
        }
      >
        <div class="tia-row tia-wrap">
          <Show when={props.approvable} fallback={<span class="tia-small tia-muted">{ctx.t("common.unavailable")}</span>}>
            <ctx.ui.Button size="small" variant="contrast" disabled={props.busy} onClick={props.approve}>
              {ctx.t("picker.trust.approve")}
            </ctx.ui.Button>
          </Show>
          <ctx.ui.Button size="small" variant="neutral" disabled={props.busy} onClick={props.ask}>
            {ctx.t("picker.trust.ask")}
          </ctx.ui.Button>
        </div>
      </Show>
    </div>
  )
}
