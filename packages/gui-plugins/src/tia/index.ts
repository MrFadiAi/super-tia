import { Plugin, Store } from "@opencode/plugin/gui"
import { Schema } from "effect"
import en from "./i18n/en"
import tia from "./icons/tia.svg?raw"

// Super Tia's TIA Portal plugin: the TIA Portal panel, the roll-out, the batch download, the session's binding, the
// section of the left menu, and the settings. Its glyph is the mark of Super Tia, on the 16px grid, for the settings
// page, the top bar and the mobile view.
export default Plugin.define({
  icons: { tia },
  i18n: { en },
  stores: {
    // Whether the project picker opens by itself when the app starts; kept across reloads, restarts and updates.
    start: Store.global(Schema.Struct({ picker: Schema.Boolean }), { picker: true }),
    // The last finished device walk per TIA Portal version, keyed by the version as text: while the fresh
    // walk reads (a saving or compiling project takes about a minute), the picker shows the remembered
    // devices of the same project at once, so reopening it never waits for TIA Portal's enumeration.
    scans: Store.global(
      Schema.Struct({
        scans: Schema.Record(
          Schema.String,
          Schema.Struct({
            path: Schema.String,
            plcs: Schema.Array(Schema.Struct({ device: Schema.String, software: Schema.String })),
            hmis: Schema.Array(Schema.Struct({ device: Schema.String, software: Schema.String })),
            checkedAt: Schema.String,
          }),
        ),
      }),
      { scans: {} },
    ),
  },
})
