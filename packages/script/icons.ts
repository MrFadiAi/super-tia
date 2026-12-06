#!/usr/bin/env bun
// Draws every icon of Super Tia from one source, packages/identity/supertia.svg: the app's favicons
// and touch icons, the desktop application icons of every channel (ico, icns, png), and the share
// card. Run it after changing the source; it overwrites the generated files.
//
//   bun run packages/script/icons.ts
import { mkdirSync, readdirSync, readFileSync, statSync, writeFileSync } from "node:fs"
import path from "node:path"
import sharp from "sharp"

const repository = path.resolve(import.meta.dirname, "../..")
const source = path.join(repository, "packages/identity/supertia.svg")
// A density that keeps the 1024-unit viewBox sharp at every size.
const density = (72 * 1024) / 700

/** The icon as PNG. `inset` scales the artwork down on a transparent canvas (macOS and adaptive icons). */
async function png(size: number, inset = 1) {
  const image = await sharp(source, { density }).resize(size, size).png().toBuffer()
  if (inset === 1) return image
  const inner = Math.round(size * inset)
  return sharp({
    create: { width: size, height: size, channels: 4, background: { r: 0, g: 0, b: 0, alpha: 0 } },
  })
    .composite([{ input: await sharp(image).resize(inner, inner).png().toBuffer(), gravity: "center" }])
    .png()
    .toBuffer()
}

/** A Windows icon: uncompressed 32-bit bitmaps, which every Windows shell and installer reads. */
async function ico(sizes: readonly number[]) {
  const images: Buffer[] = []
  for (const size of sizes) {
    const { data, info } = await sharp(await png(size)).ensureAlpha().raw().toBuffer({ resolveWithObject: true })
    const maskRow = Math.ceil(size / 32) * 4
    const header = Buffer.alloc(40)
    header.writeUInt32LE(40, 0)
    header.writeInt32LE(size, 4)
    header.writeInt32LE(size * 2, 8)
    header.writeUInt16LE(1, 12)
    header.writeUInt16LE(32, 14)
    header.writeUInt32LE(data.length + maskRow * size, 20)
    // Bottom-up rows of blue, green, red, alpha, then an all-opaque AND mask.
    const pixels = Buffer.alloc(data.length)
    const row = size * 4
    for (let y = 0; y < size; y++) {
      const from = (size - 1 - y) * row
      const to = y * row
      for (let x = 0; x < size; x++) {
        pixels[to + x * 4] = data[from + x * 4 + 2]
        pixels[to + x * 4 + 1] = data[from + x * 4 + 1]
        pixels[to + x * 4 + 2] = data[from + x * 4]
        pixels[to + x * 4 + 3] = data[from + x * 4 + 3]
      }
    }
    images.push(Buffer.concat([header, pixels, Buffer.alloc(maskRow * size)]))
  }
  const directory = Buffer.alloc(6 + 16 * sizes.length)
  directory.writeUInt16LE(1, 2)
  directory.writeUInt16LE(sizes.length, 4)
  let offset = directory.length
  images.forEach((image, index) => {
    const entry = 6 + index * 16
    directory[entry] = sizes[index]! % 256
    directory[entry + 1] = sizes[index]! % 256
    directory.writeUInt16LE(1, entry + 4)
    directory.writeUInt16LE(32, entry + 6)
    directory.writeUInt32LE(image.length, entry + 8)
    directory.writeUInt32LE(offset, entry + 12)
    offset += image.length
  })
  return Buffer.concat([directory, ...images])
}

/** A macOS icon: PNG payloads, with the artwork inset as macOS app icons are. */
async function icns(entries: readonly (readonly [type: string, size: number])[]) {
  const parts: Buffer[] = []
  for (const [type, size] of entries) {
    const image = await png(size, 0.8)
    const header = Buffer.alloc(8)
    header.write(type, 0, "ascii")
    header.writeUInt32BE(image.length + 8, 4)
    parts.push(header, image)
  }
  const header = Buffer.alloc(8)
  header.write("icns", 0, "ascii")
  header.writeUInt32BE(8 + parts.reduce((sum, part) => sum + part.length, 0), 4)
  return Buffer.concat([header, ...parts])
}

function write(file: string, data: Buffer) {
  mkdirSync(path.dirname(file), { recursive: true })
  writeFileSync(file, data)
}

const svg = readFileSync(source)

// 1. The mark itself, for anything that wants a plain image of it.
for (const [name, size] of [["mark-512x512.png", 512], ["mark-512x512-light.png", 512], ["mark-192x192.png", 192], ["mark-96x96.png", 96]] as const)
  write(path.join(repository, "packages/identity", name), await png(size))
for (const name of ["mark.svg", "mark-light.svg"]) write(path.join(repository, "packages/identity", name), svg)

// 2. The favicons and touch icons the app serves, in the design system's assets and in the app's
//    public folder (the public files used to be links to the assets, which a Windows checkout
//    without symlink rights turns into one-line text files).
const favicon = path.join(repository, "packages/ui/src/assets/favicon")
const publicDir = path.join(repository, "packages/app/public")
for (const directory of [favicon, publicDir]) {
  for (const name of ["favicon.ico", "favicon-v3.ico"]) write(path.join(directory, name), await ico([16, 32, 48, 64, 128, 256]))
  for (const name of ["favicon.svg", "favicon-v3.svg"]) write(path.join(directory, name), svg)
  for (const [name, size] of [
    ["favicon-96x96.png", 96],
    ["favicon-96x96-v3.png", 96],
    ["apple-touch-icon.png", 180],
    ["apple-touch-icon-v3.png", 180],
    ["web-app-manifest-192x192.png", 192],
    ["web-app-manifest-512x512.png", 512],
  ] as const)
    write(path.join(directory, name), await png(size))
}

// 3. The share card (the picture a chat or a social network shows for a link).
const mark = (await png(360)).toString("base64")
const card = `<svg xmlns="http://www.w3.org/2000/svg" width="1200" height="630" viewBox="0 0 1200 630">
  <defs>
    <linearGradient id="bg" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0" stop-color="#0B1E3F"/>
      <stop offset="1" stop-color="#0E8C7F"/>
    </linearGradient>
  </defs>
  <rect width="1200" height="630" fill="url(#bg)"/>
  <image href="data:image/png;base64,${mark}" x="120" y="135" width="360" height="360"/>
  <text x="540" y="322" font-family="Segoe UI, system-ui, -apple-system, sans-serif" font-size="96" font-weight="600" letter-spacing="-2" fill="#FFFFFF">Super Tia</text>
  <text x="544" y="396" font-family="Segoe UI, system-ui, -apple-system, sans-serif" font-size="32" font-weight="400" fill="#B4F5E6">The coding agent for Siemens TIA Portal</text>
</svg>`
const share = await sharp(Buffer.from(card)).png().toBuffer()
for (const name of ["social-share.png", "social-share-black.png"])
  write(path.join(repository, "packages/ui/src/assets/images", name), share)
for (const name of ["social-share.png", "social-share-zen.png"]) write(path.join(publicDir, name), share)

// 4. The desktop application icons. Every PNG that exists keeps its name and size; the foreground
//    of an adaptive icon and the macOS icon are inset as their platforms expect.
const icons = path.join(repository, "packages/desktop/icons")
function pngs(directory: string): string[] {
  return readdirSync(directory).flatMap((name) => {
    const target = path.join(directory, name)
    if (statSync(target).isDirectory()) return pngs(target)
    return name.endsWith(".png") ? [target] : []
  })
}
for (const channel of ["dev", "beta", "prod"]) {
  const directory = path.join(icons, channel)
  for (const file of pngs(directory)) {
    const { width } = await sharp(file).metadata()
    write(file, await png(width!, file.endsWith("_foreground.png") ? 0.6 : 1))
  }
  write(path.join(directory, "icon.ico"), await ico([16, 32, 48, 64, 128, 256]))
  write(
    path.join(directory, "icon.icns"),
    await icns([
      ["icp4", 16],
      ["icp5", 32],
      ["icp6", 64],
      ["ic07", 128],
      ["ic08", 256],
      ["ic09", 512],
      ["ic10", 1024],
      ["ic11", 32],
      ["ic12", 32],
      ["ic13", 256],
      ["ic14", 512],
    ]),
  )
  write(path.join(directory, "dock.png"), await png(256, 0.8))
}

console.log(`icons drawn from ${path.relative(repository, source)}`)
