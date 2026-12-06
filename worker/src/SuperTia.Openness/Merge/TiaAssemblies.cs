using SuperTia.Openness.Openness;

namespace SuperTia.Openness.Merge;

/// <summary>
/// Where the Siemens Openness assemblies of this worker come from. In TiaMerge this class loaded
/// Siemens.Engineering.dll itself; in Super Tia the stable starter resolves the DLLs of the TIA version this
/// worker is built for (AssemblyResolver), so there is nothing to register. The folder is only named in a message.
/// </summary>
public static class TiaAssemblies
{
    /// <summary>The Openness folder of the TIA version this worker runs with; a default when it is not known.</summary>
    public static string ApiDir =>
        AssemblyResolver.DetectedVersion?.DllDirectory
#if LEGACY_TIA_V16
        ?? @"C:\Program Files\Siemens\Automation\Portal V16\PublicAPI\V16";
#elif LEGACY_TIA
        ?? @"C:\Program Files\Siemens\Automation\Portal V18\PublicAPI\V18";
#else
        ?? @"C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48";
#endif
}
