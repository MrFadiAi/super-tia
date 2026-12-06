// In the packaged app: Settings > TIA Portal, then the two commands that need the main process of the desktop app.
export default async (page) => {
  const out = { steps: [] }

  await page.keyboard.press("Control+k")
  await page.locator('[role="combobox"][aria-label*="Search"]').waitFor({ timeout: 15000 })
  await page.keyboard.type("TIA Portal: settings")
  await page.keyboard.press("Enter")
  const approve = page.getByRole("button", { name: "Approve in TIA Portal", exact: true })
  await approve.waitFor({ timeout: 30000 })
  out.steps.push({ step: "settings", enabled: await approve.isEnabled(), text: (await page.locator('[role="tabpanel"]').innerText()).slice(0, 900) })
  await page.screenshot({ path: "../../tmp/shots/pack-settings-tia.png" })

  const report = async (name, shot) => {
    const dialog = page.getByRole("dialog")
    await dialog.waitFor({ timeout: 120000 })
    // The dialog opens with what the command printed; the report is complete when the worker's summary is there.
    await dialog.locator("pre").waitFor({ timeout: 30000 })
    const text = await dialog.innerText()
    await page.screenshot({ path: `../../tmp/shots/${shot}.png` })
    await page.keyboard.press("Escape")
    await dialog.waitFor({ state: "hidden", timeout: 15000 })
    return { name, text: text.slice(0, 2500) }
  }

  await page.getByRole("button", { name: "Only tell what would change" }).click()
  out.steps.push(await report("approve --dry-run", "pack-approve-dry"))

  await page.getByRole("button", { name: "Check this computer", exact: true }).click()
  out.steps.push(await report("doctor", "pack-doctor"))
  return out
}
