import { Commands } from "../../commands"
import { Runtime } from "../../../framework/runtime"
import { merge } from "./shared"

export default Runtime.handler(
  Commands.commands.merge.commands.plan,
  merge(
    "plan",
    [
      ["source", "source"],
      ["targets", "targets"],
      ["only", "only"],
      ["family", "family"],
      ["snapshot", "snapshot"],
      ["out", "out"],
      ["skip-same", "skip-same"],
    ],
    [["source", "plan needs --source: the PLC with the change."]],
  ),
)
