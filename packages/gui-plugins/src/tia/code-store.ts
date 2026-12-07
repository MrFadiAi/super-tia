/**
 * The store behind "See code": the last code block the user opened from the timeline, per session key. Window-local
 * only — a large STL or XML dump is never persisted, and a second "See code" of a session replaces its previous
 * entry, so nothing accumulates. The layout stores the `tia:code` tab itself across reloads; when the store is empty
 * (a fresh window), the tab shows its empty state instead of code. Create one per plugin instance in `setup`:
 * module state would survive disable/reload and leak across windows.
 */
export type StoredCode = { readonly code: string; readonly language: string }

export type BlockStore = {
  /** Stores (or replaces) the shown block of a session key. */
  put(key: string, block: StoredCode): void
  /** The shown block of a session key, or undefined when none was stored in this window. */
  get(key: string): StoredCode | undefined
}

/** Creates a block store over its own private map. */
export function createBlockStore(): BlockStore {
  const blocks = new Map<string, StoredCode>()

  return {
    put(key: string, block: StoredCode) {
      blocks.set(key, { code: block.code, language: block.language })
    },
    get(key: string) {
      return blocks.get(key)
    },
  }
}
