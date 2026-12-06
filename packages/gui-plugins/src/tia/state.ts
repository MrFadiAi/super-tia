import { createSignal } from "solid-js"
import { createLatest, type Context, type MountedSession, type ServerRef, usePlugin } from "@opencode/plugin/gui"
import type definition from "./index"
import { api, type Args, data, failure } from "./api"

/**
 * Super Tia's state for the session the panel shows: read again when another session is routed and whenever
 * `refresh` is called (after the app changed the binding or the settings). Never suspends.
 */
export function useStatus(session: () => MountedSession) {
  const [again, setAgain] = createSignal(0)

  const state = createLatest(
    () => `${session().key}\n${again()}`,
    (_key, signal) => {
      const current = session()

      return api(current.server, current.location?.directory, signal).status(current.id)
    },
  )

  return {
    latest: () => state.latest,
    loading: () => state.loading,
    error: () => state.error,
    refresh: () => setAgain((count) => count + 1),
  }
}

/** Calls the worker for the session on screen, as the agent's tools do: in the session's workspace and with its binding. */
export function caller(session: () => MountedSession) {
  return (tool: string, args?: Args, more: { approve?: boolean; signal?: AbortSignal } = {}) => {
    const current = session()

    return api(current.server, current.location?.directory, more.signal).tool(tool, args, { sessionID: current.id, approve: more.approve })
  }
}

export type Call = ReturnType<typeof caller>

/**
 * Super Tia's RPC of the server a settings page shows, and the key of its reads: read again whenever `refresh` is
 * called, and never while there is no server.
 */
export function useServer(server: () => ServerRef | undefined) {
  const ctx = usePlugin<typeof definition>()
  const [again, setAgain] = createSignal(0)

  const call = (signal?: AbortSignal) => {
    const current = server()

    if (!current) throw new Error(ctx.t("common.serverMissing"))

    return api(current, undefined, signal)
  }

  return {
    call,
    key: serverKey(server, again),
    refresh: () => setAgain((count) => count + 1),
  }
}

/** The key of a read of a server: undefined, so that nothing is read, while there is none. */
export const serverKey = (server: () => ServerRef | undefined, count: () => number) => () => {
  const id = server()?.id

  return id === undefined ? undefined : `${id}\n${count()}`
}

/** The server to act on: the session on screen's, else the app's own, else the first one the app lists. */
export function target(ctx: Context) {
  const listed = ctx.servers.list().map((id) => ctx.servers.get(id))

  return ctx.sessions.current()?.server ?? listed.find((server) => server?.local) ?? listed[0]
}

/** What a read answers: its data; an error with the worker's reason when the tool failed or gave none. */
export async function read<T>(call: Promise<{ text: string }>): Promise<T> {
  const { text } = await call
  const failed = failure(text)

  if (failed) throw new Error(failed)
  const parsed = data<T>(text)

  if (parsed === undefined) throw new Error(text.trim() || "The TIA Portal tool gave no data.")

  return parsed
}
