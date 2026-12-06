using System.Xml.Linq;
using SuperTia.Merge.Exports;

namespace SuperTia.Merge.Planning;

/// <summary>
/// Finds the other objects a block export refers to: the blocks it calls, the global and instance DBs it
/// reads, and the UDTs and FBs its interface uses. A reference is a name; whether that name is an object of
/// the PLC is decided by the caller.
/// </summary>
public static class BlockReferences
{
    public static HashSet<string> Read(string path) => ReadDocument(XDocument.Load(path));

    /// <summary>Names of the blocks, data types, DBs and tags that the code and the interface of an export refer to. Works for every kind of export.</summary>
    public static HashSet<string> ReadDocument(XDocument document)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var element in document.Descendants())
        {
            switch (element.Name.LocalName)
            {
                case "Symbol":
                    // "DB_LIJN".PLATFORM_NUMMER: the first component names the DB, the instance DB or the tag.
                    var first = element.Elements().FirstOrDefault(e => e.Name.LocalName == "Component");
                    if (first != null) Add(names, first.Attr("Name"));
                    break;
                case "CallInfo":
                    // A call in STL names the block; in SCL the block is the first component of the instance.
                    Add(names, element.Attr("Name"));
                    break;
                case "Member":
                    Add(names, ElementType(element.Attr("Datatype")));
                    break;
            }
        }
        return names;
    }

    /// <summary>Names of the PLC data types that the interface of an export uses, also as the element type of an array.</summary>
    public static HashSet<string> UsedTypes(XDocument document)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var element in document.Descendants())
        {
            if (element.Name.LocalName == "Member") Add(names, ElementType(element.Attr("Datatype")));
        }
        return names;
    }

    private static void Add(HashSet<string> names, string name)
    {
        name = TypeName(name.Trim());
        if (name.Length > 0) names.Add(name);
    }

    /// <summary>
    /// The name of a PLC data type in an export is quoted: "UDT_KRAT", also as the element type of an array.
    /// Blocks, DBs and tags are named without quotes.
    /// </summary>
    private static string TypeName(string name) =>
        name.Length > 1 && name.StartsWith("\"", StringComparison.Ordinal) && name.EndsWith("\"", StringComparison.Ordinal)
            ? name.Substring(1, name.Length - 2)
            : name;

    /// <summary>"Array[0..1] of UDT_X" and "Array[1..2, 1..3] of Bool" name their element type after " of ".</summary>
    private static string ElementType(string dataType)
    {
        var index = dataType.LastIndexOf(" of ", StringComparison.OrdinalIgnoreCase);
        return index >= 0 ? dataType.Substring(index + 4) : dataType;
    }
}
