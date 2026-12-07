import { describe, expect, test } from "bun:test"
import { busyRowsOf } from "./busy"

describe("busyRowsOf", () => {
  test("reads busy rows and leaves idle rows out", () => {
    const text = [
      "TIA Openness worker: not started",
      "V16: idle — TIA window: cannot judge",
      "V18: busy with extract_plc_blocks (45 s in flight, 2 call(s) still waiting) — TIA window: healthy",
    ].join("\n")

    expect(busyRowsOf(text)).toEqual([{ version: 18, method: "extract_plc_blocks", seconds: 45, waiting: 2 }])
  })

  test("reads the waiting variant without still", () => {
    expect(busyRowsOf("V21: busy with merge_sync (3 s in flight, 1 call(s) waiting)")).toEqual([
      { version: 21, method: "merge_sync", seconds: 3, waiting: 1 },
    ])
  })
})
