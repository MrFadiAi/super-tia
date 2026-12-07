---
name: create-block
description: >
  Use when the user wants a NEW PLC block (FB, FC, DB, OB) — for example "make a
  ramp FB for the lift", "create a DB for this data", or "I need a new block".
  Provides the decision between direct creation in the project and a structured
  hand-entry recipe, and keeps raw source dumps for the explicit external-source case.
---

# Create Block — Direct Creation First, Recipes for Hand Entry

## Overview

When the user asks for a new block, the default is to CREATE it in the project right away:
`preview_update_block_logic` accepts a not-yet-existing block (the creation state), and the
apply performs the creation with a returned safetyToken. A raw source dump is the LAST resort,
only for users who explicitly want an external source file (.scl/.stl).

## When to Use

- "Make/create/add a block for …" (any FB/FC/DB/OB)
- "I need a ramp, a counter, a state machine … as a new block"
- "Give me the block so I can type it in myself" (structured recipe mode)

## Decision Order

1. **DIRECT CREATION (default).** Build the block's export XML (SimaticML on V16–V20,
   SIMATIC SD/YAML on V21+), then: `preview_update_block_logic` with a deterministic path
   (`PLC/Blocks/Name`) → show the preview → apply with the token → `tia-portal_compile_check`
   → report the ACTUAL assigned number (TIA may renumber; the result discloses it).
   Every identifier and comment you write in the XML is UPPERCASE (project convention —
   the preview warns about lowercase ones).
2. **STRUCTURED RECIPE (only when the user wants to enter it by hand in TIA Portal).**
   Present numbered steps, never a raw dump: first block type, name and number; then the
   VAR sections one item per line (`INPUT: 1 - SETPOINT : Int — gewenste uitsturing`);
   then the networks step by step with the logic in plain words plus the essential
   instructions per network. Present every name and variable UPPERCASE so the user types
   them that way.
3. **RAW SOURCE (only on explicit request).** The full SCL/STL text belongs in the answer
   only when the user asks for an external source file workflow (.scl/.stl import) — say so
   and deliver it as one copy-ready block, identifiers and comments UPPERCASE.

## Rules

- State the block type, name and number plan BEFORE building anything, and let the user
  correct it.
- After direct creation, always compile and report compiler errors verbatim if any.
- Never dump raw source as a substitute for the structured recipe.
- UPPERCASE everywhere: comments, tag names, block names and variables. The preview
  warns when a submitted block breaks the convention.
- Clean up any scratch block you created for a dry run (delete it after showing the result).
