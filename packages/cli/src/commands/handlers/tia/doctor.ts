import { Commands } from "../../commands"
import { Runtime } from "../../../framework/runtime"
import { run } from "../../../services/worker"

// The worker host checks this computer: runtime, TIA Portal, the worker files and the approval.
export default Runtime.handler(Commands.commands.tia.commands.doctor, () => run(["doctor"]))
