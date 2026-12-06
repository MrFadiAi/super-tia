using System.Text;
using System.Xml;
using System.Xml.Linq;
using SuperTia.Merge;

namespace SuperTia.Merge.Exports;

/// <summary>
/// The "logical" hash of an export: the file without statement ids (UId) and with the texts trimmed. TIA Portal renumbers the statement ids and trims comments when a block is imported, so the export of a block after an import is never byte-identical to its source although the block is the same. Two exports with the same logical hash are logically equal.
/// This holds for STL, SCL and DB exports, where no element refers to the id of another. The wiring of LAD and FBD blocks is not covered: such an export is compared by this hash too, but a difference in wiring alone would not be seen.
/// </summary>
public static class ExportCanonical
{
    public static string Hash(string path) => HashOf(Canonical(path));

    /// <summary>
    /// The logical hash without the two lines "AutoNumber" and "MemoryLayout" of a block. TIA Portal does not
    /// always write them for a block that was not changed, so two exports of one block can differ in exactly
    /// these lines; their core hashes are then the same (see <see cref="BlockExportCompletion"/>).
    /// </summary>
    public static string CoreHash(string path)
    {
        var document = Canonical(path);
        var attributes = Block(document)?.Element("AttributeList");
        attributes?.Element("AutoNumber")?.Remove();
        attributes?.Element("MemoryLayout")?.Remove();
        return HashOf(document);
    }

    /// <summary>
    /// True when the export holds the "MemoryLayout" of its block, or is something that has none (an instance DB,
    /// a data type, a tag table). False for an FB, FC, OB or global DB whose export lacks the line.
    /// </summary>
    public static bool HasMemoryLayout(string path)
    {
        try { return HasMemoryLayout(Canonical(path)); }
        catch (XmlException) { return true; }
    }

    private static bool HasMemoryLayout(XDocument document)
    {
        // An export is <Document><Engineering /><SW.Blocks.FC>... : the block is the element under the root.
        var block = Block(document);
        if (block == null || block.Name.LocalName == "SW.Blocks.InstanceDB") return true;
        return block.Element("AttributeList")?.Element("MemoryLayout") != null;
    }

    /// <summary>The block of an export (the element SW.Blocks.FB, FC, OB, GlobalDB or InstanceDB under Document); null for another kind of export.</summary>
    private static XElement? Block(XDocument document) =>
        document.Root?.Elements().FirstOrDefault(element => element.Name.LocalName.StartsWith("SW.Blocks.", StringComparison.Ordinal));

    private static XDocument Canonical(string path)
    {
        var document = XDocument.Load(path, LoadOptions.None);
        StripMetadata(document);
        foreach (var element in document.Descendants()) element.Attribute("UId")?.Remove();
        foreach (var text in document.DescendantNodes().OfType<XText>()) text.Value = text.Value.Trim();
        return document;
    }

    /// <summary>
    /// Removes the parts of an export that carry the time and place of its creation, not the block's
    /// content: the root-level &lt;DocumentInfo&gt; wrapper (V16 always writes one - its Openness API has
    /// no DocumentInfoOptions overload - with &lt;Created&gt; = wall-clock export time, &lt;ExportSetting&gt;
    /// and machine-specific &lt;InstalledProducts&gt;) and the block's &lt;Created&gt; / &lt;LastEdit&gt;
    /// attribute lines. Without this, every fresh V16 export flips the logical hash and a whole line of
    /// identical PLCs compares as 103 of 104 objects "changed". Matched by LocalName: Document and
    /// AttributeList are namespace-free while the embedded Interface carries an xmlns.
    /// </summary>
    private static void StripMetadata(XDocument document)
    {
        document.Root?.Element("DocumentInfo")?.Remove();
        var block = Block(document);
        var attributes = block?.Element("AttributeList");
        if (attributes == null) return;
        foreach (var name in new[] { "Created", "LastEdit" })
        {
            var element = attributes.Element(name);
            if (element != null) element.Remove();
        }
    }

    /// <summary>
    /// Rewrites the export file at <paramref name="path"/> without its export metadata (see
    /// <see cref="StripMetadata"/>), so the stored object file and its raw hash already refer to
    /// metadata-free content. Leaves the file untouched on any read/write failure - the raw-file
    /// fallback of the content hash keeps working for non-XML or unreadable exports.
    /// </summary>
    public static void StripExportMetadata(string path)
    {
        try
        {
            var document = XDocument.Load(path, LoadOptions.None);
            StripMetadata(document);
            document.Save(path);
        }
        catch (Exception ex) when (ex is XmlException || ex is IOException || ex is UnauthorizedAccessException)
        {
            // Non-XML or unreadable: leave the file as exported; the hash input is unchanged.
        }
    }

    /// <summary>
    /// The in-memory canonical text of an export: <see cref="StripMetadata"/> plus UId removal and
    /// text trimming, exactly what <see cref="Canonical(string)"/> does for files. Null when the
    /// content is not well-formed XML (a SIMATIC SD text on V21, plain STL, anything else). This is
    /// the like-for-like basis for block write previews: canonicalized current export against
    /// canonicalized submission.
    /// </summary>
    public static string? CanonicalText(string content)
    {
        try
        {
            var document = XDocument.Parse(content, LoadOptions.None);
            StripMetadata(document);
            foreach (var element in document.Descendants()) element.Attribute("UId")?.Remove();
            foreach (var text in document.DescendantNodes().OfType<XText>()) text.Value = text.Value.Trim();
            return document.ToString(SaveOptions.DisableFormatting);
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private static string HashOf(XDocument document) =>
        Hashing.Sha256Hex(Encoding.UTF8.GetBytes(document.ToString(SaveOptions.DisableFormatting)));
}
