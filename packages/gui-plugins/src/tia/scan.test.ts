import { describe, expect, test } from "bun:test"
import { cardOf, upsert, versionsOf } from "./scan"

const entry = {
  name: "Project",
  version: 18,
  displayName: "TIA Portal V18",
  plcDevices: [{ deviceName: "PLF-01A-PLC", softwareName: "HOOFDPROGRAMMA" }],
  hmiDevices: [{ deviceName: "PLF-01A-HMI_MTP700", softwareName: "PLF-01A-HMI_MTP700" }],
  deviceNames: ["PLF-01A-PLC", "PLF-01A-HMI_MTP700", "PLF_03A_IO_DECK_2"],
  projectName: "PLATFORMEN.ap18",
  projectPath: "D:/Test/Test-projects/23124NAM PLATFORMSTELLING 202-202",
}

const legacyEntry = { ...entry, hmiDevices: undefined }

describe("versionsOf", () => {
  test("lists the installed majors once, in order", () => {
    expect(versionsOf({ installedVersions: [{ majorVersion: 21 }, { majorVersion: 16 }, { majorVersion: 18 }, { majorVersion: 16 }] })).toEqual([16, 18, 21])
  })

  test("answers undefined when no version list comes", () => {
    expect(versionsOf(undefined)).toBeUndefined()
    expect(versionsOf({})).toBeUndefined()
    expect(versionsOf({ installedVersions: [] })).toBeUndefined()
  })
})

describe("cardOf", () => {
  test("builds the card from the scan entry alone", () => {
    const card = cardOf({ version: 18, entry })
    expect(card.version).toBe(18)
    expect(card.plcs).toEqual([{ device: "PLF-01A-PLC", software: "HOOFDPROGRAMMA" }])
    expect(card.hmis).toEqual([{ device: "PLF-01A-HMI_MTP700", software: "PLF-01A-HMI_MTP700" }])
    expect(card.status?.path).toBe(entry.projectPath)
    expect(card.error).toBeUndefined()
    expect(card.needsApproval).toBeUndefined()
  })

  test("without hmiDevices the HMI list falls back to the non-PLC devices (an older worker)", () => {
    const card = cardOf({ version: 16, entry: legacyEntry })
    expect(card.hmis).toEqual([
      { device: "PLF-01A-HMI_MTP700", software: "PLF-01A-HMI_MTP700" },
      { device: "PLF_03A_IO_DECK_2", software: "PLF_03A_IO_DECK_2" },
    ])
  })

  test("a failed scan is the card error", () => {
    const card = cardOf({ version: 16, error: "Error: TIA Portal V16 is busy" })
    expect(card.error).toBe("Error: TIA Portal V16 is busy")
    expect(card.displayName).toBe("TIA Portal V16")
  })

  test("needsApproval is carried", () => {
    const card = cardOf({ version: 21, entry: { ...entry, needsApproval: true } })
    expect(card.needsApproval).toBe(true)
  })
})

describe("upsert", () => {
  test("replaces the version's card and keeps version order", () => {
    const first = cardOf({ version: 18, entry })
    const second = cardOf({ version: 21, entry: { ...entry, version: 21 } })
    expect(upsert([second], first, 18)).toEqual([first, second])
    expect(upsert(undefined, first, 18)).toEqual([first])
  })

  test("undefined removes the version's card", () => {
    const first = cardOf({ version: 16, entry })
    const second = cardOf({ version: 21, entry: { ...entry, version: 21 } })
    const cards = upsert(upsert(undefined, first, 16), second, 21)
    expect(upsert(cards, undefined, 16)).toEqual([second])
  })
})
