// A small deterministic tokenizer. The Python host counted tokens with tiktoken (the cl100k_base BPE of GPT-4 and most
// embedding models); there is no tiktoken under Bun, and this heuristic approximates it closely enough to size chunks.
// Every rule below is a documented property of BPE vocabularies such as cl100k_base, so the estimate is right on average
// and identical on every machine:
// - a run of letters is one token per ten letters, rounded up: short common words are one word piece, long or rare words
//   are several ("the" 1, "configuration" 2)
// - a run of digits is one token per three digits, rounded up (vocabularies hold numbers up to three digits)
// - every CJK character is one token
// - spaces are free (a word piece usually carries its leading space), a tab is one token and a pair of line breaks is
//   one token, so N line breaks count as ceil(N / 2)
// - every other character is one token, except the two-character operators that are single tokens (== != <= >= <> ->
//   => // ** && || ++ -- << >> .. ::)
// The limits are listed in docs/search.md: counts drift by roughly 25 percent from tiktoken on prose, and a chunk of
// 500 estimated tokens holds about 450 to 650 real tokens.

export type LexicalToken = {
  readonly token: string
  /** Estimated BPE tokens this lexical token costs. */
  readonly cost: number
}

/** One character of a script that does not separate words with spaces. */
export const CJK_CHARACTER = /^[\p{Script=Han}\p{Script=Hiragana}\p{Script=Katakana}\p{Script=Hangul}\p{Script=Bopomofo}]$/u
const LETTER_RUN = /^\p{L}/u
const DIGIT_RUN = /^[0-9]/u
const WHITESPACE_RUN = /^\s/u
const SCAN = /[\p{L}\p{M}]+|[0-9]+|\s+|==|!=|<=|>=|<>|->|=>|\/\/|\*\*|&&|\|\||\+\+|--|<<|>>|\.\.|::|[\s\S]/gu

/** Splits text into lexical tokens (words, numbers, single CJK characters, whitespace runs, punctuation) with their cost. */
export function lexicalTokens(text: string): readonly LexicalToken[] {
  return Array.from(text.matchAll(SCAN), (match) => {
    const token = match[0]
    if (LETTER_RUN.test(token)) return letterTokens(token)
    if (DIGIT_RUN.test(token)) return [{ token, cost: Math.ceil(token.length / 3) }]
    if (WHITESPACE_RUN.test(token)) return [{ token, cost: whitespaceCost(token) }]
    return [{ token, cost: 1 }]
  }).flat()
}

/** Estimated number of BPE tokens in `text`. */
export function countTokens(text: string): number {
  return lexicalTokens(text).reduce((total, entry) => total + entry.cost, 0)
}

function letterTokens(run: string): readonly LexicalToken[] {
  const tokens: LexicalToken[] = []
  let word = ""
  const flush = () => {
    if (word === "") return
    tokens.push({ token: word, cost: Math.max(1, Math.ceil(Array.from(word).length / 10)) })
    word = ""
  }
  for (const character of run) {
    if (!CJK_CHARACTER.test(character)) {
      word += character
      continue
    }
    flush()
    tokens.push({ token: character, cost: 1 })
  }
  flush()
  return tokens
}

function whitespaceCost(run: string): number {
  const lineBreaks = run.match(/[\n\r]/g)?.length ?? 0
  const tabs = run.match(/\t/g)?.length ?? 0
  return Math.ceil(lineBreaks / 2) + tabs
}
