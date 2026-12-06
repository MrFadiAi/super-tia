// Turns a supported document file into pages of text: PDF page by page (1-based, empty pages dropped), every other
// type as a single page 1. Text files are decoded as UTF-8 and fall back to Latin-1 (the way the Python host read them;
// the decoder maps the bytes 0x80 to 0x9F as Windows-1252, which is what such files almost always are). HTML is stripped
// to readable text that keeps its block breaks, and its <title> becomes the document title. Other titles are the file
// stem with "_" and "-" replaced by spaces, title-cased the way Python's str.title() does it.
import { basename, extname } from "node:path"

export const SUPPORTED_EXTENSIONS = [".pdf", ".txt", ".md", ".markdown", ".rst", ".html", ".htm"] as const

export type Page = { readonly page: number; readonly text: string }
export type Document = {
  readonly source: string
  readonly title: string
  /** Pages of the document that carry text, in order. */
  readonly pages: readonly Page[]
  /** Number of pages of the source document (a PDF with blank pages counts them). */
  readonly pageCount: number
}

export function extensionOf(file: string): string {
  return extname(file).toLowerCase()
}

export function isSupportedFile(file: string): boolean {
  return (SUPPORTED_EXTENSIONS as readonly string[]).includes(extensionOf(file))
}

export function sourceName(file: string): string {
  return basename(file)
}

/** `file`'s title: the stem with "_" and "-" replaced by spaces, title-cased ("s7-1500_manual.pdf" -> "S7 1500 Manual"). */
export function titleFromStem(file: string): string {
  return titleCase(basename(file, extname(file)).replaceAll("_", " ").replaceAll("-", " "))
}

export async function readDocument(file: string): Promise<Document> {
  return documentFromBytes(file, new Uint8Array(await Bun.file(file).arrayBuffer()))
}

/**
 * Builds the document from the file's bytes. The type comes from the file's extension; unsupported types throw.
 * A PDF hands its bytes to the PDF engine, which consumes the buffer, so anything else that needs them (the content
 * hash) must read them first.
 */
export async function documentFromBytes(file: string, bytes: Uint8Array): Promise<Document> {
  const source = sourceName(file)
  const extension = extensionOf(file)
  if (!isSupportedFile(file)) throw new Error(`Unsupported file type: ${extension}. Supported: ${SUPPORTED_EXTENSIONS.join(", ")}`)
  if (extension === ".pdf") {
    const pdf = await pdfToPages(bytes)
    return { source, title: titleFromStem(source), pages: pdf.pages, pageCount: pdf.pageCount }
  }
  const text = decodeText(bytes).replaceAll("\r\n", "\n").replaceAll("\r", "\n")
  if (extension !== ".html" && extension !== ".htm") return { source, title: titleFromStem(source), pages: [{ page: 1, text }], pageCount: 1 }
  const html = htmlToText(text)
  return {
    source,
    title: html.title === "" ? titleFromStem(source) : html.title,
    pages: [{ page: 1, text: html.text }],
    pageCount: 1,
  }
}

export function decodeText(bytes: Uint8Array): string {
  if (bytes[0] === 0xff && bytes[1] === 0xfe) return new TextDecoder("utf-16le").decode(bytes)
  if (bytes[0] === 0xfe && bytes[1] === 0xff) return new TextDecoder("utf-16be").decode(bytes)
  const text = new TextDecoder("utf-8").decode(bytes)
  // A replacement character the file did not legitimately contain marks a byte sequence that is not UTF-8.
  const legit = Buffer.from(bytes.buffer, bytes.byteOffset, bytes.byteLength).includes(Buffer.from([0xef, 0xbf, 0xbd]))
  if (!text.includes("�") || legit) return text
  return new TextDecoder("latin1").decode(bytes)
}

/** Extracts the text of every PDF page. Loads the PDF engine (about 2 MB of JavaScript) on first use. */
export async function pdfToPages(bytes: Uint8Array): Promise<{ readonly pages: readonly Page[]; readonly pageCount: number }> {
  const { extractText, getDocumentProxy } = await import("unpdf")
  const pdf = await getDocumentProxy(bytes, { verbosity: 0 })
  const { totalPages, text } = await extractText(pdf, { mergePages: false as const })
  await pdf.loadingTask.destroy()
  const pages = text.flatMap((page, index) => (page.trim() === "" ? [] : [{ page: index + 1, text: page }]))
  return { pages, pageCount: totalPages }
}

const BLOCK_BREAK = "\u0000\u0000"
const LINE_BREAK = "\u0000"
const INLINE_TAG =
  /^<\/?(?:a|abbr|b|bdi|bdo|br|cite|code|data|dfn|em|i|kbd|mark|q|rp|rt|ruby|s|samp|small|span|strong|sub|sup|time|u|var|wbr|img|picture|source|ins|del|font|big|tt|input|button|select|textarea|map|area|object|iframe|audio|video|canvas|embed|link|meta)\b/i

/** Strips an HTML document to readable text: tags go, block elements leave blank lines, line elements a line break, table cells a space. */
export function htmlToText(html: string): { readonly title: string; readonly text: string } {
  const title = decodeEntities(html.match(/<title[^>]*>([^<]*)<\/title>/is)?.[1] ?? "").replace(/\s+/g, " ").trim()
  const marked = html
    .replace(/<!--[\s\S]*?-->/g, "")
    .replace(/<(script|style|noscript|template|svg|math|head)\b[^>]*>[\s\S]*?<\/\1\s*>/gi, "")
    .replace(/<![^>]*>/g, "")
    .replace(/<br\s*\/?>/gi, LINE_BREAK)
    .replace(/<hr\b[^>]*>/gi, BLOCK_BREAK)
    .replace(/<\/(?:td|th)\b[^>]*>/gi, " ")
    .replace(/<(?:td|th)\b[^>]*>/gi, "")
    .replace(/<\/?(?:tr|li|dt|dd|option|label|legend|caption|figcaption|summary)\b[^>]*>/gi, LINE_BREAK)
    .replace(/<[^>]*>/g, (tag) => (INLINE_TAG.test(tag) ? "" : BLOCK_BREAK))
    .replace(/[^<]+/g, (text) => decodeEntities(text).replace(/\s+/g, " "))
  const lines = marked.replaceAll(BLOCK_BREAK, "\n\n").replaceAll(LINE_BREAK, "\n").split("\n").map((line) => line.trim())
  return { title, text: lines.join("\n").replace(/\n{3,}/g, "\n\n").trim() }
}

const LATIN1_ENTITIES = "nbsp iexcl cent pound curren yen brvbar sect uml copy ordf laquo not shy reg macr deg plusmn sup2 sup3 acute micro para middot cedil sup1 ordm raquo frac14 frac12 frac34 iquest Agrave Aacute Acirc Atilde Auml Aring AElig Ccedil Egrave Eacute Ecirc Euml Igrave Iacute Icirc Iuml ETH Ntilde Ograve Oacute Ocirc Otilde Ouml times Oslash Ugrave Uacute Ucirc Uuml Yacute THORN szlig agrave aacute acirc atilde auml aring aelig ccedil egrave eacute ecirc euml igrave iacute icirc iuml eth ntilde ograve oacute ocirc otilde ouml divide oslash ugrave uacute ucirc uuml yacute thorn yuml".split(
  " ",
)
// The HTML 4 Latin-1 entities in code point order (160 to 255), plus the named entities manuals use most.
const NAMED_ENTITIES = new Map<string, string>(
  Object.entries({
    amp: "&",
    lt: "<",
    gt: ">",
    quot: '"',
    apos: "'",
    ndash: "–",
    mdash: "—",
    hellip: "…",
    lsquo: "‘",
    rsquo: "’",
    ldquo: "“",
    rdquo: "”",
    sbquo: "‚",
    bdquo: "„",
    lsaquo: "‹",
    rsaquo: "›",
    euro: "€",
    trade: "™",
    bull: "•",
    dagger: "†",
    Dagger: "‡",
    permil: "‰",
    prime: "′",
    Prime: "″",
    frasl: "⁄",
    oline: "‾",
    ne: "≠",
    le: "≤",
    ge: "≥",
    infin: "∞",
  }).concat(LATIN1_ENTITIES.map((name, index): [string, string] => [name, String.fromCharCode(160 + index)])),
)

export function decodeEntities(text: string): string {
  return text.replace(/&(#x[0-9a-f]+|#\d+|[a-z][a-z0-9]*);/gi, (entity, name: string) => {
    if (name[0] !== "#") return NAMED_ENTITIES.get(name) ?? entity
    const hex = name.slice(0, 2).toLowerCase() === "#x"
    const code = Number.parseInt(name.slice(hex ? 2 : 1), hex ? 16 : 10)
    return code <= 0x10ffff ? String.fromCodePoint(code) : entity
  })
}

/** Python's `str.title()`: a letter starts a word (and is upper-cased) when the character before it is not a letter. */
export function titleCase(text: string): string {
  let result = ""
  let previousIsLetter = false
  for (const character of text) {
    const isLetter = /\p{L}/u.test(character)
    result += isLetter && !previousIsLetter ? character.toUpperCase() : character.toLowerCase()
    previousIsLetter = isLetter
  }
  return result
}
