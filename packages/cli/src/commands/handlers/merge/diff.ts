import { Commands } from "../../commands"
import { Runtime } from "../../../framework/runtime"
import { merge } from "./shared"

export default Runtime.handler(
  Commands.commands.merge.commands.diff,
  merge("diff", [
    ["source", "source"],
    ["targets", "targets"],
    ["family", "family"],
    ["snapshot", "snapshot"],
    ["out", "out"],
  ]),
)
