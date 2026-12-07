# The user guide

Super Tia is one program for the terminal and the desktop: an AI agent that works with TIA Portal. You talk to it in a chat, it looks into the project that TIA Portal has open, explains and writes code, reviews it, and does the roll-out and the batch download.

This page walks through the app from the first session on. The installation is in [INSTALL.md](INSTALL.md), the tools in [TOOLS.md](TOOLS.md), and TIA Portal's trust in [TIA-TRUST.md](TIA-TRUST.md). Deeper guides: [block-xml-authoring.md](block-xml-authoring.md) (editing and creating blocks by export XML), [hmi-guide.md](hmi-guide.md) (the HMI toolset's Unified/classic boundaries), and [online-and-values.md](online-and-values.md) (what "online" can and cannot read).

## A session and its project

Every session can be bound to one TIA Portal project. The binding tells the agent which project and which devices to work on, and which TIA Portal version to use.

**Bind a session**

The project picker opens by itself when Super Tia starts. It is also one click away on every screen: the Super Tia button in the top bar, and **Open TIA Portal project…** in the TIA Portal section of the left menu.

1. Open the project in TIA Portal and wait until it is open.
2. Pick the project in the picker. It lists what TIA Portal has open, one card per TIA Portal version, with the project file and whether it has unsaved changes.
3. Under the card, tick the devices the session should work on, or leave everything unticked to work on the whole project.
4. Click **Start a new chat** on the Home screen, or **Bind this session** in a session. The chip at the top of the session then shows the version and the project, for example `TIA V18 · PLATFORMEN.ap18`. Click the chip to pick another project.

To turn the picker at start off: **Settings > TIA Portal > Open the project picker at start**. The command **TIA Portal: bind a session to a project** opens the same picker, and in a chat `/tia-scan` asks the agent to do the same.

**The TIA Portal section of the left menu**

Everything of TIA Agent and TiaMerge is in one section, titled **TIA Portal**:

| Entry | What it does |
|---|---|
| **Open TIA Portal project…** | The project picker |
| **Project panel** | The blocks, tags, hardware and HMI screens of the project (the TIA Portal tab of the panel) |
| **Roll-out** | TiaMerge's roll-out: the software of one PLC onto the other PLCs of its group |
| **Batch download** | Download to the PLCs one after the other |
| **Documentation** | The search in the TIA Portal manuals and your own documents |
| **TIA Portal settings** | Approve, check the computer, the model (z.ai GLM), import from TIA Agent, MCP servers, rules |

The section stands beside the sessions of the Home screen. With the tabs at the side (**Settings > General > Tab position: Side**) it is also in the sidebar of every screen. Where no session is open, **Project panel**, **Roll-out** and **Batch download** start with the project picker, and the chat it starts opens with that tab.

The three agents are chosen in the chat, with its agent picker or with `/tia-build`, `/tia-guide` and `/tia-review`.

**Change or remove the binding**

- Click the chip to pick another project or other devices.
- In the TIA Portal panel, click **Change > Unbind** to bind the session to nothing.

A TIA Portal version that does not trust Super Tia yet shows a card **Not approved** in the picker. What to do then is in [TIA-TRUST.md](TIA-TRUST.md).

## The TIA Portal panel

The panel shows the project of the session. Open it with the **+** of the side panel, or with the command **TIA Portal: open the panel**. It has five tabs, and the refresh button reads everything again (after you changed something in TIA Portal).

| Tab | What it shows | What you can do |
|---|---|---|
| **Project** | The project file, whether it has unsaved changes, the PLCs with their block and tag table counts, and the project tree | Click a device in the tree to open everything under it; click the speech bubble next to a block, a tag table or a type to put it in the chat |
| **Blocks** | The blocks of one PLC, with their type and language; blocks that are not compiled, know-how protected or changed since the last compile are marked | Tick blocks, then **Send to chat**, **Explain**, **Review** or **Read code**: a note of the blocks and a ready question go into the composer |
| **Tags** | Every tag of the PLC with its data type, address, comment and table | Type in the filter to find a tag; click a row to put it in the chat |
| **Hardware** | The devices of the project with their racks, modules, interfaces and addresses | Click an item to put it in the chat |
| **HMI** | The Unified panels with their screens; a screen opens on a click and shows its items and the tags they are bound to | Click an item to put it in the chat |

## The agents

| Agent | What it does | Switch with |
|---|---|---|
| **build** (the default) | Does the work: reads the project and writes to it. Before every write it asks you | `/tia-build` |
| **guide** | A read-only instructor: it explores the project and tells you, step by step, what to do by hand in TIA Portal. It writes nothing, also not when you ask it to | `/tia-guide` |
| **review** | Does the work of `build` and adds a review against IEC 61131-3 to every answer that shows code | `/tia-review` |

The agent picker in the composer shows the agent of the session too.

## What you can ask

These are the kinds of questions the agent is made for. Name the PLC when the project has several.

- "Which PLCs are in this project, and what does each one do?"
- "Explain `OB1` of `PLF-01A-PLC`, step by step."
- "Where is the tag `Motor_On` used?"
- "Show me the call tree of `FB_TRAY_TRANSPORT`." (the answer is a diagram)
- "Write an SCL function block that debounces an input, and add it to `PLF-01A-PLC`." (it shows the plan first and asks before it writes)
- "Update the comment of `FC_LAAG_NAAR_MM_HOOGTE`."
- "Review these blocks against IEC 61131-3: `FC_CAMERA`, `HOOFDPROGRAMMA`."
- "The PLC is in STOP and the LED flashes red. What do I do?"
- "Document this block: block header and tag comments."
- "What does the manual say about downloading to a PLC?" (after you indexed the manuals, see below)

The agent loads a playbook (a skill) for each kind of question; the list is in [TOOLS.md](TOOLS.md).

## Rules: what the agent must always keep to

Rules are text that the agent reads first and last in every session, so they hold everywhere.

| Where | For | How to edit |
|---|---|---|
| **Global rules** | Every session and every project | **Settings > TIA Portal > Rules**, then **Save rules**. The file is `rules.md` in the configuration folder of Super Tia |
| **Project rules** | One project | A file `.supertia\rules.md` in the folder of the project |

Good rules say what the agent cannot see in the project, for example:

```
Tags start with i_, q_ or m_.
Always ask before a download.
Never change a block that is know-how protected.
```

## The roll-out

The roll-out puts the software of one PLC (the PLC with the change) on the other PLCs of its group, the way TiaMerge does. Open its tab with the command **TIA Portal: open the roll-out**, or ask the agent with `/tia-rollout`.

**Copy** chooses between **PLC software** and **HMI tags**.

1. **Start.** Click **Read the PLCs**. When the project is not set up for the roll-out yet, it offers **Set up this project** instead.
2. **Set up this project.** Super Tia proposes the PLC groups from the names of the PLCs. Change what must be changed and click **Save and read the PLCs**. A PLC is compared only with the other PLCs of its group, so the project needs at least one group. To change the groups: type the name of a group and press Enter; **Move to…** moves a PLC to another group or to no group; **New group** and **Remove group** make and remove a group; **Put in a group…** stands next to a PLC under **Not in a group**. After the first reading it asks which objects have each PLC's own values: tick them, or skip this step. The settings go to `%LOCALAPPDATA%\SuperTia\rollout`, the project itself is not changed.
3. **Reading.** TIA Portal exports every block; that takes a few minutes per PLC group. The lines say where it is.
4. **Which PLC has the change?** Every PLC of the group is listed with the number of objects in which it differs from the others; the one with the most is chosen. Pick another one when the change is elsewhere. **All PLCs next to each other** shows the grid: a column per PLC, a row per object; click a square to see in the details what that PLC has there.
5. **What will change.** Tick the objects to copy and the PLCs that get the copy. Read what the engine says: a problem every PLC has is at the top of the screen (a protected object that differs in structure, for example), a problem of one PLC is shown next to it, and it warns when a target has a later version of a block than the PLC with the change. **Copy** stays off until the problems are solved.
6. **Copy.** Click **Copy to N PLCs** and answer the question. The **Copying** screen shows how far it is and what the engine says; **Stop after this PLC** ends the roll-out between two PLCs.
7. **Result.** What happened, with the lines of the engine, **Undo this copy**, **New roll-out**, and the earlier copies of the project that can be undone.

What the roll-out never does: it never saves the project in TIA Portal, and it never downloads to a PLC. Save the project in TIA Portal before a copy; to undo everything at once, close the project in TIA Portal without saving.

On the command line the same engine is `supertia merge`, with TiaMerge's commands and options:

```
supertia merge list --tia-version 18
supertia merge init --family "platform=PLF-*PLC,carrousel=*_PLC_CARROUSEL"
supertia merge snapshot | diff | plan | sync | rollback
supertia merge action win.status
```

`supertia merge --help` lists them all. The versions 16, 18 and 21 are chosen with `--tia-version`; without it, the one version that has a project open is used.

## Batch download

The tab downloads to the PLCs of the project one after the other. Open it with the command **TIA Portal: open batch download**, or ask the agent with `/tia-download`.

1. **Check readiness.** Super Tia asks every PLC whether it is ready: the route it will take, whether blocks are not compiled yet, whether someone is working on the CPU. Nothing is written.
2. Tick the PLCs to update. The ones that are ready are ticked.
3. **Download to N PLCs**, then answer the question. The program is written to the PLCs one after the other; the current PLC is shown, and **Stop** ends after the one that is busy.
4. The result lists every PLC with what TIA Portal said: errors, warnings, and how many values were protected and put back.

Only PLCs are downloaded here; HMI panels are downloaded in TIA Portal.

## The documentation search

Super Tia can search the TIA Portal manuals and your own documents, and the agent uses them for its answers.

1. Go to **Settings > Documentation**.
2. Under **Folders and files to index**, type a path or click **Browse…** (the desktop app), then **Add**. PDF, TXT, MD, RST and HTML are read; a folder is read recursively.
3. Choose the **Embedding source**. **Built-in, offline** finds wording and needs nothing else; an **OpenAI-compatible endpoint** finds meaning too and works with Ollama on the same computer. Click **Use this embedding**.
4. Click **Index now**. The line above shows how far it is, and the table lists what is indexed.
5. Try it in **Try the search**.

When you change the embedding, index everything again. In a chat, ask the agent to search the manuals; `/tia-*` and the agent find them with the tools `index_docs` and `search_docs`.

## The settings of Super Tia

**Settings > TIA Portal**

| Setting | What it does |
|---|---|
| **TIA Portal worker** | Where the worker is and whether it is installed |
| **TIA Portal tools** | Whether the tools are connected |
| **Approve in TIA Portal** | Makes every installed TIA Portal version trust Super Tia (see [TIA-TRUST.md](TIA-TRUST.md)); **Only tell what would change** shows the state |
| **Check this computer** | Looks for the runtime, TIA Portal, the worker files and the approval |
| **TIA Portal version** | The version a tool uses when the session is bound to no project: automatic, 16, 18 or 21 |
| **Guide languages** | The languages the `guide` agent proposes code in: SCL, STL or both |
| **Rules** | The global rules (see above) |
| **MCP servers** | Adds a server of TIA Agent with one token or key: OAPHUB Search, Fetch and File Uploader; z.ai Web Search, Web Reader, zread and MCP Server |
| **z.ai GLM** | Adds the GLM model in one click: through the model catalogue, or through z.ai's Anthropic-compatible endpoint (128k output tokens, thinking on) |
| **Import from TIA Agent** | Takes over the model with its key, the MCP servers with their tokens, the rules, the default version and the languages of TIA Agent |

**Approve in TIA Portal** and **Check this computer** need the desktop app: they run a program on this computer. In a browser the settings can be read but not changed.

All other pages of the settings (providers, models, appearance, shortcuts, extensions) are those of the agent Super Tia is built on.

## The terminal

| Command | What it does |
|---|---|
| `supertia` | The terminal interface: the same agents, tools and `/tia-*` commands as the app |
| `supertia serve` | The server that the app and a browser use; `supertia serve --help` for the port and more |
| `supertia merge …` | The roll-out on the command line |
| `supertia tia approve` | Makes TIA Portal trust Super Tia; `--dry-run` only tells |
| `supertia tia doctor` | Checks the computer |

## What writes, and what asks first

| Action | Asks first? |
|---|---|
| Reading: blocks, tags, hardware, HMI screens, cross references, the project tree | No |
| The readiness check of the batch download | No |
| Reading the PLCs for the roll-out | No |
| Writing a block, a tag, a tag table, a type, a constant, a group, the hardware, the network | Yes: the agent shows the plan and waits for your answer |
| Compiling the software of a PLC | No (the `guide` agent never compiles) |
| Saving, opening, closing or archiving the project | Yes |
| A roll-out copy or undo | Yes: a dialog says what will be written |
| A download to PLCs, starting or stopping a PLC | Yes |
| Importing from TIA Agent, adding an MCP server with a key | Yes |

## Coming from TIA Agent

Super Tia has everything of TIA Agent except the Compare screen, and everything of TiaMerge. What changed:

- Nothing has to be configured for the worker: it is part of Super Tia.
- The project picker opens when Super Tia starts, and everything of TIA Agent and TiaMerge is in the **TIA Portal** section of the left menu.
- The documentation search works without Python. Point it at the same manuals once.
- **Settings > TIA Portal > Import from TIA Agent** takes over the model, the MCP servers, the rules, the default version and the languages. **Show what would be taken over** tells first.
- The roll-out is in the app now (the tab **Roll-out**) and on the command line (`supertia merge`), with the engine and the safety of TiaMerge.
- **Coming from TiaMerge:** the roll-out has the same engine, commands and safety. Its state lies under `%LOCALAPPDATA%\SuperTia\rollout` now, so a project is set up again for it. The backups Super Tia makes in a project keep TiaMerge's names (`TiaMerge <date> <name>`), because the engine tells its own backups by that name. TIA Portal trusted the program file of TiaMerge, not the one of Super Tia: approve Super Tia once (see [TIA trust](TIA-TRUST.md)).
