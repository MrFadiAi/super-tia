import { Commands } from "../../commands"
import { Runtime } from "../../../framework/runtime"
import { action } from "./shared"

export default Runtime.handler(Commands.commands.merge.commands.action, action(process.argv))
