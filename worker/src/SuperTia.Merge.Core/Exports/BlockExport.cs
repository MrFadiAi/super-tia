using System.Xml.Linq;

namespace SuperTia.Merge.Exports;

/// <summary>The attributes of a block export that sit next to the interface: name, number, language, memory layout.</summary>
public sealed class BlockHeader
{
    public string BlockType { get; set; } = "";
    public string Name { get; set; } = "";
    public int Number { get; set; }
    public string Language { get; set; } = "";
    public List<KeyValuePair<string, string>> Attributes { get; } = new();

    public string Get(string name) => Attributes.Where(a => a.Key == name).Select(a => a.Value).FirstOrDefault() ?? "";
    public bool Has(string name) => Attributes.Any(a => a.Key == name);
}

public static class BlockExport
{
    public const string RootPrefix = "SW.Blocks.";

    public static XDocument Load(string path) => XDocument.Load(path);

    /// <summary>The SW.Blocks.FC / FB / OB / GlobalDB / InstanceDB element of the export.</summary>
    public static XElement Root(XDocument document)
    {
        var block = document.Root?.Elements()
            .FirstOrDefault(e => e.Name.LocalName.StartsWith(RootPrefix, StringComparison.Ordinal));
        if (block == null) throw new InvalidDataException("Not a block export: no " + RootPrefix + "* element.");
        return block;
    }

    public static BlockHeader ReadHeader(XDocument document)
    {
        var block = Root(document);
        var header = new BlockHeader { BlockType = block.Name.LocalName.Substring(RootPrefix.Length) };
        var list = block.Child("AttributeList");
        if (list != null)
            foreach (var attribute in list.Elements())
            {
                if (attribute.Name.LocalName == "Interface" || attribute.HasElements) continue;
                header.Attributes.Add(new KeyValuePair<string, string>(attribute.Name.LocalName, attribute.Value.Trim()));
            }
        header.Name = header.Get("Name");
        header.Language = header.Get("ProgrammingLanguage");
        int number;
        header.Number = int.TryParse(header.Get("Number"), out number) ? number : 0;
        return header;
    }

    public static XElement? Interface(XDocument document) => Root(document).Child("AttributeList")?.Child("Interface");

    /// <summary>One element per network, in network order.</summary>
    public static IReadOnlyList<XElement> CompileUnits(XDocument document) =>
        Root(document).Child("ObjectList")?.Children("SW.Blocks.CompileUnit").ToList() ?? new List<XElement>();

    /// <summary>Title or comment of a network (compositionName is "Title" or "Comment").</summary>
    public static string NetworkText(XElement compileUnit, string compositionName)
    {
        var text = compileUnit.Child("ObjectList")?.Elements()
            .FirstOrDefault(e => e.Name.LocalName == "MultilingualText" && e.Attr("CompositionName") == compositionName);
        return text?.FirstText() ?? "";
    }
}
