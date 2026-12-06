// Reports the dialogs the packaged app shows now, with their text and buttons.
export default async (page) => {
  const dialogs = await page.evaluate(() =>
    [...document.querySelectorAll('[role="dialog"]')].map((dialog) => ({
      text: (dialog.innerText ?? "").slice(0, 1500),
      buttons: [...dialog.querySelectorAll("button")].map((node) => `${node.innerText.trim() || node.getAttribute("aria-label") || "(icon)"}${node.disabled ? " [off]" : ""}`),
      testid: [...dialog.querySelectorAll("[data-testid]")].map((node) => node.getAttribute("data-testid")),
    })),
  )
  await page.screenshot({ path: "../../tmp/shots/pack-dialogs.png" })
  return { count: dialogs.length, dialogs }
}
