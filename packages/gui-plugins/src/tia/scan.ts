import type { OpenProject, ProjectStatus } from "./api"

/** What the picker knows of one TIA Portal version after its scan call. */
export type VersionScan = {
  version: number
  /** The scan's project entry of the version; undefined when nothing is open (or not running). */
  entry?: OpenProject
  /** What get_project_status read for a version whose scan carried no project name. */
  status?: ProjectStatus
  /** The call's failure, as one line, for a version whose scan call failed. */
  error?: string
  /** True when the call failed because the server's Super Tia plugin was still loading. */
  unloaded?: boolean
}

/** The picker's card of one TIA Portal version. */
export type Card = {
  version: number
  displayName: string
  plcs: { device: string; software: string }[]
  /** The project's HMI panels, from the scan's hmiDevices (a newer worker); the fallback is the
   * historical "every device that is not a PLC" list, which on GSD-heavy projects carried IO decks
   * and drives under the HMI heading. Toggles key on `device`; labels prefer `software`. */
  hmis: { device: string; software: string }[]
  error?: string
  status?: ProjectStatus
  needsApproval?: boolean
  /** True while the version's devices are still being read: the card shows the project already
   * (from the fast identity read) and the devices section says the read is on its way. */
  pending?: boolean
}

/**
 * The TIA Portal versions to scan, from what get_tia_version names as installed: their major numbers, each
 * once, in order. undefined when the answer names none (an older worker, or the answer is an error text).
 */
export function versionsOf(answer: { installedVersions?: readonly { majorVersion?: number }[] } | undefined): number[] | undefined {
  const listed = answer?.installedVersions ?? []
  const versions = listed.flatMap((item) => (item.majorVersion == null ? [] : [item.majorVersion]))

  return versions.length > 0 ? [...new Set(versions)].sort((left, right) => left - right) : undefined
}

/** What get_tia_version names of one TIA Portal version when it is asked with tiaVersion: whether it is running,
 * and which project each running instance has open. The picker reads a version's identity from here first,
 * because the call never attaches to TIA Portal — finding is not connecting — and answers in seconds, where the
 * full scan attaches and walks every device of the project, which can take a minute. */
export type IdentitySession = {
  running?: boolean
  instances?: readonly { projectPath?: string | null }[] | null
}

/**
 * The picker's project card of one version from the fast identity read alone: a running version with a readable
 * project path becomes its card (devices still pending), a running version whose project cannot be read right
 * now (TIA Portal is busy) a bare pending card. Undefined otherwise — but only an explicit "not running" proves
 * the version is down: a session without `running` (TIA Portal too busy to answer the read) proves nothing, and
 * the caller lets that version's full scan decide.
 */
export function identityCardOf(version: number, session: IdentitySession | undefined): Card | undefined {
  if (session?.running !== true) return undefined

  const path = (session.instances ?? [])
    .flatMap((instance) => (instance.projectPath ? [instance.projectPath] : []))
    .find((path) => path.length > 0)

  const card: Card = { version, displayName: `TIA Portal V${version}`, plcs: [], hmis: [], pending: true }

  if (path) card.status = { path }

  return card
}

/** The card of one version's scan: the project, its devices, and the status read where the scan gave none. */
export function cardOf(scan: VersionScan): Card {
  const hmiFallback = (scan.entry?.deviceNames ?? []).filter((name) =>
    !(scan.entry?.plcDevices ?? []).some((plc) => plc.deviceName === name),
  )

  const card: Card = {
    version: scan.version,
    displayName: scan.entry?.displayName ?? `TIA Portal V${scan.version}`,
    plcs: (scan.entry?.plcDevices ?? []).map((plc) => ({ device: plc.deviceName, software: plc.softwareName })),
    hmis: scan.entry?.hmiDevices
      ? scan.entry.hmiDevices.map((hmi) => ({ device: hmi.deviceName, software: hmi.softwareName }))
      : hmiFallback.map((device) => ({ device, software: device })),
  }

  if (scan.error) card.error = scan.error

  if (scan.entry?.error) card.error = scan.entry.error

  if (scan.entry?.needsApproval) card.needsApproval = true

  const open: Partial<OpenProject> = scan.entry ?? {}

  if (open.projectName) card.status = { ...card.status, name: open.projectName }

  if (open.projectPath) card.status = { ...card.status, path: open.projectPath }

  if (open.isModified !== undefined) card.status = { ...card.status, isModified: open.isModified }

  if (scan.status) card.status = { ...card.status, ...scan.status }

  return card
}

/** The picker's cards with the version's card replaced (removed when the card is undefined), in version order. */
export function upsert(cards: Card[] | undefined, card: Card | undefined, version: number): Card[] {
  const rest = (cards ?? []).filter((item) => item.version !== version)

  return card ? [...rest, card].sort((left, right) => left.version - right.version) : rest
}
