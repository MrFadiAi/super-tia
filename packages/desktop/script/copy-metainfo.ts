import { resolveChannel } from "./utils"
import { Brand } from "@opencode/brand/brand"

const arg = process.argv[2]

const channel = arg === "dev" || arg === "beta" || arg === "prod" ? arg : resolveChannel()

const appId = channel === "prod" ? Brand.appId : `${Brand.appId}.${channel}`

const productName = channel === "prod" ? Brand.name : `${Brand.name} ${channel.charAt(0).toUpperCase() + channel.slice(1)}`

const summary = `The coding agent for Siemens TIA Portal${channel !== "prod" ? ` (${channel})` : ""}`

const xml = `<?xml version="1.0" encoding="UTF-8"?>
<component type="desktop-application">
  <id>${appId}</id>

  <metadata_license>CC0-1.0</metadata_license>
  <project_license>MIT</project_license>

  <name>${productName}</name>
  <summary>${summary}</summary>

  <developer id="io.github.mrfadiai">
    <name>Super Tia contributors</name>
  </developer>

  <description>
    <p>
      Super Tia is a coding agent with built-in tools for Siemens TIA Portal, built on OpenCode.
    </p>
  </description>

  <launchable type="desktop-id">${appId}.desktop</launchable>

  <content_rating type="oars-1.1" />

  <url type="bugtracker">${Brand.repo}/issues</url>
  <url type="homepage">${Brand.repo}</url>
  <url type="vcs-browser">${Brand.repo}</url>
</component>
`

await Bun.write(`resources/${appId}.metainfo.xml`, xml)

console.log(`Generated metainfo for ${channel} at resources/${appId}.metainfo.xml`)
