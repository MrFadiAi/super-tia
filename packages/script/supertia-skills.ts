#!/usr/bin/env bun
// Brings the nine TIA Portal skills of the user's old agent into Super Tia: copies every SKILL.md from
// docs/supertia/inventory/skills to packages/core/src/plugin/supertia/skills and names the tools the
// way the model sees them in Super Tia. The worker's tools are MCP tools of the server `tia-portal`,
// so they are `tia-portal_<tool>`; Super Tia's own tools keep their names.
//
//   bun run packages/script/supertia-skills.ts            # report what would change
//   bun run packages/script/supertia-skills.ts --write    # copy and change
import { existsSync, mkdirSync, readFileSync, readdirSync, writeFileSync } from "node:fs"
import path from "node:path"

const repository = path.resolve(import.meta.dirname, "../..")
const source = path.join(repository, "docs/supertia/inventory/skills")
const target = path.join(repository, "packages/core/src/plugin/supertia/skills")
const write = process.argv.includes("--write")

// Tools of the worker (the old `tia-portal` MCP server). A name that is not listed keeps its old
// spelling, so a tool the worker no longer has stays visible as a gap in review.
const WORKER_TOOLS = [
  "list_plcs", "list_blocks", "browse_project_tree", "scan_open_projects", "get_tia_version",
  "get_block_content", "read_block_interface", "search_code", "find_tags", "tag_usage", "tag_xref",
  "call_graph", "hmi_tag_trace", "read_cross_references", "list_tag_tables", "export_tag_table_xml",
  "export_tag_table_json", "read_hardware_config", "list_connections", "search_equipment_catalog",
  "list_plc_types", "get_type_content", "export_plc_type", "update_type_content", "compile_check",
  "worker_status", "doctor", "knowhow_unlock", "download_plcs", "start_plc", "stop_plc",
  "update_block_logic", "delete_block", "create_block_group", "delete_block_group", "import_hmi_screen",
  "export_hmi_screen", "browse_hmi_screens", "read_batch", "apply_write_batch",
  "open_project", "create_project", "save_project", "save_project_as", "archive_project", "close_project",
  "get_project_status", "add_network_device", "configure_network_device",
  "create_tag", "update_tag", "delete_tag", "create_tag_table", "delete_tag_table",
  "create_user_constant", "update_user_constant", "delete_user_constant",
  "create_subnet", "update_subnet", "delete_subnet",
]

/** The skill's text for Super Tia: worker tools with their prefix, Super Tia's name instead of the old one's. */
export function rebrand(text: string) {
  return text
    .replace(/(?<![\w./-])(preview_)?([a-z]+(?:_[a-z]+)+)(?![\w-])/g, (whole, preview: string | undefined, name: string) => {
      // `preview_<x>` belongs to the worker when `<x>` does; a bare name must be one of its tools.
      return WORKER_TOOLS.includes(name) ? `tia-portal_${whole}` : whole
    })
    .replaceAll("TIA Agent", "Super Tia")
}

if (import.meta.main) {
  if (!existsSync(target)) mkdirSync(target, { recursive: true })
  let changed = 0
  for (const name of readdirSync(source)) {
    const file = path.join(source, name, "SKILL.md")
    if (!existsSync(file)) continue
    const text = rebrand(readFileSync(file, "utf8"))
    const to = path.join(target, name, "SKILL.md")
    const before = existsSync(to) ? readFileSync(to, "utf8") : undefined
    if (before === text) continue
    changed++
    console.log(`${name}${before === undefined ? " (new)" : ""}`)
    if (!write) continue
    mkdirSync(path.dirname(to), { recursive: true })
    writeFileSync(to, text)
  }
  console.log(`${write ? "wrote" : "would write"} ${changed} skills to ${path.relative(repository, target)}`)
}
