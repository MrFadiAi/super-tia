using System.Xml.Linq;

namespace SuperTia.Merge.Exports;

/// <summary>Helpers that find elements by local name, so that the several XML namespaces of an export do not matter.</summary>
public static class XmlExt
{
    public static IEnumerable<XElement> Children(this XElement element, string localName) =>
        element.Elements().Where(e => e.Name.LocalName == localName);

    public static XElement? Child(this XElement element, string localName) =>
        element.Elements().FirstOrDefault(e => e.Name.LocalName == localName);

    public static string Attr(this XElement element, string name) => (string?)element.Attribute(name) ?? "";

    /// <summary>Value of the first direct child element with that name, or an empty string.</summary>
    public static string ValueOf(this XElement element, string childName) =>
        element.Elements().Where(e => e.Name.LocalName == childName).Select(e => e.Value).FirstOrDefault() ?? "";

    /// <summary>
    /// English text of a multilingual text container. Exports use two shapes: MultilingualTextItem with a Culture
    /// and a Text (network titles, tag comments) and MultiLanguageText with a Lang attribute (member comments).
    /// Falls back to the first text that is not empty.
    /// </summary>
    public static string FirstText(this XElement container)
    {
        var items = AllTexts(container);
        return items.Count > 0 ? Pick(items) : "";
    }

    /// <summary>Every text of a multilingual text container with its language, in the order of the export.</summary>
    public static List<KeyValuePair<string, string>> AllTexts(this XElement container)
    {
        var items = new List<KeyValuePair<string, string>>();
        foreach (var list in container.Elements().Where(e => e.Name.LocalName == "ObjectList"))
            foreach (var item in list.Elements().Where(e => e.Name.LocalName == "MultilingualTextItem"))
            {
                var attributes = item.Child("AttributeList");
                if (attributes != null)
                    items.Add(new KeyValuePair<string, string>(attributes.ValueOf("Culture"), attributes.ValueOf("Text").Trim()));
            }
        foreach (var text in container.Elements().Where(e => e.Name.LocalName == "MultiLanguageText"))
            items.Add(new KeyValuePair<string, string>(text.Attr("Lang"), text.Value.Trim()));
        return items;
    }

    /// <summary>The English text when there is one, else the first text that is not empty.</summary>
    public static string Pick(List<KeyValuePair<string, string>> items)
    {
        foreach (var item in items)
            if (item.Key == "en-US" && item.Value.Length > 0) return item.Value;
        foreach (var item in items)
            if (item.Value.Length > 0) return item.Value;
        return items[0].Value;
    }
}
