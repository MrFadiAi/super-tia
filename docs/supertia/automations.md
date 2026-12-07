# Automations — Code Mode scripts on a schedule

Super Tia's automations run a small script on a trigger (every N minutes, daily at a time). The script
calls Super Tia's TIA tools directly, so the checks you do by hand in the morning can run while you
sleep. Two limits shape every recipe:

- **A script runs at most 30 seconds.** Keep each script small and fast; use more, smaller automations
  instead of one big one.
- **Reads only, unless a human approves a write.** Only the TIA read/status/preview tools are callable
  from scripts (see the Code Mode section of `TOOLS.md`). Writes keep their preview → token → apply
  chain in the chat, and scheduled writes also need an explicit unattended approval at creation time.

## The morning readiness check

A script that answers "is everything ready before I start?" — worker state, which projects are open,
and a per-PLC readiness look at the bound project. All reads, well under the 30-second cap:

```js
// Automation "morning-check", trigger: every 30 minutes
const busy = await tools["tia-portal"].worker_status({})
const open = await tools["tia-portal"].scan_open_projects({})
const anomalies = []

// worker_status lists per TIA version: busy with which method, calls waiting, window verdict.
if (/busy|modal|disabled|unavailable/i.test(busy)) anomalies.push(`worker: ${busy}`)

// Every open project gets one status line.
for (const m of open.match(/\.ap\d\d/g) ?? []) {
  // (scan_open_projects already lists each open project; a deeper per-project status goes here)
}

return {
  state: { lastRun: new Date().toISOString(), busy: busy, open: open },
  // send pops a message to the chat when something looks wrong:
  send: anomalies.length ? { prompt: `Morning check found anomalies:\n${anomalies.join("\n")}` } : undefined,
}
```

What lands in your chat: nothing when all is well, and a message naming the busy method or the
blocked window when something needs attention — the same honesty the chat tools give.

## Turning the checks into prompts

A script's `send` field pushes a prompt into the session — so an automation can *start* a
conversation: "Morning check found anomalies: …" and the agent takes it from there, with the full
chat-side toolset (including writes, which stay chat-gated).

## Scoping rules

- Always pass `tiaVersion` (or bind the session) so scripted reads land on the right TIA instance —
  the same session binding as chat calls, injected for scripted calls too.
- Keep items/address lists small; a 20-item `read_plc_values` per call, one PLC per automation.
- Writes are not callable from scripts. `compile_check` is direct-only too: it changes project
  state, and it stays behind the chat approval flow.
