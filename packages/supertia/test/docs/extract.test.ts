import { describe, expect, test } from "bun:test"
import { decodeEntities, decodeText, documentFromBytes, htmlToText, isSupportedFile, pdfToPages, titleFromStem } from "../../src/docs/extract.js"
import { buildPdf } from "./pdf-fixture.js"

const bytes = (text: string) => new TextEncoder().encode(text)

describe("titles", () => {
  test("the stem with _ and - replaced by spaces, title-cased like Python's str.title()", () => {
    expect(titleFromStem("s7-1500_manual.pdf")).toBe("S7 1500 Manual")
    expect(titleFromStem("PROFINET-guide.MD")).toBe("Profinet Guide")
    expect(titleFromStem("tia-portal-v18_programming-guide.pdf")).toBe("Tia Portal V18 Programming Guide")
    // A digit ends a word for str.title(), so the letter after it starts one.
    expect(titleFromStem("abc2def.txt")).toBe("Abc2Def")
    expect(titleFromStem("don't.txt")).toBe("Don'T")
    expect(titleFromStem("Straße.txt")).toBe("Straße")
  })
})

describe("supported file types", () => {
  test("pdf, txt, md, markdown, rst, html and htm, case-insensitive, nothing else", () => {
    ;["a.pdf", "B.TXT", "c.Md", "d.markdown", "e.RST", "f.html", "g.HTM"].forEach((file) => expect(isSupportedFile(file)).toBe(true))
    ;["a.docx", "b.xlsx", "c.pdfx", "d", ".pdf", "e.pd"].forEach((file) => expect(isSupportedFile(file)).toBe(false))
  })

  test("an unsupported type is an error", async () => {
    await expect(documentFromBytes("test.xyz", bytes("content"))).rejects.toThrow("Unsupported file type")
  })
})

describe("text files", () => {
  test("the whole file is page 1", async () => {
    const document = await documentFromBytes("test.txt", bytes("Hello TIA Portal\n\nSecond paragraph."))
    expect(document).toEqual({ source: "test.txt", title: "Test", pages: [{ page: 1, text: "Hello TIA Portal\n\nSecond paragraph." }], pageCount: 1 })
  })

  test("markdown and rst are read as text", async () => {
    const markdown = await documentFromBytes("guide.md", bytes("# TIA Portal Guide\n\n## Setup\n\nConfigure hardware."))
    expect(markdown.pages[0]?.text).toContain("TIA Portal Guide")
    expect(markdown.title).toBe("Guide")
    const rst = await documentFromBytes("notes.rst", bytes("Notes about SCL\n=================\n\nA block is called in OB1."))
    expect(rst.pages[0]?.text).toContain("A block is called in OB1.")
  })

  test("line endings are normalised to line feeds", async () => {
    const document = await documentFromBytes("windows.txt", bytes("One\r\nTwo\r\n\r\nThree\r\n"))
    expect(document.pages[0]?.text).toBe("One\nTwo\n\nThree\n")
  })
})

describe("decodeText", () => {
  test("valid UTF-8 is kept, anything else falls back to Latin-1", () => {
    expect(decodeText(new Uint8Array([0x66, 0xc3, 0xbc, 0x72]))).toBe("für")
    expect(decodeText(new Uint8Array([0x66, 0xfc, 0x72, 0x20, 0x64, 0x65, 0x72]))).toBe("für der")
    // Bytes 0x80 to 0x9F decode as Windows-1252, which is what such files almost always are.
    expect(decodeText(new Uint8Array([0x31, 0x30, 0x20, 0x80]))).toBe("10 €")
    expect(decodeText(new Uint8Array([0x31, 0x30, 0x20, 0x93, 0x78, 0x94]))).toBe("10 “x”")
  })

  test("a replacement character the file legitimately contains is kept", () => {
    expect(decodeText(new Uint8Array([0x61, 0xef, 0xbf, 0xbd, 0x62]))).toBe("a�b")
  })

  test("a byte order mark decides UTF-8 or UTF-16", () => {
    expect(decodeText(new Uint8Array([0xef, 0xbb, 0xbf, 0x61]))).toBe("a")
    expect(decodeText(new Uint8Array([0xff, 0xfe, 0x41, 0x00, 0x42, 0x00]))).toBe("AB")
    expect(decodeText(new Uint8Array([0xfe, 0xff, 0x00, 0x41, 0x00, 0x42]))).toBe("AB")
    expect(decodeText(new Uint8Array())).toBe("")
  })
})

describe("htmlToText", () => {
  test("strips tags, scripts, styles and comments while keeping block breaks", () => {
    const html =
      "<!DOCTYPE html><html><head><meta charset='utf-8'><style>p { color: red }</style></head><body><h1>Screens</h1>" +
      "<p>The first&nbsp;paragraph with <b>bold</b> text.</p><script>alert('x')</script><!-- a comment -->" +
      "<ul><li>one<li>two</ul><table><tr><td>a</td><td>b</td></tr></table><div>last<br>line</div></body></html>"
    expect(htmlToText(html).text).toBe("Screens\n\nThe first paragraph with bold text.\n\none\ntwo\n\na b\n\nlast\nline")
    expect(htmlToText(html).title).toBe("")
  })

  test("uses the document title and collapses its whitespace", () => {
    expect(htmlToText("<html><head><title>  WinCC   Guide &amp;\n More </title></head><body>x</body></html>").title).toBe("WinCC Guide & More")
  })

  test("a document becomes one page titled by its <title>, else by its stem", async () => {
    const titled = await documentFromBytes("page.htm", bytes("<html><head><title>WinCC Guide</title></head><body><p>Body</p></body></html>"))
    expect(titled.title).toBe("WinCC Guide")
    expect(titled.pages).toEqual([{ page: 1, text: "Body" }])
    const untitled = await documentFromBytes("page.htm", bytes("<p>No title here</p>"))
    expect(untitled.title).toBe("Page")
    const empty = await documentFromBytes("my-page.html", bytes("<html><head><title>  </title></head><body><p>x</p></body></html>"))
    expect(empty.title).toBe("My Page")
  })

  test("decodes the entities manuals use, and leaves unknown ones alone", () => {
    expect(decodeEntities("&amp; &lt; &gt; &quot; &#39; &apos;")).toBe(`& < > " ' '`)
    expect(decodeEntities("Gr&ouml;&szlig;e Ger&auml;te: &plusmn;5 &deg;C, &#65;&#x42;")).toBe("Größe Geräte: ±5 °C, AB")
    expect(decodeEntities("&bogus; &#x110000; a &amp b")).toBe("&bogus; &#x110000; a &amp b")
  })
})

describe("pdf", () => {
  test("extracts the text of every page, 1-based, dropping empty pages", async () => {
    const pdf = buildPdf([{ text: "Hello TIA Portal." }, { text: "   " }, { text: "Third page, compressed: äöü.", compress: true }])
    const document = await documentFromBytes("manual.pdf", pdf)
    expect(document).toEqual({
      source: "manual.pdf",
      title: "Manual",
      pages: [
        { page: 1, text: "Hello TIA Portal." },
        { page: 3, text: "Third page, compressed: äöü." },
      ],
      pageCount: 3,
    })
  })

  test("a broken xref table is recovered", async () => {
    const pages = await pdfToPages(buildPdf([{ text: "Recovered text." }], { breakXref: true }))
    expect(pages.pages).toEqual([{ page: 1, text: "Recovered text." }])
  })

  test("garbage is an error, never a crash", async () => {
    await expect(pdfToPages(new Uint8Array([1, 2, 3, 4, 5, 6, 7, 8]))).rejects.toThrow()
    await expect(pdfToPages(new Uint8Array())).rejects.toThrow()
  })
})
