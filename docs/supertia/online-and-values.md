# Online values and diagnostics: the honest capability page

What Super Tia can and cannot read from a running, powered machine — and why.

## What TIA Portal Openness cannot do

**Live tag values.** The TIA Portal Openness API has no way to read a live value from a CPU.
This is verified against the installed API documentation (the V18 `Siemens.Engineering.xml`,
22,741 members grepped, and the V21 net48 XMLs): PlcTag exposes only offline data (name, data
type, logical address, protection flags, comments) — there is no ReadValues/ReadBytes anywhere
in the API surface. No tool built on Openness — Super Tia's or anyone's — can deliver watch
values. TIA Portal's own online view does not use Openness for this; it uses a proprietary
comm stack.

## What the tools deliver today

- **Download readiness** (`download_readiness`): probes whether a CPU is reachable and its
  project matches, per PLC, before you attempt a download — the closest existing thing to an
  "online" check, without touching the machine.
- **Honest refusals everywhere else**: tools that would need online access refuse instead of
  guessing, naming what they cannot read.

## In development: live values over S7comm (Sharp7)

The worker already embeds **Sharp7** (`worker/src/SuperTia.Openness/Sharp7.cs`, LGPL, the
ISO-on-TCP protocol on port 102 — the same channel TIA Portal's online view uses). With it,
read-only live values are achievable:

- **Read-only, explicit CPU**: a tool names the CPU (or takes an IP from the project's hardware
  config), connects with rack 0 / slot 1 (S7-1500 defaults), reads the requested items
  (%I/%Q/%M/DB areas), and disconnects. No writes exist at the tool layer — the wrapper class
  exposes reads only.
- **Honest failures**: an unreachable CPU, a CPU with GET access refused (PUT/GET protection),
  or a wrong DB number fails with the real reason, not a guess.
- **In development**: this toolset is NOT built yet — this section describes the design that
  passed investigation (the capability matrix was verified against the installed API docs and
  the embedded Sharp7 source). Nothing here can be called today.

## What stays impossible (or belongs elsewhere)

- Watch/force tables and trace: Openness has no such API; a full equivalent would be its own
  engineering effort on the S7comm stack.
- Offline-vs-online compare: needs both sides — the offline half exists (extract/compare via
  Openness), the online half is the Sharp7 work above.
- Diagnostics buffer: needs a diags-specific protocol surface — not in the current design.
- PUT/GET protection: if a CPU refuses external GET access (checked in TIA under CPU →
  Protection & Security), S7comm reads are refused by the CPU itself; the tool will report the
  CPU's refusal honestly rather than workaround it. (Unverified against a live CPU.)
