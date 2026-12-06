// The sources of the documentation search: folders and files the user names, expanded to the files the index
// takes. Pure: the folder listing is given, so a test needs no disk.

import { isSupportedFile } from "./extract.js"

/** Listing a folder; an empty list when it cannot be read. */
export type ListFolder = (folder: string) => Promise<readonly string[]>

/** True when the path ends in a name without an extension that the index takes: a folder, as far as we can tell. */
const looksLikeFile = (entry: string) => /\.[a-z0-9]{1,8}$/i.test(entry.split(/[\\/]/).pop() ?? "")

/**
 * Every file below the sources that the index takes (PDF, TXT, MD, RST, HTML), in name order and without doubles.
 * A source may be a file or a folder; a folder is read recursively; what cannot be read adds nothing.
 */
export async function collectFiles(sources: readonly string[], list: ListFolder, options: { readonly recursive?: boolean } = {}): Promise<string[]> {
  const files = new Set<string>()
  const walk = async (entry: string, depth: number): Promise<void> => {
    if (options.recursive === false && depth > 1) return
    const isFile = looksLikeFile(entry)
    const children = isFile ? [] : await safeList(entry, list)
    if (isFile || children.length === 0) {
      if (isSupportedFile(entry)) files.add(entry)
      return
    }
    for (const child of children) await walk(child, depth + 1)
  }
  for (const source of sources.map((source) => source.trim()).filter(Boolean)) await walk(source, 0)
  return [...files].sort()
}

async function safeList(folder: string, list: ListFolder) {
  try {
    return await list(folder)
  } catch {
    return []
  }
}

/** The sources to keep for the next indexing: the folders as they were named, and the files by themselves. */
export function rememberSources(sources: readonly string[], files: readonly string[]): string[] {
  return [...new Set(sources.map((source) => source.trim()).filter(Boolean))].filter((source) => looksLikeFile(source) === false || files.includes(source))
}
