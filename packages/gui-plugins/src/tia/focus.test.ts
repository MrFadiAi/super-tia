import { describe, expect, it } from "bun:test"
import { focusText } from "./focus"

describe("focusText", () => {
  it("joins the first device with a count of the rest", () => {
    expect(focusText({ plcDevices: ["PLF-01A-PLC"], hmiDevices: ["PLF-02A-HMI_MTP700"] })).toBe("PLF-01A-PLC +1")
    expect(focusText({ plcDevices: ["PLF-01A-PLC", "PLF-01B-PLC"] })).toBe("PLF-01A-PLC +1")
    expect(focusText({ plcDevices: ["PLF-02A-PLC"] })).toBe("PLF-02A-PLC")
    expect(focusText({})).toBe("")
    expect(focusText(undefined)).toBe("")
    expect(focusText(null)).toBe("")
  })
})
