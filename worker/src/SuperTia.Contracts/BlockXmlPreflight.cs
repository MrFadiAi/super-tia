using System;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace SuperTia.Contracts;

/// <summary>
/// Siemens-free preflight for creating a block via update_block_logic: when the target block
/// does not exist, the XML must declare what TIA will create - an importable SW.Blocks.* kind
/// (GlobalDB/FB/FC/OB; InstanceDB/ArrayDB cannot be imported), the <Name> equal to the requested
/// block name, and a stated positive <Number>. SIMATIC SD (YAML, V21) declares name/number
/// differently: non-XML content is refused honestly instead of guessed. Runs in preview AND
/// apply of the creation flow only; updates of existing blocks are unchanged.
/// </summary>
public static class BlockXmlPreflight
{
    private static readonly string[] ImportableKinds =
        { "GlobalDB", "FB", "FC", "OB" };

    public static string? ValidateForCreation(string? xmlContent, string blockName)
    {
        if (string.IsNullOrWhiteSpace(xmlContent)
            || (xmlContent.IndexOf("<Document>", StringComparison.Ordinal) < 0
                && xmlContent.IndexOf("<?xml", StringComparison.OrdinalIgnoreCase) != 0))
        {
            return "The creation path verifies TIA export XML (SimaticML, V16-V20 dialect). This " +
                "content is not XML (SIMATIC SD / YAML on V21 declares name and number in text " +
                "form) and cannot be verified - creation on V21 is not supported yet: pass a " +
                "SimaticML XML against a V16-V20 project, or create the block in TIA Portal and " +
                "use update_block_logic as the update it already supports.";
        }

        XDocument document;
        try
        {
            document = XDocument.Parse(xmlContent);
        }
        catch (XmlException ex)
        {
            return "The XML is not well-formed: " + ex.Message;
        }

        var root = document.Root;
        var rootName = root?.Name.LocalName ?? string.Empty;
        if (!string.Equals(rootName, "Document", StringComparison.Ordinal))
        {
            return "The XML root element is '" + (rootName.Length == 0 ? "(none)" : rootName) +
                "', expected <Document> (a genuine TIA block export).";
        }

        var blockElement = root.Elements()
            .FirstOrDefault(e => e.Name.LocalName.StartsWith("SW.Blocks.", StringComparison.Ordinal));
        if (blockElement is null
            || !ImportableKinds.Contains(blockElement.Name.LocalName.Split('.').Last()))
        {
            return "The XML does not declare an importable block kind (SW.Blocks.GlobalDB/FB/FC/OB). " +
                "InstanceDB and ArrayDB cannot be imported; create them in TIA Portal.";
        }

        var declaredName = blockElement.Elements().FirstOrDefault(e => e.Name.LocalName == "AttributeList")
            ?.Elements().FirstOrDefault(e => e.Name.LocalName == "Name")?.Value.Trim();
        if (string.IsNullOrEmpty(declaredName))
        {
            return "The XML declares no <Name> in the block's AttributeList - the created block's " +
                "name cannot be verified.";
        }

        if (!string.Equals(declaredName, blockName, StringComparison.Ordinal))
        {
            return "The XML declares block name '" + declaredName + "' but the request targets '" +
                blockName + "'. Pass XML whose <Name> matches the requested block path's name.";
        }

        var numberText = blockElement.Elements().FirstOrDefault(e => e.Name.LocalName == "AttributeList")
            ?.Elements().FirstOrDefault(e => e.Name.LocalName == "Number")?.Value.Trim();
        if (!long.TryParse(numberText, out var number) || number <= 0)
        {
            return "The XML states no positive <Number> - the created block's number cannot be " +
                "verified. Export a similar block (get_block_content raw=true) and edit its XML, " +
                "or state the number explicitly.";
        }

        return null;
    }

    /// <summary>
    /// The update-path format gate: the V16-V20 import route consumes SimaticML export XML only,
    /// so a plain STL/SCL text must be rejected at PREVIEW time with the honest why instead of
    /// previewing as a clean-looking diff that the importer rejects at apply. On V21 the import
    /// also takes SIMATIC SD text, so non-XML is accepted there; XML still must be a block export.
    /// Null = the format is plausible for the target version; a string = the honest rejection.
    /// </summary>
    public static string? ValidateForUpdateFormat(string? content, int? tiaVersion)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return "The content is empty.";
        }

        var trimmed = content.TrimStart();
        var looksLikeXml = trimmed.StartsWith("<", StringComparison.Ordinal)
            || trimmed.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase);

        if (!looksLikeXml)
        {
            if (tiaVersion == 21)
            {
                return null; // SIMATIC SD text is a valid V21 submission; its shape is checked at import.
            }
            return "This content is not XML, but the V" + (tiaVersion?.ToString() ?? "16-20") +
                " import route imports SimaticML export XML only. Export the block first " +
                "(get_block_content with raw=true) and edit the XML, or target a V21 project for " +
                "SIMATIC SD (YAML) submissions.";
        }

        XDocument document;
        try
        {
            document = XDocument.Parse(content);
        }
        catch (XmlException ex)
        {
            return "The XML is not well-formed: " + ex.Message;
        }

        var rootName = document.Root?.Name.LocalName ?? string.Empty;
        var hasBlock = document.Root?.Elements()
            .Any(e => e.Name.LocalName.StartsWith("SW.Blocks.", StringComparison.Ordinal)) == true;
        if (!string.Equals(rootName, "Document", StringComparison.Ordinal) || !hasBlock)
        {
            return "The XML is not a TIA block export (expected a <Document> root with an " +
                "SW.Blocks.* element). Export the block first (get_block_content with raw=true) " +
                "and edit that XML.";
        }

        return null;
    }
}
