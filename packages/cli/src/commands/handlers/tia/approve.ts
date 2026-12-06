import { Commands } from "../../commands"
import { Runtime } from "../../../framework/runtime"
import { run } from "../../../services/worker"

// Approve in TIA Portal: the worker host puts the starter into the allow list of every installed version and
// asks Windows for administrator rights itself (the UAC question).
export default Runtime.handler(Commands.commands.tia.commands.approve, (input) =>
  run(["approve", ...(input["dry-run"] ? ["--dry-run"] : [])]),
)
