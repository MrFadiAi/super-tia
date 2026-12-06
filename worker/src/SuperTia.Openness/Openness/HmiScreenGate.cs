using System.Linq;
using System.Collections.Generic;

namespace SuperTia.Openness.Openness;

/// <summary>
/// Siemens-free gate logic for HMI screen export/import/create: the WinCC Unified detection and
/// the honest failure messages. Link-compiled into the unit tests (no Siemens references), while
/// HmiScreenExporter / HmiScreenImporter call it at runtime.
/// </summary>
internal static class HmiScreenGate
{
    /// <summary>The namespace every WinCC Unified HMI type lives in.</summary>
    public const string UnifiedNamespace = "Siemens.Engineering.HmiUnified";

    /// <summary>True when a screen object's type is a WinCC Unified screen: those have no XML export or import in the TIA Openness API V16-V21.</summary>
    public static bool IsUnifiedScreen(Type screenType) =>
        (screenType.Namespace ?? string.Empty).Contains(UnifiedNamespace, StringComparison.Ordinal);

    /// <summary>True when a screens composition is the Unified HmiScreenComposition (no XML import; Create(string) instead).</summary>
    public static bool IsUnifiedContainer(Type containerType) =>
        (containerType.Namespace ?? string.Empty).Contains(UnifiedNamespace, StringComparison.Ordinal);

    /// <summary>
    /// The final export-failure message: names the screen, its type, and every entry of what was
    /// actually tried (each probe that found no method or failed), so "Tried: []" can never
    /// happen again.
    /// </summary>
    public static string BuildExportFailureMessage(string screenName, string screenTypeName, IReadOnlyList<string> triedEntries)
    {
        var tried = triedEntries.Count > 0 ? string.Join("; ", triedEntries) : "nothing (the screen type exposes no XML export method)";
        return $"Screen '{screenName}' (type: {screenTypeName}) could not be exported. Tried: [{tried}]. " +
               "The screen type may not support XML export in this TIA version.";
    }

    /// <summary>The refusal when an import would replace an existing screen without allowReplace=true.</summary>
    public static string ReplaceRefusalMessage(string screenName, string deviceName) =>
        $"A screen named '{screenName}' already exists on device '{deviceName}'. Replacing it is gated: " +
        "pass allowReplace=true (a backup of the current screen is exported next to the project first).";

    /// <summary>The refusal when a screens composition has no Create(string): creating an empty screen is a Unified capability.</summary>
    public static string CreateUnsupportedMessage(string containerTypeName) =>
        $"Screen container type '{containerTypeName}' has no Create(string) method - creating an empty screen " +
        "is a WinCC Unified capability (classic HMI compositions do not support it).";

    /// <summary>The fail-fast refusal for exporting a Unified screen.</summary>
    public static string UnifiedExportRefusal(string screenName, string screenTypeName) =>
        $"Screen '{screenName}' is a WinCC Unified screen (type {screenTypeName}): WinCC Unified screens cannot be exported to XML " +
        "via the TIA Openness API (V16-V21). Structured reads still work (browse_hmi_screens / the HMI screen reads); " +
        "export_hmi_screen supports classic HMI panels only.";

    /// <summary>The fail-fast refusal for importing into a Unified screens composition.</summary>
    public static string UnifiedImportRefusal(string deviceName, string containerTypeName) =>
        $"Screen container on device '{deviceName}' is a WinCC Unified screens composition (type {containerTypeName}): " +
        "WinCC Unified screens cannot be imported from XML via the TIA Openness API (V16-V21). " +
        "Use create_hmi_screen to create an empty Unified screen, or target a classic HMI panel for XML import.";

    /// <summary>
    /// The not-found message for a screen read/export: names the screen, the device, and a
    /// CAPPED available-screens list (a 70-name wall defeats its own purpose).
    /// </summary>
    public static string BuildScreenNotFoundMessage(string screenName, string deviceName, IReadOnlyList<string> availableNames)
    {
        const int cap = 15;
        var listed = availableNames.Take(cap).ToList();
        var listText = listed.Count == 0
            ? "The device has no screens."
            : "Available screens: " + string.Join(", ", listed) + (availableNames.Count > cap ? $" (showing {cap} of {availableNames.Count}; use browse_hmi_screens for the full list)" : "");
        return $"HMI screen '{screenName}' not found on device '{deviceName}'. " + listText;
    }
}


