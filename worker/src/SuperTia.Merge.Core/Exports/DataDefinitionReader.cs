using System.Xml.Linq;

namespace SuperTia.Merge.Exports;

/// <summary>A global DB, an instance DB or a UDT: header attributes plus the flattened interface.</summary>
public sealed class DataDefinition
{
    public string Name { get; set; } = "";
    public List<KeyValuePair<string, string>> Header { get; } = new();
    public List<MemberInfo> Members { get; } = new();
}

public static class DataDefinitionReader
{
    public static DataDefinition Read(string path)
    {
        var root = XDocument.Load(path).Root?.Elements().FirstOrDefault(e => e.Name.LocalName.StartsWith("SW.", StringComparison.Ordinal))
            ?? throw new InvalidDataException("Not a TIA Portal export: no SW.* element in " + path);
        var list = root.Child("AttributeList") ?? throw new InvalidDataException("The export has no AttributeList: " + path);
        var definition = new DataDefinition();
        foreach (var attribute in list.Elements())
        {
            if (attribute.Name.LocalName == "Interface" || attribute.HasElements) continue;
            definition.Header.Add(new KeyValuePair<string, string>(attribute.Name.LocalName, attribute.Value.Trim()));
        }
        definition.Name = definition.Header.Where(h => h.Key == "Name").Select(h => h.Value).FirstOrDefault() ?? "";
        definition.Members.AddRange(InterfaceReader.Read(list.Child("Interface")));
        return definition;
    }
}
