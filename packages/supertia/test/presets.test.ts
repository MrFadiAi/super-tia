import { describe, expect, test } from "bun:test"
import { GLM_MODELS, MCP_PRESETS, SECRETS, glmEndpointOf, glmPreset, mcpPreset } from "../src/presets.js"

describe("MCP presets", () => {
  test("the servers TIA Agent used are presets, and tia-portal is not among them", () => {
    expect(MCP_PRESETS.map((preset) => preset.id)).toEqual([
      "oaphub-search",
      "oaphub-fetch",
      "oaphub-uploader",
      "zai-web-search",
      "zai-web-reader",
      "zread",
      "zai-mcp-server",
    ])
    for (const preset of MCP_PRESETS) {
      if (preset.secret) expect(SECRETS[preset.secret].name.length).toBeGreaterThan(5)
    }
  })

  test("the OAPHUB servers take the token as it is, in the Authorization header", () => {
    const search = mcpPreset("oaphub-search", { "oaphub-token": " abc123 " })
    expect(search?.config).toEqual({
      type: "remote",
      url: "https://proxy.oaphub.ai/v1/mcp/246152813338427392",
      headers: { Authorization: "abc123" },
    })
    expect(mcpPreset("OAPHUB-Fetch", { "oaphub-token": "t" })?.config).toMatchObject({
      url: "https://proxy.oaphub.ai/v1/mcp/211429649924751360",
    })
    expect(mcpPreset("oaphub-fetch")).toBeUndefined()
    expect(mcpPreset("oaphub-fetch", { "oaphub-token": "   " })).toBeUndefined()
  })

  test("the file uploader needs nothing, the z.ai servers the key as a Bearer", () => {
    expect(mcpPreset("oaphub-uploader")?.config).toEqual({ type: "local", command: ["npx", "@oaphub/file-uploader-mcp"] })
    expect(mcpPreset("zai-web-search", { "zai-key": "k" })?.config).toEqual({
      type: "remote",
      url: "https://api.z.ai/api/mcp/web_search_prime/mcp",
      headers: { Authorization: "Bearer k" },
    })
    expect(mcpPreset("zai-web-reader", { "zai-key": "k" })?.config).toMatchObject({ url: "https://api.z.ai/api/mcp/web_reader/mcp" })
    expect(mcpPreset("zread", { "zai-key": "k" })?.config).toMatchObject({ url: "https://api.z.ai/api/mcp/zread/mcp" })
    expect(mcpPreset("zai-mcp-server", { "zai-key": "k" })?.config).toEqual({
      type: "local",
      command: ["npx", "-y", "@z_ai/mcp-server"],
      environment: { Z_AI_MODE: "ZAI", Z_AI_API_KEY: "k" },
    })
    expect(mcpPreset("zread")).toBeUndefined()
  })

  test("a token does not stand in for a key, and an unknown name is no preset", () => {
    expect(mcpPreset("zread", { "oaphub-token": "t" })).toBeUndefined()
    expect(mcpPreset("oaphub-fetch", { "zai-key": "k" })).toBeUndefined()
    expect(mcpPreset("no-such-preset", { "zai-key": "k" })).toBeNull()
  })
})

describe("the z.ai GLM preset", () => {
  test("the catalogue provider needs the key only, and starts with GLM-5.4 thinking", () => {
    const preset = glmPreset(" my-key ")
    expect(preset.provider).toBe("zai")
    expect(preset.config).toEqual({ settings: { apiKey: "my-key" } })
    expect(preset.model).toBe(`zai/${GLM_MODELS[0]}#high`)
    expect(glmPreset("").config).toEqual({})
  })

  test("the Anthropic endpoint of z.ai, the way TIA Agent reached GLM: 128k output, header, thinking budgets", () => {
    const preset = glmPreset("k", "anthropic")
    expect(preset.provider).toBe("zai-glm")
    expect(preset.model).toBe("zai-glm/glm-5.4#high")
    const config = preset.config as { canonical: string; settings: Record<string, string>; headers: Record<string, string>; models: Record<string, Record<string, unknown>> }
    expect(config.canonical).toBe("anthropic")
    expect(config.settings).toEqual({ baseURL: "https://api.z.ai/api/anthropic/v1", apiKey: "k" })
    expect(config.headers).toEqual({ "anthropic-beta": "output-128k-2025-02-19" })
    expect(Object.keys(config.models)).toEqual([...GLM_MODELS])
    expect(config.models["glm-5.4"]).toEqual({
      name: "GLM-5.4",
      limit: { context: 1_000_000, output: 128_000 },
      capabilities: { reasoning: { supported: true, budget: { min: 16_000, max: 32_000 } } },
    })
  })

  test("the address of a model of TIA Agent says whether it is a GLM of z.ai", () => {
    expect(glmEndpointOf("https://api.z.ai/api/anthropic/v1")).toBe("anthropic")
    expect(glmEndpointOf("https://api.z.ai/api/anthropic/v1/")).toBe("anthropic")
    expect(glmEndpointOf("https://api.z.ai/api/paas/v4")).toBe("catalogue")
    expect(glmEndpointOf("https://api.z.ai/api/coding/paas/v4/")).toBe("catalogue")
    expect(glmEndpointOf("https://api.anthropic.com")).toBeUndefined()
    expect(glmEndpointOf(undefined)).toBeUndefined()
  })
})
