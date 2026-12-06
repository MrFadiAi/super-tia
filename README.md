<p align="center">
  <img src="packages/desktop/resources/icons/icon.png" width="112" alt="Super Tia">
</p>
<h1 align="center">Super Tia</h1>
<p align="center">The AI agent for TIA Portal: one program for the terminal and the desktop.</p>

Super Tia works with the project you have open in TIA Portal. It reads PLCs, blocks, tags, hardware and HMI screens, explains and writes code, reviews it against IEC 61131-3, rolls the software of one PLC out over the other PLCs of its group, and downloads to PLCs. It brings together what **TIA Agent** and **TiaMerge** did.

It runs on Windows, next to TIA Portal V16, V18 and V21.

| The TIA Portal panel | The roll-out |
|---|---|
| ![The TIA Portal panel](docs/supertia/screenshots/panel-blocks.png) | ![The roll-out](docs/supertia/screenshots/rollout-pick.png) |

## What it does

- **Sees the project.** Bind a session to the project that TIA Portal has open. The agent lists PLCs and blocks, reads the code, follows cross references and call trees, and answers questions about the project.
- **Writes and reviews code.** In SCL and STL. Every write shows its plan first and waits for your answer.
- **Three agents.** `build` does the work, `guide` explains read-only what to do by hand in TIA Portal, `review` adds an IEC 61131-3 review to every answer that shows code.
- **The roll-out (TiaMerge).** Puts the software of the PLC with the change on the other PLCs of its group, with the review of what will change, warnings for later versions on a target, and undo.
- **Batch download.** Checks every PLC for readiness, then downloads to them one after the other.
- **The documentation search.** Index the TIA Portal manuals once; the agent searches them for its answers.
- **Your rules.** Global rules and rules per project, read first and last in every session.
- **Terminal and desktop.** The same agents and tools in the terminal interface, the desktop app and the command line.

Compare (the compare screen of TIA Agent) is not part of it.

## Start

1. Install `SuperTia-Setup-<version>-win-x64.exe` and connect a model (z.ai GLM is one click).
2. Go to **Settings > TIA Portal** and click **Approve in TIA Portal** once, so that TIA Portal connects without asking.
3. Open a project in TIA Portal. The project picker opens when Super Tia starts: pick the project and start a chat. Everything of TIA Agent and TiaMerge is in the **TIA Portal** section of the left menu.

[INSTALL.md](docs/supertia/INSTALL.md) has the details, the command line and how to build from the sources.

## Documentation

| Document | For |
|---|---|
| [INSTALL.md](docs/supertia/INSTALL.md) | What the computer needs, the installer, the first five minutes, building from the sources |
| [USER-GUIDE.md](docs/supertia/USER-GUIDE.md) | Sessions and projects, the panel, the agents, the roll-out, batch download, rules, settings |
| [TOOLS.md](docs/supertia/TOOLS.md) | Every tool with what it does and its parameters, the agents, the commands and the skills |
| [TIA-TRUST.md](docs/supertia/TIA-TRUST.md) | Why TIA Portal asks whether Super Tia may connect, and how to approve it |
| [TESTING.md](docs/supertia/TESTING.md) | What was tested, how, and what is still open |
| [PLAN.md](docs/supertia/PLAN.md) | The plan and the ledger of what was built |

## A question in the chat

```
Which PLCs are in this project, and what does each one do?
```

```
Explain OB1 of PLF-01A-PLC, step by step.
```

```
Write an SCL function block that debounces an input, and add it to PLF-01A-PLC.
```

```
/tia-rollout
```

## License

MIT. TIA Portal and Openness are products of Siemens; Super Tia is not made by Siemens.
