import { Commands } from "../../commands"
import { Runtime } from "../../../framework/runtime"
import { merge } from "./shared"

export default Runtime.handler(
  Commands.commands.merge.commands.init,
  merge(
    "init",
    [
      ["family", "family"],
      ["protect", "protect"],
      ["force", "force"],
    ],
    [["family", "init needs at least one --family \"<name>=<pattern>\" (a regular expression on the PLC software name)."]],
  ),
)
