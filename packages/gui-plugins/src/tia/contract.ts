import { Schema } from "effect"
import { Ipc } from "@opencode/plugin/gui"

/**
 * What the TIA plugin needs the main process for: running the worker's own commands, which start a program on this
 * computer. "Approve in TIA Portal" writes the allow list of TIA Portal and needs administrator rights (Windows asks
 * for them); "doctor" checks this computer for TIA Portal work. The window answers with an unavailable state where
 * main is missing, as on the web.
 */
export const Tia = Ipc.define({
  id: "tia",
  methods: {
    /**
     * Runs `supertia tia approve`: with `dryRun`, only tells what would change. The answer is the exit code (0 when
     * every installed TIA Portal version trusts the worker) and what the command printed.
     */
    approve: {
      input: Schema.Struct({ dryRun: Schema.Boolean }),
      output: Schema.Struct({ code: Schema.Number, text: Schema.String }),
    },
    /** Runs `supertia tia doctor` and answers what it printed. */
    doctor: { output: Schema.Struct({ code: Schema.Number, text: Schema.String }) },
  },
})
