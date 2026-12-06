import { Commands } from "../../commands"
import { Runtime } from "../../../framework/runtime"
import { merge } from "./shared"

export default Runtime.handler(
  Commands.commands.merge.commands.sync,
  merge(
    "sync",
    [
      ["plan", "plan"],
      ["yes", "yes"],
      ["accept-overwrite-warnings", "accept-overwrite-warnings"],
      ["allow-unsaved", "allow-unsaved"],
      ["no-compile", "no-compile"],
    ],
    [["plan", "sync needs --plan: the plan file that merge plan wrote."]],
  ),
)
