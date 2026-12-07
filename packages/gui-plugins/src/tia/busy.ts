/** One per-version busy row of a `worker_status` answer: the method in flight and how many calls wait behind it. */
export type BusyRow = { version: number; method: string; seconds: number; waiting: number }

/**
 * The per-version busy rows of a `worker_status` answer, so a chat can see that another chat's long call
 * holds the worker (the A1 busy chain, made visible). Busy rows read like
 * "V18: busy with extract_plc_blocks (45 s in flight, 2 call(s) still waiting) — TIA window: …";
 * idle rows ("V16: idle — …") carry no method and are left out.
 */
export function busyRowsOf(text: string): readonly BusyRow[] {
  const rows: BusyRow[] = []
  const pattern = /^V(\d+): busy with (.+?) \((\d+) s in flight, (\d+) call\(s\) (?:still )?waiting\)/gm
  let match: RegExpExecArray | null

  while ((match = pattern.exec(text)) !== null) {
    rows.push({
      version: Number(match[1]),
      method: match[2].trim(),
      seconds: Number(match[3]),
      waiting: Number(match[4]),
    })
  }

  return rows
}
