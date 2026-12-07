# The HMI toolset

What Super Tia's HMI tools can and cannot do today, per panel family and per version. The
boundaries here are the tools' own refusal texts, quoted from the worker code (HmiScreenGate,
HmiTagGate, HmiTagOps, HmiScreenImporter) and the tool descriptions read from the worker's
`tools/list`.

## Unified vs classic: who can do what

| Capability | WinCC Unified (V18/V21) | Classic / Comfort (V16) |
|---|---|---|
| Browse screens (list/detail) | yes — `browse_hmi_screens`, `query_hmi_screens` | list works; detail items come from bounded XML parsing |
| Read tag tables | `list_hmi_tags` (tables, connections, 1,500+ tags bounded) | `list_hmi_classic_tags` (capped at 500 rows, truncated flag) |
| Create / update / delete tags | `create_hmi_tag` / `update_hmi_tag` / `delete_hmi_tag` (preview→token→apply) | refused — the classic compositions expose no tag mutation |
| Screen export to XML | refused: "WinCC Unified screens cannot be exported to XML via the TIA Openness API (V16-V21). Structured reads still work…" | `export_hmi_screen` works |
| Screen import from XML | refused (same API fact); `create_hmi_screen` makes an EMPTY screen | `import_hmi_screen` works — replace requires `allowReplace=true` and exports a backup first |
| Create a screen | `create_hmi_screen` — an EMPTY screen only (no item population via Openness) | refused — classic compositions have no Create |
| Delete a screen | `delete_hmi_screen` | unverified on classic |
| Screen roll-out | the merge engine's panel-to-panel HMI copy | refused (V16 HMI roll-out unsupported) |
| Delete tags | with usage scan (73-screen scan, script-driven use invisible — disclosed) | refused |

The write tools refuse V16 and classic panels with an honest error; the read tools degrade with
skips and truncation markers instead of failing.

## The offline compiled-file reader

`extract_hmi_screens` reads the project's compiled HMI data from disk — no TIA Portal needed:

- **Real screen names** are recovered from the compiled records (the file magic "RDF" is no
  longer mistaken for a name; a screen legally named "TEMPLATE" keeps its name).
- **Saved/deltas change-set copies are excluded** — you get real screens, not change-set
  duplicates (72 real screens where the old reader answered 94).
- **Screens are addressable by file** (`screen_<id>.rdf`) as well as by name, so name-based
  import can never hit the wrong screen.
- **Offline tag presence**: when no `HMITags.xlsx` export is next to the project, tag names are
  still resolved from the compiled `dpIdentification.rdf` — presence only; connection and
  PLC tag need the xlsx (marked in the answer).
- **Compile.dirty warnings**: a `Compile.dirty` marker newer than the parsed files becomes a
  ⚠️ warning on the extraction — the compiled data may be stale.
- V21 projects whose instances keep screens only under `Context/screens` (no `Saved` folder)
  are found too.

## The V16 story, in one place

- No WinCC Unified panels — the Unified tools refuse honestly.
- No HMI roll-out, no HMI tag writes, no screen create/delete: the V16 Openness API does not
  offer them (the tools say so, not guess).
- What V16 DOES get: screen lists and detail reads, `list_hmi_classic_tags`,
  `hmi_tag_trace` with bindings from the XML path, coverage_gap with operand resolution,
  and the full PLC-side toolset.

## Where the pieces live

| Piece | File |
|---|---|
| Unified/classic gate and refusal texts | `worker/src/SuperTia.Openness/Openness/HmiScreenGate.cs` |
| Unified tag validation and bounded messages | `worker/src/SuperTia.Openness/Openness/HmiTagGate.cs` |
| Unified tag read/write ("the law of V18" write order) | `worker/src/SuperTia.Openness/Merge/HmiReader.cs` / `HmiWriter.cs` / `HmiPanel.cs` |
| Classic tag reader | `worker/src/SuperTia.Openness/Openness/HmiClassicTagReader.cs` |
| Offline compiled-file reader | `worker/src/SuperTia.McpServer/Analysis/HmiParser.cs` |
