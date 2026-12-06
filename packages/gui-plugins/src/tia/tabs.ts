import type { OpenOptions } from "@opencode/plugin/gui"

/** The tabs of the TIA Portal panel, as its `Panel` lists them. */
export type Tab = "portal" | "rollout" | "download"

/** A chat as far as opening a tab in it goes: its id, and where it runs once the app knows. */
export type Chat = { id: string; location?: { directory: string } }

/** What opening the tab needs of the app: the chats it lists, and the layout. A plugin context has it. */
export type ChatHost = {
  sessions: { list(): readonly Chat[] }
  layout: { open(key: string, session: Chat, options?: OpenOptions): void }
}

/**
 * Opens a tab of the panel in the chat that just started. The app lists a new chat, and knows where it runs, a
 * moment after its tab opens: the tab opens as soon as both are known, and not at all after ten seconds.
 */
export async function openInChat(ctx: ChatHost, id: string, tab: Tab): Promise<void> {
  for (let tries = 0; tries < 100; tries++) {
    const session = ctx.sessions.list().find((item) => item.id === id)

    if (session?.location) return ctx.layout.open(`tia:${tab}`, session, { tab: "select", background: true })
    await new Promise((resolve) => setTimeout(resolve, 100))
  }
}
