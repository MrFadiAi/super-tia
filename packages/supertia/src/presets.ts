// The presets of Super Tia: the MCP servers tia-agent worked with, and the z.ai GLM models, each added with
// one key or token instead of a form. Pure: the settings page and the agent's tia_setup tool both use them.

import type { Mcp } from "@opencode/schema/mcp"

/** What a preset needs from the user. */
export type Secret = "oaphub-token" | "zai-key"

export const SECRETS: Readonly<Record<Secret, { readonly name: string; readonly help: string }>> = {
  "oaphub-token": {
    name: "OAPHUB access token",
    help: "The access token of your OAPHUB account. TIA Agent kept it in its MCP settings as the Authorization header.",
  },
  "zai-key": {
    name: "z.ai API key",
    help: "The API key of your z.ai account. It is the key TIA Agent used for GLM.",
  },
}

export type Preset = {
  /** The name of the server in the configuration. */
  readonly id: string
  readonly name: string
  readonly description: string
  readonly secret?: Secret
}

const OAPHUB = "https://proxy.oaphub.ai/v1/mcp"

/** The MCP servers TIA Agent used (decision D13 of the design). `tia-portal` is not among them: Super Tia starts it itself. */
export const MCP_PRESETS: readonly Preset[] = [
  {
    id: "oaphub-search",
    name: "OAPHUB Search",
    description: "Search the knowledge base of OAPHUB for TIA Portal questions and answers.",
    secret: "oaphub-token",
  },
  {
    id: "oaphub-fetch",
    name: "OAPHUB Fetch",
    description: "Read a page of OAPHUB: the full text of a search result.",
    secret: "oaphub-token",
  },
  {
    id: "oaphub-uploader",
    name: "OAPHUB File Uploader",
    description: "Upload files from the chat to OAPHUB.",
  },
  {
    id: "zai-web-search",
    name: "z.ai Web Search",
    description: "Search the web with z.ai.",
    secret: "zai-key",
  },
  {
    id: "zai-web-reader",
    name: "z.ai Web Reader",
    description: "Read a web page as text with z.ai.",
    secret: "zai-key",
  },
  {
    id: "zread",
    name: "z.ai zread",
    description: "Read and search the documentation of libraries and frameworks.",
    secret: "zai-key",
  },
  {
    id: "zai-mcp-server",
    name: "z.ai MCP Server",
    description: "The tools of the z.ai command line: utility and developer tools that need no model.",
    secret: "zai-key",
  },
]

export type McpPreset = { readonly id: string; readonly config: Mcp.ServerConfig }

/**
 * The server configuration of an MCP preset. Null for no known preset; undefined when the user gave no token or
 * key (the preset's `secret` says which one).
 */
export function mcpPreset(id: string, secrets: Readonly<Partial<Record<Secret, string>>> = {}): McpPreset | undefined | null {
  const token = secrets["oaphub-token"]?.trim()
  const key = secrets["zai-key"]?.trim()
  switch (id.trim().toLowerCase()) {
    case "oaphub-search":
      return token ? { id, config: { type: "remote", url: `${OAPHUB}/246152813338427392`, headers: { Authorization: token } } } : undefined
    case "oaphub-fetch":
      return token ? { id, config: { type: "remote", url: `${OAPHUB}/211429649924751360`, headers: { Authorization: token } } } : undefined
    case "oaphub-uploader":
      return { id, config: { type: "local", command: ["npx", "@oaphub/file-uploader-mcp"] } }
    case "zai-web-search":
      return key ? { id, config: { type: "remote", url: "https://api.z.ai/api/mcp/web_search_prime/mcp", headers: { Authorization: `Bearer ${key}` } } } : undefined
    case "zai-web-reader":
      return key ? { id, config: { type: "remote", url: "https://api.z.ai/api/mcp/web_reader/mcp", headers: { Authorization: `Bearer ${key}` } } } : undefined
    case "zread":
      return key ? { id, config: { type: "remote", url: "https://api.z.ai/api/mcp/zread/mcp", headers: { Authorization: `Bearer ${key}` } } } : undefined
    case "zai-mcp-server":
      return key
        ? { id, config: { type: "local", command: ["npx", "-y", "@z_ai/mcp-server"], environment: { Z_AI_MODE: "ZAI", Z_AI_API_KEY: key } } }
        : undefined
    default:
      return null
  }
}

// ------------------------------------------------------------------ z.ai GLM

/** How the GLM models of z.ai are reached. */
export type GlmEndpoint = "catalogue" | "anthropic"

/** The models of the preset; GLM-5.4 is what TIA Agent used. The first one is the model to start with. */
export const GLM_MODELS = ["glm-5.4", "glm-5.3"] as const

/** The z.ai endpoint that speaks the Anthropic protocol: the one TIA Agent used. */
// The route appends only "/messages" to the base URL, so the version segment belongs in it.
export const GLM_ANTHROPIC_URL = "https://api.z.ai/api/anthropic/v1"

/** What the GLM preset adds to the configuration. `provider` is the part below `provider.<id>` of the configuration. */
export type GlmPreset = {
  /** The provider as the configuration names it. */
  readonly provider: string
  /** What goes below `provider.<id>` in the configuration; `settings.apiKey` is added to it. */
  readonly config: Record<string, unknown>
  /** The model to start with: GLM-5.4 with thinking on (the `high` variant). */
  readonly model: string
}

/**
 * The z.ai GLM preset (features A25 and A26 of the design): GLM with 128k output tokens and thinking on.
 *
 * - `catalogue` (the default): the provider `zai` of the model catalogue. Its models come with what they can do
 *   (GLM-5.4: a million tokens of context, 128k output, thinking in three efforts, tools, images), so the key is
 *   all it takes.
 * - `anthropic`: z.ai's endpoint that speaks the Anthropic protocol, the way TIA Agent reached GLM. A provider of
 *   its own with that address, the header for 128k output, and thinking budgets as variants.
 */
export function glmPreset(apiKey: string, endpoint: GlmEndpoint = "catalogue"): GlmPreset {
  const key = apiKey.trim()
  if (endpoint === "anthropic") {
    return {
      provider: "zai-glm",
      config: {
        canonical: "anthropic",
        // The protocol table that synthesizes the thinking variants keys on the package, not the canonical.
        package: "@opencode/ai/providers/anthropic-compatible",
        name: "z.ai GLM",
        settings: { baseURL: GLM_ANTHROPIC_URL, ...(key ? { apiKey: key } : {}) },
        // More than 64k output needs this header, as for Claude (verified on z.ai by TIA Agent).
        headers: { "anthropic-beta": "output-128k-2025-02-19" },
        models: Object.fromEntries(
          GLM_MODELS.map((id) => [
            id,
            {
              name: id === "glm-5.4" ? "GLM-5.4" : "GLM-5.3",
              limit: { context: 1_000_000, output: 128_000 },
              // Thinking on with a budget: "high" is 16 000 tokens (what TIA Agent sent), "max" 32 000.
              capabilities: { reasoning: { supported: true, budget: { min: 16_000, max: 32_000 } } },
            },
          ]),
        ),
      },
      model: "zai-glm/glm-5.4#high",
    }
  }
  return {
    provider: "zai",
    config: key ? { settings: { apiKey: key } } : {},
    model: `zai/${GLM_MODELS[0]}#high`,
  }
}

/** Whether a model of TIA Agent's settings was a GLM of z.ai, and by which road: undefined for any other address. */
export function glmEndpointOf(baseURL: string | undefined): GlmEndpoint | undefined {
  const url = (baseURL ?? "").trim().replace(/\/+$/, "").toLowerCase()
  if (url === GLM_ANTHROPIC_URL.toLowerCase()) return "anthropic"
  if (/^https:\/\/api\.z\.ai\/api\/(paas|coding\/paas)\/v4$/.test(url)) return "catalogue"
  return undefined
}
