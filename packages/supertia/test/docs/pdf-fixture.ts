// Builds small, valid PDF files by hand (no library): one Helvetica text object per page, optional Flate compression,
// and an optional off-by-one xref offset to exercise recovery. Returns the file's bytes.
import { deflateSync } from "node:zlib"

type Page = { readonly text: string; readonly compress?: boolean }

const escape = (text: string) => text.replaceAll("\\", "\\\\").replaceAll("(", "\\(").replaceAll(")", "\\)")

type Part = string | Uint8Array

export function buildPdf(pages: readonly Page[], options: { readonly breakXref?: boolean } = {}): Uint8Array {
  const objects: Part[][] = []
  const pageIds = pages.map((_, index) => 4 + index * 2)
  objects.push(["<< /Type /Catalog /Pages 2 0 R >>"])
  objects.push([`<< /Type /Pages /Kids [${pageIds.map((id) => `${id} 0 R`).join(" ")}] /Count ${pageIds.length} >>`])
  objects.push(["<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"])
  pages.forEach((page, index) => {
    const stream = `BT /F1 12 Tf 72 700 Td (${escape(page.text)}) Tj ET`
    const body = page.compress ? deflateSync(Buffer.from(stream, "latin1")) : Buffer.from(stream, "latin1")
    const filter = page.compress ? " /Filter /FlateDecode" : ""
    objects.push([
      `<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents ${(pageIds[index] ?? 0) + 1} 0 R /Resources << /Font << /F1 3 0 R >> >> >>`,
    ])
    objects.push([`<< /Length ${body.length}${filter} >>\nstream\n`, body, "\nendstream"])
  })
  const chunks: Part[] = ["%PDF-1.4\n"]
  const offsets: number[] = []
  const byteLength = () => chunks.reduce((total, part) => total + (typeof part === "string" ? Buffer.byteLength(part, "latin1") : part.length), 0)
  objects.forEach((parts, index) => {
    offsets.push(byteLength())
    chunks.push(`${index + 1} 0 obj `, ...parts, "\nendobj\n")
  })
  const xref = byteLength()
  chunks.push(`xref\n0 ${objects.length + 1}\n0000000000 65535 f \n`)
  offsets.forEach((offset) => chunks.push(`${String(offset).padStart(10, "0")} 00000 n \n`))
  chunks.push(`trailer\n<< /Size ${objects.length + 1} /Root 1 0 R >>\nstartxref\n${xref + (options.breakXref ? 7 : 0)}\n%%EOF\n`)
  return Buffer.concat(chunks.map((part) => (typeof part === "string" ? Buffer.from(part, "latin1") : Buffer.from(part))))
}
