import { Commands } from "../../commands"
import { Runtime } from "../../../framework/runtime"
import { merge } from "./shared"

export default Runtime.handler(
  Commands.commands.merge.commands.rollback,
  merge(
    "rollback",
    [
      ["plan", "plan"],
      ["plc", "plc"],
      ["all", "all"],
      ["yes", "yes"],
      ["force", "force"],
    ],
    [["plan", "rollback needs --plan: the id or plan file of the sync."]],
  ),
)
