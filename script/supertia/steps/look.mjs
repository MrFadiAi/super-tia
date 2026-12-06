// Looks at the page of the packaged app: its address, its title, the text it shows, and a screenshot.
export default async (page) => {
  const text = await page.evaluate(() => document.body.innerText)
  await page.screenshot({ path: "../../tmp/shots/pack-start.png" })
  return { url: page.url(), title: await page.title(), text: text.slice(0, 1800) }
}
