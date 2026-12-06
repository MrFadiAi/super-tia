// In the packaged app, on the first screen (a new session of the Default Project): open the project picker with the
// command, look at its cards, and close it again. Nothing is approved or asked here: both need the person at the
// computer.
export default async (page) => {
  const palette = page.locator('[role="dialog"] input[role="combobox"]')
  if (!(await palette.isVisible().catch(() => false))) {
    await page.keyboard.press("Control+k")
    await palette.waitFor({ timeout: 15000 })
  }
  await palette.fill("bind a session")
  await page.waitForTimeout(800)
  const options = await page.locator('[role="option"]').evaluateAll((nodes) => nodes.map((node) => node.innerText.replace(/\n/g, " | ").slice(0, 90)))
  await page.keyboard.press("Enter")

  const dialog = page.getByRole("dialog")
  await dialog.waitFor({ timeout: 20000 })
  // The cards are there once the scan answered.
  await dialog.locator('[role="radio"], [data-testid="tia-picker-trust"]').first().waitFor({ timeout: 120000 })
  await page.waitForTimeout(5000)
  const buttons = await dialog.getByRole("button").evaluateAll((nodes) =>
    nodes.map((node) => `${node.innerText.trim() || node.getAttribute("aria-label") || "(icon)"}${node.disabled ? " [off]" : ""}`),
  )
  await page.screenshot({ path: "../../tmp/shots/pack-picker.png" })
  const text = await dialog.innerText()
  return { options, text: text.slice(0, 1800), buttons }
}
