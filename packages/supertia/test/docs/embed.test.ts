import { afterAll, describe, expect, test } from "bun:test"
import { createEmbedder, normalizeEmbeddingsUrl, OFFLINE_DIMS, offlineVector, OPENAI_BATCH_SIZE, parseEmbeddings } from "../../src/docs/embed.js"
import { startFakeEndpoint, vectorOf } from "./fake-endpoint.js"

const dot = (a: Float32Array, b: Float32Array) => a.reduce((sum, value, index) => sum + value * b[index]!, 0)

describe("offline embedding", () => {
  test("deterministic, 512 dimensions, unit length", () => {
    const a = offlineVector("PROFINET device name assignment")
    const b = offlineVector("PROFINET device name assignment")
    expect(a.length).toBe(OFFLINE_DIMS)
    expect(Array.from(a)).toEqual(Array.from(b))
    expect(Math.hypot(...a)).toBeCloseTo(1, 5)
    expect(offlineVector("")).toEqual(new Float32Array(OFFLINE_DIMS))
    expect(offlineVector("!!! ,,,")).toEqual(new Float32Array(OFFLINE_DIMS))
  })

  test("ranks shared wording above unrelated text", () => {
    const query = offlineVector("profinet device name")
    const guide = offlineVector("Assign the PROFINET device name in the device view before going online.")
    const cooking = offlineVector("Cooking pasta takes ten minutes. Boil water, add salt and wait.")
    expect(dot(query, guide)).toBeGreaterThan(0.3)
    expect(dot(query, guide)).toBeGreaterThan(dot(query, cooking) + 0.2)
  })

  test("case and punctuation do not matter; a repeated word stays close to the single word", () => {
    expect(offlineVector("Device Name!")).toEqual(offlineVector("device name"))
    // "motor motor motor" adds one bigram feature, so most of the vector is still the word itself.
    expect(dot(offlineVector("motor"), offlineVector("motor motor motor"))).toBeGreaterThan(0.7)
  })
})

describe("normalizeEmbeddingsUrl", () => {
  test("ends in /embeddings whatever the base URL looks like", () => {
    expect(normalizeEmbeddingsUrl("http://x/v1")).toBe("http://x/v1/embeddings")
    expect(normalizeEmbeddingsUrl("http://x/v1/")).toBe("http://x/v1/embeddings")
    expect(normalizeEmbeddingsUrl("http://x/v1/embeddings")).toBe("http://x/v1/embeddings")
    expect(normalizeEmbeddingsUrl("http://x/v1/embeddings/")).toBe("http://x/v1/embeddings")
    expect(normalizeEmbeddingsUrl("http://x")).toBe("http://x/embeddings")
    expect(normalizeEmbeddingsUrl("http://x/")).toBe("http://x/embeddings")
  })
})

describe("createEmbedder", () => {
  test("none is the built-in offline embedding", async () => {
    const embedder = createEmbedder({ type: "none" })
    expect(embedder.identity).toBe("offline")
    expect(embedder.model).toBe("offline")
    expect(embedder.dims).toBe(OFFLINE_DIMS)
    expect(await embedder.probe()).toBe(OFFLINE_DIMS)
  })

  test("an OpenAI-compatible embedding needs a base URL and a model", () => {
    expect(() => createEmbedder({ type: "openai", baseUrl: " ", model: "m" })).toThrow(TypeError)
    expect(() => createEmbedder({ type: "openai", baseUrl: "http://x", model: "" })).toThrow(TypeError)
    expect(createEmbedder({ type: "openai", baseUrl: "http://x/v1/", model: " m " }).identity).toBe("http://x/v1/embeddings m")
  })
})

describe("OpenAI-compatible client", () => {
  const endpoint = startFakeEndpoint()
  afterAll(() => endpoint.stop())
  const embedder = (baseUrl = `${endpoint.url}/v1`) => createEmbedder({ type: "openai", baseUrl, model: "test-embedding", apiKey: "sk-test" })
  const requested = (from: number) => endpoint.requests.slice(from)

  test("posts { model, input } with the bearer token and returns one vector per text, in order", async () => {
    const vectors = await embedder().embed(["b", "a"])
    expect(vectors.map((vector) => Array.from(vector))).toEqual([vectorOf("b"), vectorOf("a")])
    expect(requested(0)).toEqual([
      { path: "/v1/embeddings", body: { model: "test-embedding", input: ["b", "a"] }, authorization: "Bearer sk-test" },
    ])
  })

  test("sends no Authorization header without a key, and accepts every base URL shape", async () => {
    const from = endpoint.requests.length
    for (const baseUrl of [`${endpoint.url}/v1/`, `${endpoint.url}/v1/embeddings`, `${endpoint.url}/v1/embeddings/`]) {
      expect((await createEmbedder({ type: "openai", baseUrl, model: "m" }).embed(["k"])).map((vector) => Array.from(vector))).toEqual([vectorOf("k")])
    }
    expect(requested(from).map((request) => request.path)).toEqual(["/v1/embeddings", "/v1/embeddings", "/v1/embeddings"])
    expect(requested(from).every((request) => request.authorization === null)).toBe(true)
  })

  test("batches more than 64 texts into requests of 64 and keeps the order", async () => {
    expect(OPENAI_BATCH_SIZE).toBe(64)
    const texts = Array.from({ length: 130 }, (_, index) => `t${index}`)
    const from = endpoint.requests.length
    const vectors = await embedder().embed(texts)
    expect(vectors).toHaveLength(130)
    expect(vectors.map((vector) => Array.from(vector))).toEqual(texts.map((text) => vectorOf(text)))
    expect(requested(from).map((request) => request.body.input.length)).toEqual([64, 64, 2])
  })

  test("embeds every text once: repeats within a batch and across calls are served from the cache", async () => {
    const once = embedder()
    const from = endpoint.requests.length
    const out = await once.embed(["a", "a", "b", "a"])
    expect(out.map((vector) => Array.from(vector))).toEqual([vectorOf("a"), vectorOf("a"), vectorOf("b"), vectorOf("a")])
    expect(requested(from).map((request) => request.body.input)).toEqual([["a", "b"]])
    const mixed = await once.embed(["b", "c", "a"])
    expect(mixed.map((vector) => Array.from(vector))).toEqual([vectorOf("b"), vectorOf("c"), vectorOf("a")])
    expect(requested(from).map((request) => request.body.input)).toEqual([["a", "b"], ["c"]])
    expect((await once.embed(["a", "b"])).length).toBe(2)
    expect(requested(from).length).toBe(2)
    expect(await embedder().embed([])).toEqual([])
    expect(requested(from).length).toBe(2)
  })

  test("fails loudly when the vector count does not match the input count", async () => {
    endpoint.respond = (input) => ({ data: input.slice(1).map((text, index) => ({ index, embedding: vectorOf(text) })) })
    const short = await embedder().embed(["x1", "x2", "x3"]).catch((error: Error) => error.message)
    expect(short).toContain("returned 2 vectors for 3 inputs — counts must match")
    endpoint.respond = () => ({ data: [] })
    expect(await embedder().embed(["x4"]).catch((error: Error) => error.message)).toContain("returned 0 vectors for 1 inputs")
    endpoint.respond = () => ({})
    expect(await embedder().embed(["x5"]).catch((error: Error) => error.message)).toContain("returned 0 vectors for 1 inputs")
  })

  test("sorts by index and rejects duplicate or out-of-range indices", async () => {
    // A provider answers out of order: position k carries the vector of input k, labelled with its index.
    endpoint.respond = (input) => ({ data: input.map((_, index) => ({ index, embedding: vectorOf(input[index]!) })).reverse() })
    const reversed = await embedder().embed(["y1", "y2", "y3"])
    expect(reversed.map((vector) => Array.from(vector))).toEqual([vectorOf("y1"), vectorOf("y2"), vectorOf("y3")])
    endpoint.respond = () => ({ data: [{ index: 0, embedding: vectorOf("d") }, { index: 0, embedding: vectorOf("d") }] })
    expect(await embedder().embed(["y4", "y5"]).catch((error: Error) => error.message)).toContain("duplicate or out-of-range indices")
    endpoint.respond = () => ({ data: [{ index: 0, embedding: vectorOf("d") }, { index: 7, embedding: vectorOf("d") }] })
    expect(await embedder().embed(["y6", "y7"]).catch((error: Error) => error.message)).toContain("duplicate or out-of-range indices")
  })

  test("rejects vectors without numbers or of different lengths", async () => {
    expect(() => parseEmbeddings({ data: [{ embedding: ["a"] }] }, 1, "m")).toThrow("returned no numbers for input 0")
    expect(() => parseEmbeddings({ data: [{ embedding: [1, 2] }, { embedding: [1] }] }, 2, "m")).toThrow("vectors of different lengths")
    endpoint.respond = () => ({ data: [{ index: 0, embedding: [Number.NaN, 1] }] })
    expect(await embedder().embed(["z1"]).catch((error: Error) => error.message)).toContain("returned no numbers for input 0")
  })

  test("fails loudly on HTTP errors", async () => {
    endpoint.status = 401
    const message = await embedder().embed(["denied"]).catch((error: Error) => error.message)
    expect(message).toContain("HTTP 401")
    endpoint.status = 200
  })

  test("rejects an endpoint that changes its dimensions between calls", async () => {
    endpoint.respond = (input) => ({ data: input.map((text, index) => ({ index, embedding: [...vectorOf(text), 0] })) })
    const wide = embedder()
    await wide.embed(["w1"])
    await wide.embed(["w2"])
    expect(wide.dims).toBe(9)
    endpoint.respond = (input) => ({ data: input.map((text, index) => ({ index, embedding: vectorOf(text) })) })
    expect(await wide.embed(["w3"]).catch((error: Error) => error.message)).toContain("changed its dimensions from 9 to 8")
  })

  test("probe asks the dimensions once, and they are known after that", async () => {
    const once = embedder()
    const from = endpoint.requests.length
    expect(once.dims).toBeNull()
    expect(await once.probe()).toBe(8)
    expect(await once.probe()).toBe(8)
    expect(once.dims).toBe(8)
    expect(requested(from).map((request) => request.body.input)).toEqual([["__warmup__"]])
  })
})
