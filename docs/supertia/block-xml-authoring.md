# Block XML authoring

How to write block export XML that Super Tia can import — by hand or through the agent — for
creations, updates and duplicates, on every TIA Portal version Super Tia supports.

Sources of truth for this page: the preflight in `worker/src/SuperTia.Contracts/BlockXmlPreflight.cs`
(the creation rules below are quoted from it, not paraphrased), the real export at
`tmp/accuracy/v18-STL-COMPLETE_RESTART.raw.xml`, the minimal fixture in
`worker/tests/SuperTia.Tests/BlockCreationStateTests.cs`, and the tool code in
`worker/src/SuperTia.McpServer/Tools/UpdateBlockLogicTool.cs` and
`worker/src/SuperTia.McpServer/Tools/DuplicateBlockTool.cs`.

## Which dialect for which version

| TIA Portal | What `update_block_logic` imports |
|---|---|
| V16–V20 | SimaticML export XML (`<Document>`-rooted `SW.Blocks.*`), the same text TIA itself exports |
| V21 | SIMATIC SD (YAML-ish text) for updates of existing blocks. Creation on V21 is **not supported yet** — the preflight refuses it honestly. |

A `get_block_content` read returns reconstructed STL/SCL text. That is **not** importable —
get the XML with `get_block_content` with `raw=true`.

## The creation rules (exactly what the preflight enforces)

When the target block does not exist, `preview_update_block_logic` / `update_block_logic`
treat the write as a creation and verify, in this order:

1. The content must be XML (`<Document>`-rooted or `<?xml` prolog). Anything else — including
   plain STL/SCL and V21 SD text — is refused: *"The creation path verifies TIA export XML
   (SimaticML, V16-V20 dialect)…"* with the honest why and the workaround.
2. Well-formed XML (`XDocument.Parse`).
3. Root element `<Document>` — *"The XML root element is '…', expected `<Document>` (a genuine
   TIA block export)."*
4. An importable block kind: the root must contain an `SW.Blocks.GlobalDB`, `SW.Blocks.FB`,
   `SW.Blocks.FC` or `SW.Blocks.OB` element. `InstanceDB` and `ArrayDB` cannot be imported —
   create those in TIA Portal.
5. `<Name>` in the block's `AttributeList`, matching the requested block path's name **exactly**
   (ordinal): *"The XML declares block name '…' but the request targets '…'."*
6. A stated positive `<Number>` in the same `AttributeList`. TIA may assign a different free
   number when the stated one is taken — **the result discloses the actual number** (also true
   for `duplicate_block`); the request is never claimed as fact.

The preflight runs on preview AND apply of the creation flow only; updates of existing blocks
are unchanged. Update previews additionally reject non-XML payloads for V16–V20 with the same
honest gate (V21 accepts XML or SD text).

## Minimal GlobalDB creation skeleton

The shape below is the one the tests use (`BlockCreationStateTests.cs`); it is a legal minimal
SimaticML export. Fill `<Name>` to match the requested path, `<Number>` to any positive value:

```xml
<?xml version="1.0" encoding="utf-8"?>
<Document>
  <SW.Blocks.GlobalDB ID="0">
    <AttributeList>
      <Name>MY_NEW_DB</Name>
      <Number>1</Number>
      <ProgrammingLanguage>DB</ProgrammingLanguage>
      <HeaderVersion>0.1</HeaderVersion>
    </AttributeList>
    <ObjectList>
      <!-- REQUIRED for import: interface, then (for code blocks) the compiled units -->
    </ObjectList>
  </SW.Blocks.GlobalDB>
</Document>
```

Unverified caveat: the minimal skeleton above passes the preflight (it is the tested shape),
but a full successful import needs a valid `<Interface>` section in the Openness Interface
namespace. The reliable route: export a similar block first
(`get_block_content` with `raw=true`), then edit its XML.

## The easiest correct workflow

1. `get_block_content` with `raw=true` on a block of the same kind — a real, complete export.
2. Edit it (names, comments, the code in `<StructuredText>`/`<StatementList>`, or add networks).
3. `preview_update_block_logic` — for an existing block you get the like-for-like diff
   (XML vs XML, export metadata and UIds already stripped from the comparison); for a new name
   you get the creation preview and a safety token.
4. `update_block_logic` with `confirm=true` and the token. Read the result: it discloses
   created-vs-updated and the actual block number.

`duplicate_block` is the shortcut when a similar block exists: it copies a source block under a
new name (never replaces, know-how-protected sources refuse), optionally requests a number, and
reports the number TIA actually assigned. On V21 it refuses same-PLC duplicates honestly (the
SD dialect is not rewriteable yet); cross-PLC same-name duplicates work.

## UIds and export metadata: don't worry about them

`<StlStatement UId="21">` numbers and the `<DocumentInfo>` block (the `<Created>` timestamp,
`<ExportSetting>`, `<InstalledProducts>`) are export artifacts. The merge core's canonicalizer
(`SuperTia.Merge.Core/Exports/ExportCanonical.cs`) strips both before any comparison —
renumbered UIds never count as a difference, and metadata-only changes read as
"no content change (only export metadata / UIds)".

## Common failure texts (what the tools actually answer)

| Situation | The answer starts with |
|---|---|
| Plain STL/SCL submitted on V16–V20 | "Cannot update '…': This content is not XML, but the V18 import route imports SimaticML export XML only. Export the block first (get_block_content with raw=true) and edit the XML, or target a V21 project for SIMATIC SD (YAML) submissions." |
| Creation on V21 (SD text) | "The creation path verifies TIA export XML (SimaticML, V16-V20 dialect)… creation on V21 is not supported yet…" |
| Wrong root element | "The XML root element is '…', expected <Document> (a genuine TIA block export)." |
| InstanceDB/ArrayDB | "The XML does not declare an importable block kind (SW.Blocks.GlobalDB/FB/FC/OB)…" |
| Name mismatch | "The XML declares block name '…' but the request targets '…'…" |
| Missing/zero number | "The XML states no positive <Number>…" |
| Know-how protection | the refusal names the protection and `knowhow_unlock` |
| Number taken | never an error — the result discloses the number TIA assigned |

## Where the pieces live

| Piece | File |
|---|---|
| Creation preflight rules | `worker/src/SuperTia.Contracts/BlockXmlPreflight.cs` |
| Creation-state detection (not-found = create) | `worker/src/SuperTia.Contracts/BlockWriteCreationState.cs` |
| Importer with number read-back | `worker/src/SuperTia.Openness/Openness/BlockImporter.cs` |
| Duplicate flow | `worker/src/SuperTia.McpServer/Tools/DuplicateBlockTool.cs` |
| Like-for-like diff | `worker/src/SuperTia.McpServer/Safety/WriteSafetyTooling.cs` + `SuperTia.Merge.Core/Exports/ExportCanonical.cs` |
