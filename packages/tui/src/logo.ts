// The wordmark, drawn with half blocks. `_` is a shaded empty cell, `^` a bar with a shaded lower
// half, `~` and `,` are faint. The first line of each half is blank so the two halves keep the
// height of the wordmark they replace.
export const logo = {
  // S U P E R
  left: [
    "                        ",
    "█▀▀▀ █__█ █▀▀█ █▀▀█ █▀▀█",
    "^^^█ █__█ █__█ █^^^ █__█",
    "▀▀▀▀ ▀▀▀▀ █▀▀▀ ▀▀▀▀ █▀▀█",
  ],
  // T I A
  right: ["              ", "▀▀▀▀ █▀▀█ █▀▀█", "_██_ _██_ █^^█", "_██_ ▀▀▀▀ ▀▀▀▀"],
}

// S T, for terminals too narrow for the wordmark.
export const mark = {
  left: ["    ", "█▀▀▀", "^^^█", "▀▀▀▀"],
  right: ["    ", "▀▀▀▀", "_██_", "_██_"],
}

export const go = {
  left: ["    ", "█▀▀▀", "█_^█", "▀▀▀▀"],
  right: ["    ", "█▀▀█", "█__█", "▀▀▀▀"],
}
