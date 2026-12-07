/** The focused devices of a binding, shaped for the session chip: the first device, plus a count
 * of the rest when there is more than one ("PLF-01A-PLC_1 +2"). Empty for an unfocused binding. */
export function focusText(binding: { plcDevices?: readonly string[]; hmiDevices?: readonly string[] } | null | undefined): string {
  const devices = [...(binding?.plcDevices ?? []), ...(binding?.hmiDevices ?? [])]

  if (devices.length === 0) return ""
  const [first] = devices

  return devices.length === 1 ? first : `${first} +${devices.length - 1}`
}
