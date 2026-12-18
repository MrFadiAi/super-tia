import { createSignal, For, Match, onCleanup, Show, Switch } from "solid-js"
import { createKeyed, createLatest, usePlugin, type MountedSession } from "@opencode/plugin/gui"
import { type Args, message } from "./api"
import type definition from "./index"
import { Failed } from "./parts"
import { caller, read } from "./state"

/** The question the engine asks before a copy or an undo. */
type Confirmation = { title: string; text?: string; yesButton?: string; noButton?: string }

/** One PLC that may be the one with the change. */
type Candidate = {
  plc: string
  /** The HMI window's name for the same field (normalized into plc by the panel). */
  hmi?: string
  device?: string
  differingObjects?: number
  others?: number
  lastModified?: string
  notCompiled?: number
  objects?: string[]
  canBeSource?: boolean
  cannotBeSource?: boolean
}

/** One object of the review: what changes, and whether it is ticked to be copied. */
type ObjectRow = {
  name: string
  what?: string
  newOn?: number
  replacedOn?: number
  changes?: string[]
  valueChanges?: string[]
  same?: boolean
  sameBecause?: string
  ticked: boolean
  alwaysLeftOut?: boolean
  identityRisk?: boolean
}

/** One PLC of the group in the review: ticked to get the copy, with what it would mean. */
type Target = {
  plc: string
  device?: string
  ticked: boolean
  canTick?: boolean
  operations?: number
  ownVersion?: string[]
  laterVersion?: string[]
  problems?: string[]
  problemObjects?: string[]
  commonProblem?: boolean
  /** How many objects of this PLC are not compiled; the copy compiles the PLC first. */
  notCompiled?: number
}

type HistoryRecord = {
  planId: string
  createdUtc: string
  sourcePlc?: string
  targets?: string[]
  state?: string
  interrupted?: boolean
  wasRolledBack?: boolean
  canRollback?: boolean
  plcs: { plc: string; operations?: number; syncedUtc?: string; rolledBackUtc?: string; canRollback?: boolean }[]
  /** The HMI record's fields under their worker names (normalized by the panel). */
  source?: string
  panels?: { hmi: string; canUndo?: boolean }[]
}

type GridRow = {
  name: string
  what?: string
  protected?: boolean
  differs?: boolean
  ownVersionOnEveryPlc?: boolean
  cells: { kind?: "Common" | "Other" | "Newest" | "Missing" | "Unreadable"; number?: number; modified?: string; reason?: string }[]
  versions?: { number: number; plcs: string[]; modifiedLatest?: string; newest?: boolean }[]
}

/** The screen of the roll-out window as the engine sends it: what every screen has, and of each screen its own. */
type Screen = {
  state: string
  busy?: string
  /** "hmi" when the screen model comes from the HMI-tags window; absent on the PLC window. */
  window?: string
  /** The HMI window's targets, tags and undo ticks under their worker names (normalized by the panel). */
  targets?: { hmi: string; softwareName?: string; ticked?: boolean; made?: number; changed?: number }[]
  tags?: { name: string; ticked?: boolean; made?: number; changed?: number; ownVersion?: boolean; problem?: string; text?: string }[]
  tickedUndoHmis?: string[]
  /** The HMI window's reading progress under its worker name (normalized into reading). */
  progress?: { hmi?: string; index?: number; total?: number }
  /** The job the screen waits for, while one goes on. */
  jobStarted?: { id?: string } | null
  /** True once the project TIA Portal has open was found. */
  projectOpen?: boolean
  isBusy?: boolean
  notice?: string
  error?: string
  waitHint?: string
  settingsNeeded?: boolean
  settingsText?: string
  /** The settings file in use when it is not the project's own folder file: the rules of another project folder run this one. */
  settingsInUseFrom?: string
  /** True when a reading of the PLCs exists: the objects the settings can tick come from it. */
  hasReading?: boolean
  /** True when the project has earlier copies that can still be undone: the start screen offers the way there. */
  undoable?: boolean
  /** True when the project has changes that are not saved in TIA Portal: the copy stays off until it is saved. */
  projectModified?: boolean
  /** The id of the job that runs now, named by every screen while one runs, so a closed panel can follow it again. */
  jobId?: string
  /** Why each PLC cannot be the one with the change (the Pick screen names it on the PLC). */
  pickRefusals?: { plc: string; reason?: string }[]
  readRefusal?: string | null
  canShowGrid?: boolean
  canGoBack?: boolean
  copyKind?: string
  groupName?: string
  candidates?: Candidate[]
  source?: { plc?: string; hmi?: string }
  groupPlcs?: string[]
  reading?: { plc?: string; done?: number; total?: number }
  readingDone?: string[]
  objects?: ObjectRow[]
  targetRows?: Target[]
  targetCount?: number
  needsValueCheck?: boolean
  valueChecked?: boolean
  copyRefusal?: string | null
  canCopy?: boolean
  minorityText?: string
  behindText?: string
  protectedNames?: string[]
  leftOutByRule?: string[]
  commonProblems?: string[]
  /** The sentence when the PLC with the change is used although it is not compiled: what is left out. */
  acceptedNotCompiled?: string
  stepLine?: string
  done?: number
  putBack?: number
  notDone?: number
  jobTotal?: number
  timeLeftText?: string
  stopAsked?: boolean
  runLog?: string[]
  summary?: { title: string; updated?: number; putBack?: number; failed?: number; notDone?: number; notTouched?: string[]; reasons?: string[]; alarms?: string[] }
  resultLines?: string[]
  lastWasUndo?: boolean
  canUndoLast?: boolean
  history?: HistoryRecord[]
  selectedRecord?: HistoryRecord | null
  tickedUndoPlcs?: string[]
  canUndo?: boolean
  identityRisk?: { name: string; kind: string; plcs: string[]; versions: number }[]
  identityRiskText?: string
  gridGroup?: string
  gridColumns?: string[]
  gridRows?: GridRow[]
  gridDetail?: string[]
  gridChosenPlc?: string
  gridAlsoSame?: boolean
  otherGridGroups?: { family: string; differingPlcs: string[] }[]
  settingsOpenedAs?: string
  groups?: { group: number; name: string; plcs: string[]; protected: string[]; originalName?: string }[]
  ungrouped?: string[]
  settingsProblem?: string
  settingsFileToWrite?: string
  settingsFileExists?: boolean
  ownValues?: { group: number; objects?: { name: string; what?: string; protected?: boolean }[] }[]
  objectsToTick?: { group: number; objects?: { name: string; what?: string; protected?: boolean }[] }[]
}

/** What the engine answers when a step starts a job: the job's id, to ask for its lines and its result. */
type Started = { job?: { id?: string; action?: string } }

/** What a job answers while it runs and when it ended. */
type Job = {
  state: string
  lines?: string[]
  cursor?: number
  result?: Screen
  error?: string
  refusal?: { reason?: string; lines?: string[] } | null
  stoppedOnRequest?: boolean
  progress?: {
    busy?: string
    stepLine?: string
    done?: number
    putBack?: number
    notDone?: number
    jobTotal?: number
    timeLeftText?: string
    stopAsked?: boolean
    /** How far the reading is (the engine sends it only while a read runs): the PLC being read and its object counts. */
    reading?: { plc?: string; done?: number; total?: number }
    /** The PLCs the reading finished, in the order they were read. */
    readingDone?: string[]
    /** The engine's "still working" hint, sent after ~15 s of a step without a first result. */
    waitHint?: string
  }
}

/** What the screen shows while a job runs. */
type Working = "Reading" | "Copying" | "Undoing"

/** How often a running job is asked for its lines. */
const POLL_MS = 1500

/** What the screen shows while the job of that state runs; a copy is what every other working state does. */
const workingOf = (state: string): Working => {
  if (state === "Reading") return "Reading"

  if (state === "Undoing") return "Undoing"

  return "Copying"
}

/**
 * The roll-out of one session, as TiaMerge's window: Start, Reading, Which PLC has the change, What will change,
 * Copying, Result, Undo, the grid and the settings. The engine (through the worker) decides every step and sends
 * the screen; this renders it and sends the click. Nothing is written before the user answered the engine's question.
 */
export default function Rollout(props: { session: () => MountedSession }) {
  const ctx = usePlugin<typeof definition>()
  const call = caller(props.session)
  const [screen, setScreen] = createSignal<Screen | undefined>()
  const [failed, setFailed] = createSignal<string | undefined>()
  const [busy, setBusy] = createSignal(false)
  const [lines, setLines] = createSignal<readonly string[]>([])
  const [log, setLog] = createSignal(false)
  const [running, setRunning] = createSignal<{ id: string; while: Working } | undefined>()
  // True from a failed copy or undo whose engine could not be asked again: no screen read has succeeded since, so
  // the undo offers of the payload may promise an undo only that has nothing left to restore.
  const [unknown, setUnknown] = createSignal(false)

  // Which window the tab drives: PLC software or HMI tags. The HMI window is the same engine's second flow;
  // on this tab every action name translates win.X -> hmi.X, the write tools are the HMI ones, and the HMI
  // screen models are normalized into the screen shape the parts below render, so one set of parts serves both.

  const [kind, setKind] = createSignal<"Plcs" | "HmiTags">("Plcs")
  // The actions of the settings screen serve both windows; the worker keeps them on win.*.

  const HMI_STAYS_WIN = new Set([
    "win.set_copy_kind", "win.open_settings", "win.save_groups", "win.save_settings", "win.toggle_protected",

    "win.save_own_values", "win.skip_own_values", "win.new_group", "win.rename_group", "win.remove_group", "win.move_plc",
  ])

  const HMI_HAS = new Set([
    "hmi.search", "hmi.status", "hmi.read", "hmi.read_again", "hmi.check_saved", "hmi.pick", "hmi.next", "hmi.back",
    "hmi.toggle_target", "hmi.copy_confirmation", "hmi.new_copy", "hmi.undo_last_confirmation", "hmi.show_undo",

    "hmi.select_record", "hmi.toggle_undo_hmi", "hmi.undo_confirmation",
  ])

  const act = (name: string): string => {
    if (kind() !== "HmiTags" || !name.startsWith("win.")) return name

    if (HMI_STAYS_WIN.has(name)) return name
    const hmi = "hmi." + name.slice(4)

    return HMI_HAS.has(hmi) ? hmi : name
  }

  const isHmi = () => kind() === "HmiTags"

  /** Switches the tab: the panel drives the other window's flow from now on, and the screen of that
   * window is read fresh (the tab persists through win.set_copy_kind for the next opening). */
  const switchKind = (next: "Plcs" | "HmiTags") => {
    if (kind() === next) return
    setKind(next)
    void step("win.set_copy_kind", { kind: next })
    void refresh()
  }

  /** The HMI screen model's own names mapped into the screen shape the parts render: hmi -> plc, tags -> objects,
   * tickedUndoHmis -> tickedUndoPlcs, and the per-row details flattened into what each row already shows. */
  const normalize = (raw: Screen): Screen => {
    if (raw.window !== "hmi") return raw
    const out: Screen = { ...raw }
    out.candidates = (raw.candidates ?? []).map((item) => ({ ...item, plc: item.hmi ?? item.plc }))
    out.source = raw.source ? { plc: raw.source.hmi ?? raw.source.plc } : undefined
    out.targetRows = (raw.targets ?? []).map((item) => ({
      plc: item.hmi,
      device: item.softwareName,
      ticked: item.ticked ?? false,
      canTick: true,
      operations: (item.made ?? 0) + (item.changed ?? 0),
    }))
    out.objects = (raw.tags ?? []).map((item) => ({
      name: item.name,
      what: item.text || (item.problem ? ctx.t("rollout.review.problem") : ""),
      ticked: item.ticked ?? false,

    }))
    out.objects = out.objects.filter((item) => item.name.length > 0)

    if (raw.progress) out.reading = { plc: raw.progress.hmi, done: raw.progress.index, total: raw.progress.total }

    if (raw.tickedUndoHmis) out.tickedUndoPlcs = raw.tickedUndoHmis
    out.history = (raw.history ?? []).map((item) => ({
      ...item,
      sourcePlc: item.sourcePlc ?? item.source,

      plcs: (item.panels ?? []).map((panel) => ({ plc: panel.hmi, canRollback: panel.canUndo })),
    }))

    if (raw.selectedRecord) {
      out.selectedRecord = {
        ...raw.selectedRecord,
        sourcePlc: raw.selectedRecord.sourcePlc ?? raw.selectedRecord.source,
        plcs: (raw.selectedRecord.panels ?? []).map((panel) => ({ plc: panel.hmi, canRollback: panel.canUndo })),
      }
    }

    return out
  }

  // The first screen is the one the engine is on; a window that was not opened yet knows no project, and the search
  // finds it, as the window did when it started. After a click the screen is kept in `screen`.
  const status = createLatest(
    () => props.session().key,
    (_key, signal) =>
      read<Screen>(call("merge_action", { action: act("win.status") }, { signal })).then(

        (first) => {
          const screen = normalize(first)

          return screen.state === "Start" && !screen.projectOpen && screen.isBusy !== true
            ? read<Screen>(call("merge_action", { action: act("win.search") }, { signal })).then(normalize)
            : screen
        },
      ),
  )

  // While the undo state is unknown, the screens get the payload without its undo offers: canUndoLast and canUndo
  // say what the engine could still undo when it was last asked, not what it can undo now.
  const current = () => {
    const shown = screen() ?? status.latest

    return unknown() && shown ? { ...shown, canUndoLast: false, canUndo: false } : shown
  }

  const state = () => running()?.while ?? current()?.state ?? ""

  /** Puts a screen the engine answered with into view: the engine was reachable, so its undo offers may show again. */
  const apply = (freshRaw: Screen) => {
    setUnknown(false)
    setScreen(normalize(freshRaw))
  }

  /** Asks the engine for the screen again: the search on the start screen (nothing to lose there), else the
   * screen as it is. A refresh that meets a running job gets its live screen and follows it again. */
  const refresh = () => {
    setRunning(undefined)
    setLines([])
    setFailed(undefined)
    void read<Screen>(call("merge_action", { action: state() === "Start" ? act("win.search") : act("win.status") }))
      .then((fresh) => {
        apply(fresh)
        // The worker answers the status of a running job at once (win.status snapshot, see MergeRouter.Dispatch):
        // put the panel back on the live progress instead of a frozen moment of it.

        if (fresh.isBusy === true && fresh.jobId) attach(fresh.jobId, workingOf(fresh.state ?? ""))
      })
      .catch((cause) => setFailed(message(cause)))
  }

  /**
   * Follows a job until it ends: its lines come as the engine reports them, and its result is the next screen.
   * Answers with the ending the engine reported for it, or undefined when the following was cut short (the panel
   * closed, a new job took over) or the asking itself failed.
   */
  const follow = async (id: string, working: Working, signal: AbortSignal) => {
    let after = 0
    setRunning({ id, while: working })
    setLines([])
    setScreen((previous) => ({ ...(previous ?? {}), state: working, busy: "", isBusy: true, stepLine: undefined }))

    for (;;) {
      let answer: Job

      try {
        answer = await read<Job>(call("merge_job_status", { id, after }, { signal }))
      } catch (cause) {
        // The job goes on in the engine, but the panel loses its thread to it: let go, so the buttons come
        // back and a refresh (or the re-follow) can pick the job up again.
        if (!signal.aborted) {
          setRunning(undefined)
          setFailed(message(cause))
        }

        return
      }

      if (signal.aborted) return
      after = answer.cursor ?? after
      setLines((known) => [...known, ...(answer.lines ?? [])])

      if (answer.state !== "running") {
        setRunning(undefined)

        // A queued job that was stopped answers the pseudo-result {cancelled: true} — no screen on it. The
        // engine stayed on the screen it had (the handler never started), so the panel reads it for real
        // instead of guessing it: a fabricated screen would invite a re-read that drops the review ticks.
        if (answer.result && "cancelled" in answer.result) {
          setScreen((previous) => (previous ? { ...previous, isBusy: false } : previous))
          void refresh()
        }
        else if (answer.result) apply(answer.result)

        // The screen the job ended with carries its refusal; saying it twice (banner plus screen) reads as two
        // problems. Only a job that ended without its screen needs the banner.
        if (answer.state === "failed" && !answer.result?.error) setFailed(answer.error ?? answer.refusal?.lines?.join("\n"))

        return answer
      }

      const progress = answer.progress
      setScreen((previous) => ({
        ...(previous ?? {}),
        state: working,
        busy: progress?.busy ?? previous?.busy ?? "",
        stepLine: progress?.stepLine,
        done: progress?.done,
        putBack: progress?.putBack,
        notDone: progress?.notDone,
        jobTotal: progress?.jobTotal,
        timeLeftText: progress?.timeLeftText,
        stopAsked: progress?.stopAsked,
        reading: progress?.reading ?? previous?.reading,
        readingDone: progress?.readingDone ?? previous?.readingDone,
        waitHint: progress?.waitHint ?? previous?.waitHint,
      }))
      await new Promise<void>((resolve) => {
        const timer = setTimeout(resolve, POLL_MS)
        signal.addEventListener("abort", () => {
          clearTimeout(timer)
          resolve()
        })
      })

      if (signal.aborted) return
    }
  }

  // A job is followed for as long as the panel lives: closing the panel ends the following, not the job.
  let follower: AbortController | undefined
  onCleanup(() => follower?.abort())

  /** Puts the panel back on a job that runs: the follow of a reopened panel, or of a refresh that meets one. */
  const attach = (id: string, working: Working) => {
    follower?.abort()
    const controller = new AbortController()
    follower = controller
    setBusy(true)
    void follow(id, working, controller.signal).then(() => setBusy(false))
  }

  // A job that goes on while the panel was closed is followed again from where it is. The engine names
  // the running job on every screen (jobId), and the worker answers a status read of a running job at once
  // (the win.status snapshot, see MergeRouter.Dispatch), so the follow can find it again.
  createKeyed(
    () => (status.latest?.isBusy === true ? status.latest?.jobId || undefined : undefined),
    (id) => attach(id, workingOf(status.latest?.state ?? "")),
  )

  /**
   * Starts a job (a reading, the lookup of the PLCs, a copy, an undo) and follows it. Answers true when it went
   * through, false when the tool call, its job or the asking itself failed — and true also when another job or
   * the panel cut it short: not a failure, the one that took over decides what the screen shows.
   */
  const start = async (callTool: () => Promise<Started>, working: Working) => {
    follower?.abort()
    const controller = new AbortController()
    follower = controller
    setBusy(true)
    setFailed(undefined)

    try {
      const started = await callTool()
      const id = started.job?.id

      if (!id) {
        setFailed(ctx.t("common.failed"))

        return false
      }

      const ended = await follow(id, working, controller.signal)

      // Cut short by the panel or a new job: not a failure — the one that took over decides what the screen shows.
      if (controller.signal.aborted) return true

      return ended !== undefined && ended.state !== "failed"
    } catch (cause) {
      if (!controller.signal.aborted) setFailed(message(cause))

      return false
    } finally {
      if (follower === controller) setBusy(false)
    }
  }

  /** One step that the engine answers with its screen at once. */
  const step = async (action: string, args: Args = {}) => {
    setBusy(true)
    setFailed(undefined)

    try {
      apply(await read<Screen>(call("merge_action", { action: act(action), arguments: args })))
    } catch (cause) {
      setFailed(message(cause))
    } finally {
      setBusy(false)
    }
  }

  /** Asks the user the engine's question; true when they agreed. */
  const approve = async (confirmationAction: string) => {
    const question = await read<{ confirmation: Confirmation }>(call("merge_action", { action: confirmationAction }))

    return ctx.dialogs.confirm({ title: question.confirmation.title, description: question.confirmation.text, confirm: question.confirmation.yesButton, cancel: question.confirmation.noButton })
  }

  /** After a failed copy or undo: asks the engine for its screen again with the same read that told the GUI about
   * canUndoLast and canUndo, so the GUI offers no undo that has nothing to restore. When the engine does not answer
   * either, the undo offers stay off until a refresh succeeds. */
  const recover = async () => {
    try {
      apply(await read<Screen>(call("merge_action", { action: act("win.status") })))
    } catch {
      setUnknown(true)
    }
  }

  /** A copy or an undo: only after the user's yes, with the approval the RPC needs for a write. A failed one is
   * followed by a fresh read of the screen: the engine may have nothing left to undo, and the GUI must not keep
   * advertising an undo then. */
  const write = async (tool: "merge_copy" | "merge_undo", confirmationAction: string, args: Args = {}) => {
    try {
      if (!(await approve(act(confirmationAction)))) return
      // waitSeconds 0: the tool answers with the job at once and the follow shows its progress live (the bar,
      // the lines, the stop). The default of 120 s would block here instead, with nothing on show.
      const went = await start(() => read<Started>(call(isHmi() ? tool.replace("merge_", "merge_hmi_") : tool, { yes: true, waitSeconds: 0, ...args }, { approve: true })), tool.includes("undo") ? "Undoing" : "Copying")

      // The write or its job failed: the screen on offer may claim an undo that has nothing to restore.
      if (!went) await recover()
    } catch (cause) {
      setFailed(message(cause))
    }
  }

  const stop = () => {
    const job = running()

    if (job) void call("merge_job_stop", { id: job.id })
  }

  /** A PLC whose objects cannot all be read: asks the engine's question before it is used as the one with the
   * change; on yes the engine picks it with the acceptance, and the objects it cannot read are left out of the copy. */
  const confirmBlocked = async (plc: string) => {
    try {
      const question = await read<{ confirmation: Confirmation }>(call("merge_action", { action: "win.pick_confirmation", arguments: { plc } }))

      const yes = await ctx.dialogs.confirm({
        title: question.confirmation.title,
        description: question.confirmation.text,
        confirm: question.confirmation.yesButton,
        cancel: question.confirmation.noButton,
      })

      if (!yes) return
      await step("win.pick", { plc, acceptNotCompiled: true })
    } catch (cause) {
      setFailed(message(cause))
    }
  }

  return (
    <div class="tia-stack" data-testid="tia-rollout" data-state={state()}>
      <div class="tia-row">
        <ctx.ui.Icon name="repeat" size="normal" />
        <div class="tia-stack" style={{ gap: "0" }}>
          <span class="tia-title">{ctx.t("rollout.title")}</span>
          <span class="tia-small tia-muted tia-grow truncate">{current()?.busy ? current()!.busy : ctx.t("rollout.description")}</span>
        </div>
        <Show when={status.loading || busy()}>
          <ctx.ui.Loader size="small" />
        </Show>
        <ctx.ui.Tooltip value={ctx.t("common.refresh")}>
          <ctx.ui.IconButton icon="refresh" label={ctx.t("common.refresh")} onClick={refresh} disabled={busy() || !!running()} />
        </ctx.ui.Tooltip>
      </div>
      <Show when={current()?.copyKind && state() === "Start"}>
        <div class="tia-row">
          <span class="tia-small tia-muted tia-grow">{ctx.t("rollout.kind")}</span>
          <div class="tia-tabs" role="tablist" style={{ flex: "0 1 auto" }}>
            <button type="button" role="tab" aria-selected={kind() === "Plcs"} class="tia-tab" onClick={() => void switchKind("Plcs")}>
              {ctx.t("rollout.kind.plcs")}
            </button>
            <button type="button" role="tab" aria-selected={kind() === "HmiTags"} class="tia-tab" onClick={() => void switchKind("HmiTags")}>
              {ctx.t("rollout.kind.hmi")}
            </button>
          </div>
        </div>
      </Show>
      <Failed error={failed() ?? status.error} />
      <Show when={unknown()}>
        <p class="tia-error tia-small" role="alert">
          {ctx.t("rollout.stateUnknown")}
        </p>
      </Show>
      <Show when={current()?.notice}>
        <p class="tia-small" role="status">
          {current()?.notice}
        </p>
      </Show>
      <Show when={current()?.error}>
        <p class="tia-error tia-small" role="alert">
          {current()?.error}
        </p>
      </Show>
      <Switch>
        <Match when={state() === "Reading" || state() === "Copying" || state() === "Undoing"}>
          <Working_ screen={current} working={workingOf(state())} lines={lines} onStop={stop} hmi={isHmi()} />
        </Match>
        <Match when={state() === "Start"}>
          <Start hmi={isHmi()} screen={current} openSettings={() => void start(() => read<Started>(call("merge_action", { action: "win.open_settings" })), "Reading")} read={() => void start(() => read<Started>(call("merge_action", { action: act("win.read") })), "Reading")} undo={() => void step(act("win.show_undo"))} />
        </Match>
        <Match when={state() === "Pick"}>
          <Pick
            hmi={isHmi()}
            screen={current}
            pick={(plc) => void step("win.pick", isHmi() ? { hmi: plc } : { plc })}
            compile={(plc) => void start(() => read<Started>(call("merge_action", { action: "win.compile", arguments: { plc } })), "Reading")}
            confirmBlocked={(plc) => void confirmBlocked(plc)}
            next={() => void step("win.next")}
            grid={() => void step("win.show_grid")}
            back={() => void step("win.back")}
          />
        </Match>
        <Match when={state() === "Review"}>
          <Review
            hmi={isHmi()}
            screen={current}
            object={(name, on) => void step("win.toggle_object", { name, on })}
            target={(plc, on) => void step("win.toggle_target", isHmi() ? { hmi: plc, on } : { plc, on })}
            values={(on) => void step("win.set_value_checked", { on })}
            copy={(acceptIdentityRisk) => void write("merge_copy", "win.copy_confirmation", acceptIdentityRisk ? { acceptIdentityRisk: true } : {})}
            checkSaved={() => void start(() => read<Started>(call("merge_action", { action: act("win.check_saved") })), "Reading")}
            readAgain={() => void start(() => read<Started>(call("merge_action", { action: act("win.read_again") })), "Reading")}
            keep={(name) => void step("win.always_keep", { object: name })}
            leaveOut={(name) => void step("win.always_leave_out", { object: name })}
            copyAgain={(name) => void step("win.copy_again_from_now_on", { object: name })}
            back={() => void step("win.back")}
          />
        </Match>
        <Match when={state() === "Result"}>
          <Result screen={current} undo={() => void write("merge_undo", "win.undo_last_confirmation")} again={() => void step("win.new_copy")} earlier={() => void step("win.show_undo")} log={log} showLog={setLog} lines={lines} />
        </Match>
        <Match when={state() === "Undo"}>
          <Undo
            hmi={isHmi()}
            screen={current}
            choose={(id) => void step("win.select_record", { planId: id })}
            plc={(plc, on) => void step("win.toggle_undo_plc", isHmi() ? { hmi: plc, on } : { plc, on })}
            undo={() => void write("merge_undo", "win.undo_confirmation", { planId: current()?.selectedRecord?.planId })}
            back={() => void step("win.new_copy")}
          />
        </Match>
        <Match when={state() === "Grid"}>
          <Grid screen={current} square={(row, plc) => void step("win.grid_square", { row, plc })} same={(on) => void step("win.grid_also_same", { on })} back={() => void step("win.back")} />
        </Match>
        <Match when={state() === "Settings"}>
          <Settings
            screen={current}
            save={() => void start(() => read<Started>(call("merge_action", { action: "win.save_groups" })), "Reading")}
            saveChange={() => void step("win.save_settings")}
            tick={(group, object, on) => void step("win.toggle_protected", { group, object, on })}
            saveOwn={() => void step("win.save_own_values")}
            skip={() => void step("win.skip_own_values")}
            newGroup={() => void step("win.new_group")}
            rename={(group, name) => void step("win.rename_group", { group, name })}
            remove={(group) => void step("win.remove_group", { group })}
            move={(plc, group) => void step("win.move_plc", { plc, group })}
            back={() => void step("win.back")}
          />
        </Match>
      </Switch>
      <Show when={current() !== undefined && !["Reading", "Copying", "Undoing", "Start", "Pick", "Review", "Result", "Undo", "Grid", "Settings"].includes(state())}>
        <div class="tia-stack" data-testid="tia-rollout-unknown-state">
          <p class="tia-small tia-warning" role="alert">
            {ctx.t("rollout.unknownState", { state: current()?.state ?? "" })}
          </p>
          <ctx.ui.Button variant="ghost" onClick={refresh} disabled={busy() || !!running()}>
            {ctx.t("common.refresh")}
          </ctx.ui.Button>
        </div>
      </Show>
    </div>
  )
}

/** Start: what the project is, and the first step. */
function Start(props: { hmi?: boolean; screen: () => Screen | undefined; openSettings: () => void; read: () => void; undo: () => void }) {
  const ctx = usePlugin<typeof definition>()

  return (
    <div class="tia-stack" data-testid="tia-rollout-start">
      <Show when={props.screen()?.undoable}>
        <ctx.ui.Button variant="ghost" onClick={props.undo}>
          {ctx.t("rollout.start.undo")}
        </ctx.ui.Button>
      </Show>
      <Show when={props.screen()?.settingsNeeded}>
        <p class="tia-small">{ctx.t("rollout.start.settingsNeeded")}</p>
        <Show when={props.screen()?.settingsText}>
          <p class="tia-small tia-muted">{props.screen()?.settingsText}</p>
        </Show>
        <ctx.ui.Button variant="contrast" onClick={props.openSettings}>
          {ctx.t("rollout.start.settings")}
        </ctx.ui.Button>
      </Show>
      <Show when={props.screen()?.settingsInUseFrom}>
        <p class="tia-small tia-muted" role="status">
          {ctx.t("rollout.start.inherited", { file: props.screen()?.settingsInUseFrom ?? "" })}
        </p>
        <ctx.ui.Button variant="ghost" onClick={props.openSettings}>
          {ctx.t("rollout.start.settingsChange")}
        </ctx.ui.Button>
      </Show>
      <Show when={props.screen()?.readRefusal}>
        <p class="tia-error tia-small" role="alert">
          {props.screen()?.readRefusal}
        </p>
      </Show>
      <Show when={!props.screen()?.settingsNeeded && !props.screen()?.readRefusal}>
        <ctx.ui.Button variant="contrast" onClick={props.read}>
          {ctx.t(props.hmi ? "rollout.start.readHmi" : "rollout.start.read")}
        </ctx.ui.Button>
      </Show>
      <button type="button" class="tia-chip" aria-pressed={false} onClick={props.read}>
        {ctx.t("rollout.readAgain")}
      </button>
    </div>
  )
}

/** While a job runs: what it does, how far it is, what it said, and the way to stop a copy. */
function Working_(props: { screen: () => Screen | undefined; working: Working; lines: () => readonly string[]; onStop: () => void; hmi?: boolean }) {
  const ctx = usePlugin<typeof definition>()
  const total = () => props.screen()?.jobTotal ?? 0
  const done = () => (props.screen()?.done ?? 0) + (props.screen()?.putBack ?? 0) + (props.screen()?.notDone ?? 0)

  const percent = () => {
    if (props.working !== "Reading") return total() > 0 ? Math.min(100, Math.round((done() / total()) * 100)) : 0
    const read = props.screen()?.reading

    return read?.total ? Math.min(100, Math.round(((read.done ?? 0) / read.total) * 100)) : 0
  }

  return (
    <div class="tia-stack" data-testid="tia-rollout-working">
      <p class="tia-small" role="status">
        {props.screen()?.stepLine ?? (props.working === "Reading" ? ctx.t(props.hmi ? "rollout.readingHmi" : "rollout.reading") : ctx.t(props.hmi ? "rollout.copyingHmi" : "rollout.copying"))}
      </p>
      <Show when={props.working === "Reading" ? props.screen()?.reading : undefined}>
        {(reading) => (
          <p class="tia-small" role="status">
            {ctx.t(props.hmi ? "rollout.reading.ofHmi" : "rollout.reading.of", { plc: reading().plc ?? "", done: reading().done ?? 0, total: reading().total ?? 0 })
            }
          </p>
        )}
      </Show>
      <Show when={props.working === "Reading"}>
        <span class="tia-faint">{ctx.t("rollout.reading.wait")}</span>
      </Show>
      <Show when={props.screen()?.waitHint}>
        <span class="tia-faint">{props.screen()?.waitHint}</span>
      </Show>
      <div class="tia-progress" role="progressbar" aria-valuenow={percent()} aria-valuemin={0} aria-valuemax={100}>
        <div style={{ width: `${percent()}%` }} />
      </div>
      <div class="tia-row tia-wrap">
        <span class="tia-small tia-muted tia-grow">
          <Show when={props.working !== "Reading" && total() > 0}>{ctx.t(props.hmi ? "rollout.copying.stepHmi" : "rollout.copying.step", { done: done(), total: total() })}</Show>
          <Show when={props.screen()?.timeLeftText}> · {props.screen()?.timeLeftText}</Show>
        </span>
        <Show
          when={props.working === "Copying" && !props.screen()?.stopAsked}
          fallback={
            <Show when={props.working === "Copying"}>
              <span class="tia-small tia-muted">
                {ctx.t(props.hmi ? "rollout.copying.stopAskedHmi" : "rollout.copying.stopAsked")}
              </span>
            </Show>
          }
        >
          <ctx.ui.Button size="small" variant="neutral" onClick={props.onStop}>
            {ctx.t(props.hmi ? "rollout.copying.stopHmi" : "rollout.copying.stop")}
          </ctx.ui.Button>
        </Show>
      </div>
      <Show when={props.lines().length > 0}>
        <pre class="tia-log">{props.lines().join("\n")}</pre>
      </Show>
    </div>
  )
}

/** Which PLC has the change. A PLC whose objects cannot all be read: click it to answer the engine's question
 * first (what it cannot read is left out of the copy), or compile it and read again. */
function Pick(props: {
  hmi?: boolean

  screen: () => Screen | undefined
  pick: (plc: string) => void
  /** Compiles the PLC in TIA Portal from Super Tia (win.compile), then the reading runs by itself. */
  compile: (plc: string) => void
  /** Asks the engine's question before a PLC whose objects cannot all be read becomes the one with the change. */
  confirmBlocked: (plc: string) => void
  next: () => void
  grid: () => void
  back: () => void
}) {
  const ctx = usePlugin<typeof definition>()
  const candidates = () => props.screen()?.candidates ?? []
  const source = () => props.screen()?.source?.plc

  return (
    <div class="tia-stack" data-testid="tia-rollout-pick">
      <h3 class="tia-title">{ctx.t(props.hmi ? "rollout.pick.titleHmi" : "rollout.pick.title")}</h3>
      <span class="tia-small tia-muted">{ctx.t(props.hmi ? "rollout.pick.candidatesHmi" : "rollout.pick.candidates")}</span>
      <div class="tia-list" role="radiogroup">
        <For each={candidates()}>
          {(item) => {
            const refusal = () => props.screen()?.pickRefusals?.find((row) => row.plc === item.plc)?.reason

            return (
              <>
                <button
                  type="button"
                  role="radio"
                  aria-checked={source() === item.plc}
                  class="tia-item"
                  onClick={() => (item.cannotBeSource ? props.confirmBlocked(item.plc) : props.pick(item.plc))}
                  title={refusal()}
                >
                  <ctx.ui.Icon name="cube" size="small" />
                  <span class="tia-grow truncate">{item.plc}</span>
                  <Show when={item.differingObjects !== undefined}>
                    <span class="tia-faint">{item.differingObjects}</span>
                  </Show>
                  <Show when={item.notCompiled}>
                    <span class="tia-badge" data-tone="danger">{ctx.t("portal.blocks.inconsistent")}</span>
                  </Show>
                  <Show when={refusal()}>
                    <span class="tia-faint truncate" style={{ "max-width": "40%" }}>{refusal()}</span>
                  </Show>
                </button>
                <Show when={item.cannotBeSource}>
                  <button type="button" class="tia-chip" style={{ "margin-left": "30px", "align-self": "flex-start" }} onClick={() => props.compile(item.plc)}>
                    {ctx.t("rollout.pick.compile")}
                  </button>
                </Show>
              </>
            )
          }}
        </For>
      </div>
      <div class="tia-row tia-wrap">
        <ctx.ui.Button variant="ghost" onClick={props.back} disabled={!props.screen()?.canGoBack}>
          {ctx.t("common.back")}
        </ctx.ui.Button>
        <Show when={props.screen()?.canShowGrid}>
          <ctx.ui.Button variant="ghost" onClick={props.grid}>
            {ctx.t("rollout.pick.grid")}
          </ctx.ui.Button>
        </Show>
        <ctx.ui.Button variant="contrast" onClick={props.next} disabled={!source()} class="tia-grow">
          {ctx.t("rollout.pick.next")}
        </ctx.ui.Button>
      </div>
    </div>
  )
}

/** What will change: the objects, the PLCs that get it, the value check and the copy. */
function Review(props: {
  hmi?: boolean

  screen: () => Screen | undefined
  object: (name: string, on: boolean) => void
  target: (plc: string, on: boolean) => void
  values: (on: boolean) => void
  copy: (acceptIdentityRisk?: boolean) => void
  /** Asks the engine again whether the project is saved now (win.check_saved), after the user saved it in TIA Portal. */
  checkSaved: () => void
  /** Reads the PLCs again (win.read_again) and comes back to the review with the same PLC with the change. */
  readAgain: () => void
  /** Puts the object on its group's never-written list (win.always_keep) and makes a new plan. */
  keep: (name: string) => void
  /** Leaves the object out of copies from the PLC with the change from now on (win.always_leave_out). */
  leaveOut: (name: string) => void
  /** Removes the leave-out rule: the object is ticked again (win.copy_again_from_now_on). */
  copyAgain: (name: string) => void
  back: () => void
}) {
  const ctx = usePlugin<typeof definition>()
  const [confirmRisk, setConfirmRisk] = createSignal(false)
  const objects = () => props.screen()?.objects ?? []
  const protectedNames = () => props.screen()?.protectedNames ?? []
  const targets = () => props.screen()?.targetRows ?? []
  const count = () => props.screen()?.targetCount ?? 0

  return (
    <div class="tia-stack" data-testid="tia-rollout-review">
      <h3 class="tia-title">{ctx.t("rollout.review.title")}</h3>
      {/* One sentence of what will happen: the story before the lists. */}
      <Show when={objects().length > 0 && count() > 0}>
        <p class="tia-small tia-muted" data-testid="tia-rollout-summary">
          {ctx.t("rollout.review.summary", { objects: objects().length, count: count() })}
        </p>
      </Show>
      {/* What keeps every PLC from the copy, as the engine says it: unticking one PLC does not help. */}
      <Show when={props.screen()?.commonProblems?.length}>
        <div class="tia-stack" role="alert" data-testid="tia-rollout-problems">
          <For each={props.screen()?.commonProblems}>
            {(problem) => <p class="tia-error tia-small">{problem}</p>}
          </For>
        </div>
      </Show>
      <Show when={props.screen()?.acceptedNotCompiled}>
        <p class="tia-small tia-warning" role="status" data-testid="tia-rollout-not-compiled-accepted">
          {props.screen()?.acceptedNotCompiled}
        </p>
      </Show>
      <span class="tia-small tia-muted">{ctx.t("rollout.review.objects")}</span>
      <div class="tia-list" style={{ "max-height": "260px" }}>
        <For each={objects()}>
          {(item) => {
            const detail = () => [item.changes ?? [], item.valueChanges ?? []].flat().join(" · ")

            const destination = () =>
              [
                item.newOn ? ctx.t("rollout.review.newOn", { count: item.newOn }) : "",
                item.replacedOn ? ctx.t("rollout.review.replacesOn", { count: item.replacedOn }) : "",
              ]
                .filter(Boolean)
                .join(" · ")

            return (
              <div class="tia-row" style={{ "justify-content": "flex-start" }}>
              <button
                type="button"
                role="checkbox"
                aria-checked={item.ticked}
                class="tia-item"
                style={{ flex: 1, "justify-content": "flex-start", "text-align": "left" }}
                onClick={() => props.object(item.name, !item.ticked)}
                disabled={item.alwaysLeftOut}
              >
                <span class="tia-stack" style={{ gap: "1px", "min-width": "0" }}>
                  <span class="tia-row" style={{ gap: "6px" }}>
                    <span class="truncate">{item.name}</span>
                    <Show when={item.what}>
                      <span class="tia-faint">{item.what}</span>
                    </Show>
                  </span>
                  <Show when={detail()}>
                    <span class="tia-faint tia-small truncate" title={detail()}>{detail()}</span>
                  </Show>
                </span>
                <Show when={destination()}>
                  <span class="tia-faint">{destination()}</span>
                </Show>
                <Show when={item.alwaysLeftOut}>
                  <span class="tia-badge">{ctx.t("rollout.review.leftOut")}</span>
                </Show>
                <Show when={item.identityRisk}>
                  <span class="tia-badge" data-tone="danger">{ctx.t("rollout.review.identityRisk.badge")}</span>
                </Show>
              </button>
              <Show when={!props.hmi}>
              <ctx.ui.Menu
                trigger="button"
                label={ctx.t("rollout.review.ruleMenu")}
                items={[
                  ...(!protectedNames().includes(item.name) && !item.alwaysLeftOut
                    ? [{ label: ctx.t("rollout.review.keep"), onSelect: () => props.keep(item.name) }]
                    : []),
                  ...(!item.alwaysLeftOut
                    ? [{ label: ctx.t("rollout.review.leaveOutAlways"), onSelect: () => props.leaveOut(item.name) }]
                    : []),
                  ...(item.alwaysLeftOut
                    ? [{ label: ctx.t("rollout.review.copyAgain"), onSelect: () => props.copyAgain(item.name) }]
                    : []),
                ]}
              />
              </Show>
              </div>
            )
          }}
        </For>
      </div>
      <span class="tia-small tia-muted">{ctx.t(props.hmi ? "rollout.review.targetsHmi" : "rollout.review.targets")}</span>
      <Show when={targets().some((item) => (item.notCompiled ?? 0) > 0)}>
        <span class="tia-faint tia-small">{ctx.t("rollout.review.compilesFirst")}</span>
      </Show>
      <div class="tia-list">
        <For each={targets()}>
          {(item) => (
            <button
              type="button"
              role="checkbox"
              aria-checked={item.ticked}
              class="tia-item"
              style={{ "justify-content": "flex-start", "text-align": "left" }}
              onClick={() => props.target(item.plc, !item.ticked)}
              disabled={item.canTick === false}
            >
              <ctx.ui.Icon name="cube" size="small" />
              <span class="tia-grow truncate">{item.plc}</span>
              <Show when={item.notCompiled}>
                <span class="tia-badge" data-tone="warning" title={ctx.t("rollout.review.compilesFirst")}>
                  {ctx.t("rollout.review.notCompiled", { count: item.notCompiled! })}
                </span>
              </Show>
              <Show when={item.ownVersion?.length}>
                <span class="tia-badge" data-tone="warning">{item.ownVersion!.join(", ")}</span>
              </Show>
              <Show when={item.commonProblem}>
                <span class="tia-badge" data-tone="danger" title={item.problems?.join("\n")}>
                  {ctx.t("rollout.review.blocked")}
                </span>
              </Show>
              <Show when={!item.commonProblem && item.problems?.length}>
                <span class="tia-error tia-small truncate" style={{ "max-width": "45%" }} title={item.problems!.join("\n")}>
                  {item.problems![0]}
                </span>
              </Show>
              <Show when={!item.commonProblem && item.operations !== undefined}>
                <span class="tia-faint">{ctx.t("rollout.review.targetGets", { count: item.operations! })}</span>
              </Show>
            </button>
          )}
        </For>
      </div>
      <Show when={props.screen()?.identityRiskText}>
        <div class="tia-stack" role="alert" data-testid="tia-rollout-identity-risk">
          <p class="tia-error tia-small">{props.screen()?.identityRiskText}</p>
          <Show when={confirmRisk()}>
            <div class="tia-stack" role="alertdialog" aria-label={ctx.t("rollout.review.identityRisk.confirmTitle")}>
              <For each={props.screen()?.identityRisk}>
                {(row) => (
                  <span class="tia-small">
                    {ctx.t("rollout.review.identityRisk.row", { name: row.name, count: row.plcs.length, versions: row.versions })}
                  </span>
                )}
              </For>
              <div class="tia-row">
                <ctx.ui.Button variant="ghost" onClick={() => setConfirmRisk(false)}>
                  {ctx.t("common.cancel")}
                </ctx.ui.Button>
                <ctx.ui.Button variant="contrast" onClick={() => { setConfirmRisk(false); props.copy(true) }}>
                  {ctx.t("rollout.review.identityRisk.confirm")}
                </ctx.ui.Button>
              </div>
            </div>
          </Show>
        </div>
      </Show>
      <Show when={props.screen()?.needsValueCheck}>
        <ctx.ui.Switch
          label={ctx.t("rollout.review.values")}
          description={ctx.t("rollout.review.values.help")}
          checked={props.screen()?.valueChecked ?? false}
          onChange={props.values}
        />
      </Show>
      <Show when={props.screen()?.protectedNames?.length}>
        <span class="tia-faint">
          {ctx.t("rollout.settings.protected")}: {props.screen()?.protectedNames?.join(", ")}
        </span>
      </Show>
      <Show when={props.screen()?.minorityText || props.screen()?.behindText}>
        <p class="tia-small tia-muted">{props.screen()?.minorityText || props.screen()?.behindText}</p>
      </Show>
      <Show when={props.screen()?.copyRefusal}>
        <p class="tia-error tia-small" role="alert">
          {ctx.t("rollout.review.refusal", { reason: props.screen()?.copyRefusal ?? "" })}
        </p>
      </Show>
      <Show when={props.screen()?.projectModified}>
        <ctx.ui.Button variant="contrast" onClick={props.checkSaved}>
          {ctx.t("rollout.review.checkSaved")}
        </ctx.ui.Button>
      </Show>
      <button type="button" class="tia-chip" aria-pressed={false} onClick={props.readAgain}>
        {ctx.t("rollout.readAgain")}
      </button>
      <div class="tia-row">
        <ctx.ui.Button variant="ghost" onClick={props.back}>
          {ctx.t("common.back")}
        </ctx.ui.Button>
        <ctx.ui.Button
          variant="contrast"
          onClick={() => { if (props.screen()?.identityRisk?.length) setConfirmRisk(true); else props.copy() }}
          disabled={!props.screen()?.canCopy}
          class="tia-grow"
        >
          {ctx.t(count() === 1 ? "rollout.review.copy" : "rollout.review.copyN", { count: count() })}
        </ctx.ui.Button>
      </div>
    </div>
  )
}

/** Result: what happened, the engine's lines, and the ways on: undo, a new roll-out, an earlier copy. */
function Result(props: {
  screen: () => Screen | undefined
  undo: () => void
  again: () => void
  earlier: () => void
  log: () => boolean
  showLog: (value: boolean) => void
  lines: () => readonly string[]
}) {
  const ctx = usePlugin<typeof definition>()
  const summary = () => props.screen()?.summary
  const lines = () => props.screen()?.resultLines ?? []
  const tone = () => (summary()?.alarms?.length ? "danger" : (summary()?.failed ?? 0) + (summary()?.notDone ?? 0) > 0 ? "warning" : "success")

  return (
    <div class="tia-stack" data-testid="tia-rollout-result">
      <h3 class="tia-title">{ctx.t("rollout.result.title")}</h3>
      <p class="tia-small" classList={{ "tia-error": !!summary()?.alarms?.length, "tia-success": tone() === "success" }}>
        {summary()?.title}
      </p>
      <div class="tia-note" data-tone={tone()}>
        <For each={lines()}>
          {(line) => (
            <div>{line}</div>
          )}
        </For>
      </div>
      <div class="tia-row tia-wrap">
        <ctx.ui.Button variant="ghost" onClick={props.again}>
          {ctx.t("rollout.result.new")}
        </ctx.ui.Button>
        <ctx.ui.Button variant="ghost" onClick={props.earlier}>
          {ctx.t("rollout.undo.title")}
        </ctx.ui.Button>
        <Show when={props.screen()?.canUndoLast}>
          <ctx.ui.Button variant="contrast" onClick={props.undo}>
            {ctx.t("rollout.result.undo")}
          </ctx.ui.Button>
        </Show>
      </div>
      <button type="button" class="tia-chip" aria-pressed={props.log()} onClick={() => props.showLog(!props.log())}>
        {ctx.t("rollout.result.lines")}
      </button>
      <Show when={props.log()}>
        <pre class="tia-log">{[...(props.screen()?.runLog ?? []), ...props.lines()].join("\n")}</pre>
      </Show>
    </div>
  )
}

/** Undo an earlier copy: choose it and the PLCs to put back. */
function Undo(props: {
  hmi?: boolean
 screen: () => Screen | undefined; choose: (id: string) => void; plc: (plc: string, on: boolean) => void; undo: () => void; back: () => void }) {
  const ctx = usePlugin<typeof definition>()
  const history = () => props.screen()?.history ?? []
  const selected = () => props.screen()?.selectedRecord
  const when = (time: string | undefined) => (time ? time.replace("T", " ").slice(0, 16) : "")

  return (
    <div class="tia-stack" data-testid="tia-rollout-undo">
      <h3 class="tia-title">{ctx.t("rollout.undo.title")}</h3>
      <Show when={history().length === 0}>
        <span class="tia-small tia-muted">{ctx.t("rollout.undo.none")}</span>
      </Show>
      <Show when={history().length > 0}>
        <span class="tia-small tia-muted">{ctx.t("rollout.undo.choose")}</span>
        <div class="tia-list" role="radiogroup">
          <For each={history()}>
            {(record) => (
              <button
                type="button"
                role="radio"
                aria-checked={selected()?.planId === record.planId}
                class="tia-item"
                style={{ "justify-content": "flex-start", "text-align": "left" }}
                onClick={() => props.choose(record.planId)}
              >
                <span class="tia-grow">
                  <span>{when(record.createdUtc)}</span>
                  <span class="tia-faint">
                    {" "}
                    {record.sourcePlc} → {record.targets?.join(", ")}
                  </span>
                </span>
                <span class="tia-badge" data-tone={record.wasRolledBack ? "success" : record.interrupted ? "danger" : "accent"}>
                  {record.state}
                </span>
              </button>
            )}
          </For>
        </div>
      </Show>
      <Show when={selected()}>
        <span class="tia-small tia-muted">{ctx.t(props.hmi ? "rollout.undo.plcsHmi" : "rollout.undo.plcs")}</span>
        <div class="tia-row tia-wrap" style={{ gap: "6px" }}>
          <For each={selected()!.plcs}>
            {(item) => (
              <button
                type="button"
                class="tia-chip"
                aria-pressed={props.screen()?.tickedUndoPlcs?.includes(item.plc)}
                disabled={!item.canRollback}
                onClick={() => props.plc(item.plc, !props.screen()?.tickedUndoPlcs?.includes(item.plc))}
              >
                {item.plc}
                <Show when={!item.canRollback}>
                  <span class="tia-faint"> · {ctx.t("rollout.undo.unchanged")}</span>
                </Show>
              </button>
            )}
          </For>
        </div>
      </Show>
      <div class="tia-row">
        <ctx.ui.Button variant="ghost" onClick={props.back}>
          {ctx.t("rollout.undo.back")}
        </ctx.ui.Button>
        <ctx.ui.Button variant="contrast" onClick={props.undo} disabled={!props.screen()?.canUndo} class="tia-grow">
          {ctx.t("rollout.undo.confirm")}
        </ctx.ui.Button>
      </div>
    </div>
  )
}

/** All PLCs next to each other: a column per PLC, a row per object. */
function Grid(props: { screen: () => Screen | undefined; square: (row: number, plc: string) => void; same: (on: boolean) => void; back: () => void }) {
  const ctx = usePlugin<typeof definition>()
  const columns = () => props.screen()?.gridColumns ?? []
  const rows = () => props.screen()?.gridRows ?? []

  return (
    <div class="tia-stack" data-testid="tia-rollout-grid">
      <h3 class="tia-title">{ctx.t("rollout.grid.title")}</h3>
      <span class="tia-small tia-muted">{ctx.t("rollout.grid.hint")}</span>
      <div style={{ overflow: "auto" }}>
        <table class="tia-table">
          <thead>
            <tr>
              <th>{ctx.t("rollout.review.objects")}</th>
              <For each={columns()}>
                {(plc) => (
                  <th>
                    <span class="tia-mono">{plc}</span>
                  </th>
                )}
              </For>
            </tr>
          </thead>
          <tbody>
            <For each={rows()}>
              {(row, index) => (
                <tr>
                  <td>
                    <span class="truncate">{row.name}</span>
                    <Show when={row.protected}>
                      <span class="tia-badge">{ctx.t("rollout.settings.protected")}</span>
                    </Show>
                  </td>
                  <For each={row.cells}>
                    {(cell, at) => (
                      <td>
                        <button
                          type="button"
                          class="tia-square"
                          data-kind={cell.kind}
                          aria-label={`${row.name} ${columns()[at()] ?? ""}`}
                          title={cell.reason}
                          onClick={() => props.square(index(), columns()[at()] ?? "")}
                        />
                      </td>
                    )}
                  </For>
                </tr>
              )}
            </For>
          </tbody>
        </table>
      </div>
      <Show when={props.screen()?.gridDetail?.length}>
        <div class="tia-note">
          <For each={props.screen()?.gridDetail ?? []}>{(line) => <div>{line}</div>}</For>
        </div>
      </Show>
      <div class="tia-row">
        <ctx.ui.Button variant="ghost" onClick={props.back}>
          {ctx.t("rollout.grid.back")}
        </ctx.ui.Button>
        <ctx.ui.Switch label={ctx.t("rollout.grid.same")} hideLabel checked={props.screen()?.gridAlsoSame ?? false} onChange={props.same} />
      </div>
    </div>
  )
}

/** The settings of the project: its PLC groups, and the objects with each PLC's own values. */
function Settings(props: {
  screen: () => Screen | undefined
  save: () => void
  /** Saves the changed settings of a project that runs on settings already (win.save_settings). */
  saveChange: () => void
  tick: (group: number, object: string, on: boolean) => void
  saveOwn: () => void
  skip: () => void
  newGroup: () => void
  rename: (group: number, name: string) => void
  remove: (group: number) => void
  /** Puts a PLC in the group with that number on the screen, or in no group. */
  move: (plc: string, group: number | undefined) => void
  /** One step back to the start screen (win.back). */
  back: () => void
}) {
  const ctx = usePlugin<typeof definition>()
  const own = () => props.screen()?.settingsOpenedAs === "OwnValues"
  const change = () => props.screen()?.settingsOpenedAs === "Change"
  const groups = () => props.screen()?.groups ?? []
  const ungrouped = () => props.screen()?.ungrouped ?? []
  const groupName = (number: number) => groups().find((item) => item.group === number)?.name ?? ctx.t("rollout.settings.group", { number: number + 1 })

  return (
    <div class="tia-stack" data-testid="tia-rollout-settings">
      <h3 class="tia-title">{ctx.t("rollout.settings.title")}</h3>
      <Show when={own() || change()}>
        <Show when={own()}>
          <span class="tia-small tia-muted">{ctx.t("rollout.settings.ownValues.help")}</span>
        </Show>
        <Show when={change()}>
          <span class="tia-small tia-muted">{ctx.t("rollout.settings.change.help")}</span>
          <For each={groups()}>
            {(group) => (
              <Show when={group.protected.length > 0}>
                <span class="tia-small">
                  {ctx.t("rollout.settings.change.protected", { group: groupName(group.group), names: group.protected.join(", ") })}
                </span>
              </Show>
            )}
          </For>
          <Show when={props.screen()?.settingsInUseFrom}>
            <p class="tia-small tia-muted" role="status">
              {ctx.t("rollout.settings.change.inherited", { file: props.screen()?.settingsInUseFrom ?? "" })}
            </p>
          </Show>
          <Show when={!props.screen()?.hasReading}>
            <p class="tia-small tia-muted">{ctx.t("rollout.settings.change.noReading")}</p>
          </Show>
        </Show>
        <For each={props.screen()?.objectsToTick ?? []}>
          {(group) => (
            <Show when={(group.objects?.length ?? 0) > 0}>
              <div class="tia-stack" style={{ gap: "2px" }}>
                <span class="tia-small">{groupName(group.group)}</span>
                <For each={group.objects ?? []}>
                  {(item) => (
                    <button
                      type="button"
                      role="checkbox"
                      aria-checked={item.protected}
                      class="tia-item"
                      style={{ "justify-content": "flex-start", "text-align": "left" }}
                      onClick={() => props.tick(group.group, item.name, !item.protected)}
                    >
                      <span class="tia-grow">
                        <span class="truncate">{item.name}</span>
                        <Show when={item.what}>
                          <span class="tia-faint"> {item.what}</span>
                        </Show>
                      </span>
                    </button>
                  )}
                </For>
              </div>
            </Show>
          )}
        </For>
      </Show>
      <Show when={!own() && !change()}>
        <span class="tia-small tia-muted">{ctx.t("rollout.settings.groups")}</span>
        <span class="tia-small tia-muted">{ctx.t("rollout.settings.edit")}</span>
        <For each={groups()}>
          {(group) => <GroupRow group={group} groups={groups} rename={props.rename} remove={props.remove} move={props.move} />}
        </For>
        <div>
          <ctx.ui.Button size="small" variant="neutral" onClick={props.newGroup}>
            {ctx.t("rollout.settings.newGroup")}
          </ctx.ui.Button>
        </div>
        <Show when={ungrouped().length > 0}>
          <span class="tia-small">{ctx.t("rollout.settings.ungrouped")}</span>
          <For each={ungrouped()}>
            {(plc) => (
              <div class="tia-row">
                <span class="tia-grow truncate">{plc}</span>
                <ctx.ui.Menu
                  trigger="button"
                  label={ctx.t("rollout.settings.putIn")}
                  disabled={groups().length === 0}
                  items={groups().map((item) => ({ label: item.name, onSelect: () => props.move(plc, item.group) }))}
                />
              </div>
            )}
          </For>
        </Show>
      </Show>
      <Show when={props.screen()?.settingsFileToWrite}>
        <span class="tia-faint">{ctx.t("rollout.settings.file", { file: props.screen()?.settingsFileToWrite ?? "" })}</span>
      </Show>
      <Show when={props.screen()?.settingsProblem}>
        <p class="tia-error tia-small" role="alert">
          {ctx.t("rollout.settings.problem", { reason: props.screen()?.settingsProblem ?? "" })}
        </p>
      </Show>
      <div class="tia-row">
        <Show
          when={own()}
          fallback={
            <Show
              when={change()}
              fallback={
                <ctx.ui.Button variant="contrast" onClick={props.save} disabled={!!props.screen()?.settingsProblem}>
                  {ctx.t("rollout.settings.save")}
                </ctx.ui.Button>
              }
            >
              <ctx.ui.Button variant="contrast" onClick={props.saveChange} disabled={!!props.screen()?.settingsProblem}>
                {ctx.t("rollout.settings.saveChange")}
              </ctx.ui.Button>
            </Show>
          }
        >
          <ctx.ui.Button variant="ghost" onClick={props.skip}>
            {ctx.t("rollout.settings.skipOwn")}
          </ctx.ui.Button>
          <ctx.ui.Button variant="contrast" onClick={props.saveOwn}>
            {ctx.t("rollout.settings.saveOwn")}
          </ctx.ui.Button>
        </Show>
      </div>
      <ctx.ui.Button variant="ghost" onClick={props.back}>
        {ctx.t("common.back")}
      </ctx.ui.Button>
    </div>
  )
}

type SettingsGroup = { group: number; name: string; plcs: string[] }

/** One PLC group of the settings screen: its name (Enter changes it), its PLCs (each can be moved) and its removal. */
function GroupRow(props: {
  group: SettingsGroup
  groups: () => SettingsGroup[]
  rename: (group: number, name: string) => void
  remove: (group: number) => void
  move: (plc: string, group: number | undefined) => void
}) {
  const ctx = usePlugin<typeof definition>()
  const [name, setName] = createSignal(props.group.name)

  return (
    <div class="tia-stack" style={{ gap: "4px" }} data-testid="tia-rollout-group">
      <div class="tia-row">
        <ctx.ui.TextInput
          class="tia-grow"
          label={ctx.t("rollout.settings.groupName")}
          value={name()}
          onInput={setName}
          onSubmit={(value) => props.rename(props.group.group, value.trim())}
        />
        <ctx.ui.Button size="small" variant="neutral" onClick={() => props.remove(props.group.group)}>
          {ctx.t("rollout.settings.removeGroup")}
        </ctx.ui.Button>
      </div>
      <For each={props.group.plcs}>
        {(plc) => (
          <div class="tia-row">
            <span class="tia-grow truncate">{plc}</span>
            <ctx.ui.Menu
              trigger="button"
              label={ctx.t("rollout.settings.move")}
              items={[
                ...props.groups().filter((item) => item.group !== props.group.group).map((item) => ({ label: item.name, onSelect: () => props.move(plc, item.group) })),
                { type: "separator" },
                { label: ctx.t("rollout.settings.noGroup"), onSelect: () => props.move(plc, undefined) },
              ]}
            />
          </div>
        )}
      </For>
    </div>
  )
}
