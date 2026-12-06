// A local OpenAI-compatible /v1/embeddings endpoint. Every request is recorded; the answer is one unit vector per
// text, derived from the text, unless a test changes `respond`, `status` or `dims`.
export type FakeRequest = {
  readonly path: string
  readonly body: { readonly model: string; readonly input: string[] }
  readonly authorization: string | null
}

export type FakeEndpoint = {
  readonly url: string
  readonly requests: readonly FakeRequest[]
  respond: (input: string[], model: string) => unknown
  status: number
  stop(): void
}

/** A unit vector of `dims` dimensions derived from the text's characters, rounded to float32 as the client stores it. */
export function vectorOf(text: string, dims = 8): number[] {
  const vector = new Float32Array(dims)
  for (let i = 0; i < text.length; i++) vector[i % dims] = (vector[i % dims] ?? 0) + text.charCodeAt(i)
  const norm = Math.hypot(...vector) || 1
  return Array.from(vector, (value) => Math.fround(value / norm))
}

export function startFakeEndpoint(respond: (input: string[], model: string) => unknown = (input) => vectorAnswer(input)): FakeEndpoint {
  const requests: FakeRequest[] = []
  const state = { respond, status: 200 }
  const handle = Bun.serve({
    hostname: "127.0.0.1",
    port: 0,
    async fetch(request) {
      const url = new URL(request.url)
      if (url.pathname !== "/v1/embeddings") return new Response("not found", { status: 404 })
      const body = (await request.json()) as { model: string; input: string[] }
      requests.push({ path: url.pathname, body, authorization: request.headers.get("authorization") })
      return Response.json(state.respond(body.input, body.model), { status: state.status })
    },
  })
  return {
    url: handle.url.href.replace(/\/$/, ""),
    requests,
    get respond() {
      return state.respond
    },
    set respond(value) {
      state.respond = value
    },
    get status() {
      return state.status
    },
    set status(value) {
      state.status = value
    },
    stop: () => handle.stop(true),
  }
}

export function vectorAnswer(input: string[], dims = 8) {
  return { data: input.map((text, index) => ({ index, embedding: vectorOf(text, dims) })) }
}

/** Three fixed 8-dimensional unit vectors so that distances are exact: near = 0, target = 0.4, far = 1 to "query". */
const NEAR = [1, 0, 0, 0, 0, 0, 0, 0]
const TARGET = [0.6, 0.8, 0, 0, 0, 0, 0, 0]
const FAR = [0, 0, 1, 0, 0, 0, 0, 0]
const fixedVector = (text: string) => (text.startsWith("query") ? NEAR : text.startsWith("near") ? NEAR : text.startsWith("target") ? TARGET : FAR)

export const fixedVectors = {
  NEAR,
  TARGET,
  FAR,
  respond: (input: string[]) => ({ data: input.map((text, index) => ({ index, embedding: fixedVector(text) })) }),
}
