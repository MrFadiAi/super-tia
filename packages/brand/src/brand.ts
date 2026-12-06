// The one place that says what this product is called. Everything the user sees reads these
// values; OpenCode's internal package names, API identifiers and OPENCODE_* variables stay as
// they are, so that later merges from upstream stay possible.

export const Brand = {
  /** The product name, as written in window titles, dialogs and prompts. */
  name: "Super Tia",
  /** The command the user types, and the name of the compiled executable. */
  cli: "supertia",
  /** The lower-case id used for data, config and state folders. */
  id: "supertia",
  /** The desktop application id (reverse domain). */
  appId: "ai.supertia.desktop",
  /** The project configuration folder. */
  projectDir: ".supertia",
  /** The project configuration files, the first one wins. */
  configFiles: ["supertia.json", "supertia.jsonc"] as readonly string[],
  /** What the agent is and calls itself. */
  agent: "Super Tia",
  agentDescription: "a PLC engineering agent for Siemens TIA Portal",
  /** Where the user reads about Super Tia. */
  repo: "https://github.com/MrFadiAi/supertia",
  docs: "https://github.com/MrFadiAi/supertia/tree/main/docs/supertia",
  /** The release notes the desktop app reads after an update (the file ships in this repository). */
  changelog: "https://raw.githubusercontent.com/MrFadiAi/supertia/main/docs/supertia/changelog.json",
  /** Same shape as `App.useragent` in core: `<product>/<channel>/<version>/<name>`. */
  userAgent: (channel: string, version: string, name: string) => `supertia/${channel}/${version}/${name}`,
} as const
