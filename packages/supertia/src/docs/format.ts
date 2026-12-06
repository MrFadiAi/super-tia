// The texts of the two agent tools, byte for byte as in inventory sections 3.3 and 8.6.
import type { DocInfo, SearchHit } from "./types.js"

export const NO_RESULTS_TEXT = "No relevant documentation found for the query."
export const NO_DOCUMENTS_TEXT = "No documents are currently indexed."

/** `search_docs`: a header, then every excerpt (three lines) followed by two newlines, the last one included. */
export function formatResults(query: string, hits: readonly SearchHit[]): string {
  if (hits.length === 0) return NO_RESULTS_TEXT
  const header = `📚 Found ${hits.length} relevant excerpts for: "${query}"\n\n`
  const excerpts = hits.map((hit, index) => {
    const label = hit.title === "" ? hit.source : `${hit.title} (${hit.source})`
    return `--- Excerpt ${index + 1} ---\n📖 Source: ${label}, Page ${hit.page} (relevance: ${(1 - hit.distance).toFixed(2)})\n${hit.text}\n\n`
  })
  return header + excerpts.join("")
}

/** `list_indexed_docs`: one line per document. */
export function formatDocList(docs: readonly DocInfo[]): string {
  if (docs.length === 0) return NO_DOCUMENTS_TEXT
  return [
    `Indexed documents (${docs.length}):`,
    ...docs.map((doc) => `- ${doc.source} (${doc.title === "" ? doc.source : doc.title}) — ${doc.chunks} chunks, ${doc.pages} pages`),
  ].join("\n")
}
