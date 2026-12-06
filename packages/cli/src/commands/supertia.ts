// The commands of Super Tia itself: the roll-out (TiaMerge's command line) and the TIA Portal worker.
// Each one hands its words to the worker host (SuperTia.McpServer.exe), which runs them.

import { Argument, Flag } from "effect/cli"
import { Spec } from "../framework/spec"

const version = Flag.Literals("tia-version", ["16", "18", "21"]).pipe(
  Flag.withDescription("TIA Portal version that has the project open; else the one version with a project open"),
  Flag.optional,
)

const project = Flag.String("project").pipe(
  Flag.withDescription("Full path of the open TIA Portal project, when several are open"),
  Flag.optional,
)

const wait = Flag.Int("wait").pipe(
  Flag.withDescription("Seconds to wait for a reading (snapshot, diff, plan); default: until it is done"),
  Flag.optional,
)

const text = (name: string, description: string) =>
  Flag.String(name).pipe(Flag.withDescription(description), Flag.optional)

const list = (name: string, description: string) =>
  Flag.String(name).pipe(Flag.withDescription(description), Flag.atMost(100))

const on = (name: string, description: string) =>
  Flag.Boolean(name).pipe(Flag.withDescription(description), Flag.withDefault(false))

const state = { project, version } as const

export const Merge = Spec.make("merge", {
  description: "The roll-out: put the software of one PLC on the other PLCs of its group (TiaMerge)",
  commands: [
    Spec.make("list", {
      description: "The open project and every PLC with its group",
      params: state,
    }),
    Spec.make("init", {
      description: "Write the settings of the open project from the names of its PLC groups",
      params: {
        family: list("family", 'PLC group as name=pattern on the PLC software name, for example "platform=PLF-*PLC"; repeat for each group'),
        protect: list("protect", "Object no PLC of its group ever gets, as family:object; repeat for each"),
        force: on("force", "Replace the settings the project has already"),
        ...state,
      },
    }),
    Spec.make("snapshot", {
      description: "Read every object of every PLC of the groups into the project's state folder (about 3 minutes per group)",
      params: {
        family: text("family", "Only this PLC group"),
        plc: text("plc", "Only this PLC (name or cell code)"),
        full: on("full", "Export every object, also those an earlier reading already has unchanged"),
        out: text("out", "Folder to write the reading to"),
        ...state,
        wait,
      },
    }),
    Spec.make("diff", {
      description: "Compare PLCs: every PLC against the majority of its group, or one PLC against targets; exit code 1 means differences",
      params: {
        source: text("source", "The PLC with the change: PLC software name, device name or cell code (2A)"),
        targets: text("targets", "Targets: PLC names or cell codes, comma-separated, or all"),
        family: text("family", "Only this PLC group"),
        snapshot: text("snapshot", "An existing reading to compare; else the PLCs are read first"),
        out: text("out", "Report file to write (Markdown and JSON)"),
        ...state,
        wait,
      },
    }),
    Spec.make("plan", {
      description: "Write the plan file for the other PLCs of a group: every operation, warning and problem",
      params: {
        source: text("source", "The PLC with the change: PLC software name, device name or cell code (2A)"),
        targets: text("targets", "Targets: PLC names or cell codes, comma-separated, or all"),
        only: text("only", "Only these objects (globs, comma-separated), for example \"FC_*,OB1\""),
        family: text("family", "Only this PLC group"),
        snapshot: text("snapshot", "An existing reading to plan from; else the PLCs are read first"),
        out: text("out", "Extra copy of the plan file"),
        "skip-same": on("skip-same", "Leave out what an earlier import already wrote in the same form"),
        ...state,
        wait,
      },
    }),
    Spec.make("sync", {
      description: "Carry out a plan file: backup, copy, compile and check every PLC. Without --yes the plan is shown and nothing is written",
      params: {
        plan: text("plan", "The plan file or its id"),
        yes: on("yes", "Write to the project (approve the plan first)"),
        "accept-overwrite-warnings": on("accept-overwrite-warnings", "Accept the warnings that a target loses a version of its own or a newer change"),
        "allow-unsaved": on("allow-unsaved", "Allow a project with unsaved changes (weakens safety)"),
        "no-compile": on("no-compile", "Do not compile (weakens safety)"),
        ...state,
      },
    }),
    Spec.make("rollback", {
      description: "Put PLCs back from the backups of a sync; PLCs changed after the sync are left alone and named. Without --yes only what would be restored is shown",
      params: {
        plan: text("plan", "The plan id or plan file of the sync"),
        plc: text("plc", "PLCs to restore: names or cell codes, comma-separated"),
        all: on("all", "Every target of the plan"),
        yes: on("yes", "Write to the project"),
        force: on("force", "Put back also PLCs that changed after the sync (weakens safety)"),
        ...state,
      },
    }),
    Spec.make("action", {
      description: "Any action of the roll-out engine (win.*, hmi.*, cli.*, job.*), as JSON; its arguments come after --",
      params: {
        name: Argument.String("name").pipe(Argument.withDescription("The action, for example win.status")),
        ...state,
        wait,
      },
    }),
  ],
})

export const Tia = Spec.make("tia", {
  description: "Super Tia's TIA Portal worker",
  commands: [
    Spec.make("approve", {
      description: "Approve in TIA Portal: make every installed TIA Portal version trust the worker (asks for administrator rights)",
      params: {
        "dry-run": on("dry-run", "Only tell what would change"),
      },
    }),
    Spec.make("doctor", {
      description: "Check this computer for TIA Portal work: runtime, TIA Portal, the worker files and the approval",
    }),
  ],
})
