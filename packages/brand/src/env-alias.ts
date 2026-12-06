// Import this module first in an entrypoint: evaluating it applies the SUPERTIA_* aliases to the
// live environment before any other module reads an OPENCODE_* variable.
import { aliasEnvironment } from "./env.js"

aliasEnvironment()
