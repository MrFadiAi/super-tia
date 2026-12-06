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
  },
})
