using System.Xml.Linq;

namespace SuperTia.Merge.Exports;

/// <summary>One flattened member of a DB, a UDT or a block interface.</summary>
public sealed class MemberInfo
{
    /// <summary>Interface section the member belongs to: Static, Temp, Input, None ...</summary>
    public string Section { get; set; } = "";

    /// <summary>
    /// Dot-separated path below the section: OPTIES_AANWEZIG.PLUKSCHIJF. Members of a UDT-typed member continue
    /// the path; an array element ends with its index, for example TEKST[0,1].
    /// </summary>
    public string Path { get; set; } = "";
    public string DataType { get; set; } = "";
    public string Remanence { get; set; } = "";
    public bool HasStartValue { get; set; }
    public string StartValue { get; set; } = "";
    public string Comment { get; set; } = "";

    /// <summary>Member attributes such as BooleanAttribute:SetPoint = true.</summary>
    public List<KeyValuePair<string, string>> Attributes { get; } = new();

    public string Key => Section + ":" + Path;
}

public static class InterfaceReader
{
    /// <summary>
    /// Flattens every section of an Interface element. Three nested shapes exist in V18 exports, all handled here:
    /// anonymous struct members are Member children of the Member; members of a UDT-typed member are expanded
    /// under Member > Sections > Section; start values of array elements are Subelement children.
    /// </summary>
    public static List<MemberInfo> Read(XElement? interfaceElement)
    {
        var result = new List<MemberInfo>();
        if (interfaceElement == null) return result;
        foreach (var section in interfaceElement.Elements().SelectMany(s => s.Elements()).Where(e => e.Name.LocalName == "Section"))
            ReadMembers(section, section.Attr("Name"), "", result);
        return result;
    }

    private static void ReadMembers(XElement parent, string section, string parentPath, List<MemberInfo> result)
    {
        foreach (var element in parent.Elements())
        {
            if (element.Name.LocalName != "Member") continue;
            var member = new MemberInfo
            {
                Section = section,
                Path = parentPath.Length == 0 ? element.Attr("Name") : parentPath + "." + element.Attr("Name"),
                DataType = element.Attr("Datatype"),
                Remanence = element.Attr("Remanence")
            };
            ReadAttributesAndValue(element, member);
            result.Add(member);

            // Anonymous struct: the sub-members are Member children of the Member.
            ReadMembers(element, section, member.Path, result);
            // UDT-typed member: its members are expanded under Sections > Section.
            foreach (var sections in element.Children("Sections"))
                foreach (var subSection in sections.Children("Section"))
                    ReadMembers(subSection, section, member.Path, result);
            // Array: one Subelement per element that has a start value.
            foreach (var subelement in element.Children("Subelement"))
            {
                var item = new MemberInfo
                {
                    Section = section,
                    Path = member.Path + "[" + subelement.Attr("Path") + "]",
                    DataType = "",
                    Remanence = member.Remanence
                };
                var comment = subelement.Child("Comment");
                if (comment != null) item.Comment = comment.FirstText();
                ReadStartValue(subelement, item);
                result.Add(item);
            }
        }
    }

    private static void ReadAttributesAndValue(XElement element, MemberInfo member)
    {
        var attributes = element.Child("AttributeList");
        if (attributes != null)
            foreach (var attribute in attributes.Elements())
                member.Attributes.Add(new KeyValuePair<string, string>(
                    attribute.Name.LocalName + ":" + attribute.Attr("Name"), attribute.Value.Trim()));
        var comment = element.Child("Comment");
        if (comment != null) member.Comment = comment.FirstText();
        ReadStartValue(element, member);
    }

    private static void ReadStartValue(XElement element, MemberInfo member)
    {
        var startValue = element.Child("StartValue");
        if (startValue != null && startValue.Value.Trim().Length > 0)
        {
            member.HasStartValue = true;
            member.StartValue = startValue.Value.Trim();
        }
    }
}
