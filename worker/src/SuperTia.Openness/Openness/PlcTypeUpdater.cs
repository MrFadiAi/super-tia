using System;
using System.IO;
using Siemens.Engineering;
using Siemens.Engineering.SW.Types;
using SuperTia.Contracts;

namespace SuperTia.Openness.Openness;

/// <summary>
/// PLC type (UDT) write via the XML import route: the XML's declared <Name> must match the
/// request (this guard prevents creating a stray type), the folder must exist, and the import
/// runs with ImportOptions.Override - which CREATES the type when it does not exist yet (the
/// merge writer proves import-creates in production). Creation is disclosed honestly in the
/// result. The declared-Name guard is the protection that replaced the old UPDATE-ONLY
/// exists-guard.
/// </summary>
public static class PlcTypeUpdater
{
    public static PlcTypeUpdateResultInfo Update(
        Project project, string typeName, string? plcName, string? folderPath, string xml)
    {
        if (!PlcTypeNamePreflight.TryReadDeclaredXmlName(xml, out var declaredName, out var preflightError))
        {
            throw new InvalidOperationException(preflightError);
        }

        if (!string.Equals(declaredName, typeName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "The XML declares type '" + declaredName + "' but the request targets '" + typeName +
                "'. Pass XML whose declared <Name> matches the target (this guard prevents " +
                "accidentally creating a different type).");
        }

        var (type, group) = PlcTypeExporter.Locate(project, typeName, plcName, folderPath);
        var existedBefore = type is not null;

        string tempFile = Path.Combine(Path.GetTempPath(), "supertia-type-update-" + Guid.NewGuid().ToString("N") + ".xml");
        try
        {
            File.WriteAllText(tempFile, xml);

            // Same XML import route for every TIA flavor (the legacy Import call is still the
            // supported type-import API in V21; upstream uses it unconditionally for types).
            // Override CREATES the type when it does not exist yet.
            group.Types.Import(new FileInfo(tempFile), ImportOptions.Override);
        }
        finally
        {
            try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
        }

        var verb = existedBefore ? "updated" : "created";
        return new PlcTypeUpdateResultInfo
        {
            Applied = true,
            TypeName = typeName,
            DeclaredName = declaredName,
            Message =
                "Type '" + typeName + "' was " + verb + " from XML (ImportOptions.Override). " +
                "Compile the PLC (compile_check) to validate the change."
        };
    }
}
