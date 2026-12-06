import { Commands } from "../../commands"
import { Runtime } from "../../../framework/runtime"
import { merge } from "./shared"

export default Runtime.handler(
  Commands.commands.merge.commands.snapshot,
  merge("snapshot", [
    ["family", "family"],
    ["plc", "plc"],
    ["full", "full"],
    ["out", "out"],
  ]),
)
