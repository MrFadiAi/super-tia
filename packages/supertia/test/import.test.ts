import { describe, expect, test } from "bun:test"
import { describeImport, importTiaAgent, serverName, type ImportIO } from "../src/import.js"

/** TIA Agent's `.config` folder with the given files in it. */
function tiaAgent(folder: string, files: Record<string, string>): ImportIO {
  return {
    readText: async (file) => files[file.slice(folder.length + 1)],
    readJson: async (file) => {
      const text = files[file.slice(folder.length + 1)]
      return text === undefined ? undefined : JSON.parse(text)
    },
  }
}

describe("Import from TIA Agent", () => {
  const io = tiaAgent("D:/TIA Agent/.config", {
    "model_config.json": JSON.stringify({
      activeProvider: "act",
      enableTools: true,
      configs: {
        act: { modelProvider: "anthropic", model: "glm-5.4", apiKey: "secret-key", configuration: { baseURL: "https://api.z.ai/api/anthropic/v1" }, active: true },
      },
      guideMode: true,
      codeLanguages: ["scl"],
    }),
    "model_settings.json": JSON.stringify({
      groups: [
        {
          modelProvider: "anthropic",
          apiKey: "secret-key",
          models: [{ model: "glm-5.3" }, { model: "glm-5.4" }, { model: "" }],
        },
        { modelProvider: "openai", models: [{ model: "gpt-x" }] },
      ],
    }),
    "mcp_config.json": JSON.stringify({
      mcpServers: {
        Search_MCP: { transport: "streamable", enabled: true, url: "https://proxy.oaphub.ai/v1/mcp/246152813338427392", headers: { Authorization: "oap-token" } },
        Fetch_MCP: { transport: "streamable", enabled: true, url: "https://proxy.oaphub.ai/v1/mcp/211429649924751360", headers: { Authorization: "oap-token" }, initialTimeout: 30 },
        "tia-portal": { transport: "stdio", enabled: true, command: "dotnet", args: ["exec", "TiaMcpServer.dll"], env: { TIA_VERSION_FILE: "D:/x" } },
        "Search MCP": { transport: "streamable", enabled: true, url: "https://proxy.oaphub.ai/v1/mcp/246152813338427392?access=guest", extraData: { hide: true }, headers: null },
        "File Uploader": { transport: "stdio", enabled: true, command: "npx", args: ["@oaphub/file-uploader-mcp"], env: {}, extraData: { hide: true } },
        "Old tool": { transport: "stdio", enabled: false, command: "uvx", args: ["some-server", "--flag"], env: { A: "1", TIA_VERSION_FILE: "y" } },
        "Broken": { transport: "streamable", enabled: true },
      },
    }),
    customrules: "You are TIA Agent, an AI engineering assistant.\n\nAlways ask before a download.",
    custom_rules: "You are TIA Agent ... (written by the app from the version and the devices)",
    tia_default_version: "21\n",
  })

  test("the model, the servers, the instructions, the version and the languages are found", async () => {
    const result = await importTiaAgent("D:/TIA Agent/.config", io)

    expect(result.found).toBe(true)
    expect(result.model).toEqual({
      provider: "anthropic",
      model: "glm-5.4",
      apiKey: "secret-key",
      baseURL: "https://api.z.ai/api/anthropic/v1",
      glm: "anthropic",
    })
    expect(result.models).toEqual(["glm-5.3", "glm-5.4", "gpt-x"])
    expect(result.defaultVersion).toBe(21)
    expect(result.languages).toEqual(["scl"])
    // The user's instructions are taken and speak of Super Tia; what the app wrote from a chat is not the user's.
    expect(result.rules).toBe("You are Super Tia, an AI engineering assistant.\n\nAlways ask before a download.")
  })

  test("the servers come as Super Tia configures them; the worker and the app's own entries stay out", async () => {
    const result = await importTiaAgent("D:/TIA Agent/.config", io)

    expect(result.servers.map((server) => server.name)).toEqual(["search-mcp", "fetch-mcp", "file-uploader", "old-tool"])
    expect(result.servers[0]).toEqual({
      name: "search-mcp",
      was: "Search_MCP",
      config: { type: "remote", url: "https://proxy.oaphub.ai/v1/mcp/246152813338427392", headers: { Authorization: "oap-token" } },
    })
    expect(result.servers[1]?.config).toMatchObject({ headers: { Authorization: "oap-token" } })
    // The file uploader is one of the app's entries too, but a server of its own: it comes without the marker.
    expect(result.servers[2]?.config).toEqual({ type: "local", command: ["npx", "@oaphub/file-uploader-mcp"] })
    // A server that was off stays off, and the version file of TIA Agent means nothing here.
    expect(result.servers[3]?.config).toEqual({ type: "local", command: ["uvx", "some-server", "--flag"], environment: { A: "1" }, disabled: true })
    expect(result.skipped).toEqual([
      "tia-portal: Super Tia starts its own worker",
      "Search MCP: one of TIA Agent's own hidden entries (the signed-in variant is imported)",
      "Broken: neither a command nor an address",
    ])
  })

  test("what is found is told without a key or a token", async () => {
    const result = await importTiaAgent("D:/TIA Agent/.config", io)
    const shown = describeImport(result)
    expect(shown).toContain("Model: glm-5.4 at anthropic (https://api.z.ai/api/anthropic/v1), with its API key")
    expect(shown).toContain("Other models: glm-5.3, gpt-x")
    expect(shown).toContain("MCP servers: Search_MCP as search-mcp, Fetch_MCP as fetch-mcp, File Uploader as file-uploader, Old tool as old-tool")
    expect(shown).toContain(`Instructions: ${result.rules.length} characters`)
    expect(shown).toContain("Default TIA Portal version: V21")
    expect(shown).toContain("Guide languages: SCL")
    expect(shown).not.toContain("secret-key")
    expect(shown).not.toContain("oap-token")
  })

  test("a folder that is not TIA Agent's says so, and nothing breaks", async () => {
    const empty = tiaAgent("D:/nowhere", {})
    const result = await importTiaAgent("D:/nowhere", empty)
    expect(result.found).toBe(false)
    expect(result.model).toBeUndefined()
    expect(result.servers).toEqual([])
    expect(result.rules).toBe("")
    expect(result.languages).toEqual([])
    expect(describeImport(result)).toBe("No settings of TIA Agent were found in D:/nowhere.")
  })

  test("server names become names of Super Tia's configuration", () => {
    expect(serverName("Search_MCP")).toBe("search-mcp")
    expect(serverName("File Uploader")).toBe("file-uploader")
    expect(serverName("z.ai  web-reader")).toBe("z-ai-web-reader")
    expect(serverName("___")).toBe("server")
  })
})
