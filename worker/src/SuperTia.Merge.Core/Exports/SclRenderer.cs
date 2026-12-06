using System.Text;
using System.Xml.Linq;

namespace SuperTia.Merge.Exports;

/// <summary>
/// Turns the token stream of an SCL export back into the original source lines. The export already contains
/// every character of the source as Token, Blank, NewLine, LineComment and Text elements (also the "." between
/// symbol parts, the ":=" inside call parameters, "[" and "]" of subscripts, and the name after REGION), so the
/// renderer emits the elements in document order and adds nothing except the names of symbols, constants,
/// instructions and calls. TemplateValue elements carry an inferred type that is not part of the source.
/// </summary>
public static class SclRenderer
{
    public static IReadOnlyList<string> RenderLines(XDocument document)
    {
        var lines = new List<string>();
        var index = 0;
        foreach (var unit in BlockExport.CompileUnits(document))
        {
            index++;
            var title = BlockExport.NetworkText(unit, "Title");
            lines.Add("// ===== network " + index + (title.Length > 0 ? ": " + title : "") + " =====");
            var text = unit.Descendants().FirstOrDefault(e => e.Name.LocalName == "StructuredText");
            if (text == null) continue;
            var builder = new StringBuilder();
            Emit(text, builder);
            lines.AddRange(builder.ToString().Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd()));
        }
        return lines;
    }

    private static void Emit(XElement element, StringBuilder text)
    {
        switch (element.Name.LocalName)
        {
            case "Token": text.Append(element.Attr("Text")); return;
            case "Blank": text.Append(' ', Count(element)); return;
            case "NewLine": text.Append('\n', Count(element)); return;
            case "LineComment": text.Append("//").Append(CommentText(element)); return;
            case "Comment": text.Append("(* ").Append(CommentText(element)).Append(" *)"); return;
            case "Text": text.Append(element.Value); return;
            case "TemplateValue":
            case "ConstantValue":
            case "BooleanAttribute": return;
        }

        switch (element.Name.LocalName)
        {
            case "Access": EmitAccess(element, text); return;
            case "Symbol": EmitSymbol(element, text); return;
            case "Component": EmitComponent(element, text); return;
            case "Parameter":
                // Named call parameter: the ":=" is a Token inside the element.
                text.Append(element.Attr("Name"));
                foreach (var child in element.Elements()) Emit(child, text);
                return;
            case "CallInfo": EmitCallInfo(element, text); return;
        }
        foreach (var child in element.Elements()) Emit(child, text);
    }

    private static void EmitAccess(XElement access, StringBuilder text)
    {
        foreach (var child in access.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "Symbol": EmitSymbol(child, text); return;
                case "Constant": text.Append(StlRenderer.ConstantText(child)); return;
                case "Instruction":
                    text.Append(child.Attr("Name"));
                    foreach (var grandChild in child.Elements()) Emit(grandChild, text);
                    return;
                case "CallInfo": EmitCallInfo(child, text); return;
            }
        }
    }

    /// <summary>Symbol parts in document order; a "." is inserted only when the export has no Token "." between two parts.</summary>
    private static void EmitSymbol(XElement symbol, StringBuilder text)
    {
        var afterComponent = false;
        foreach (var child in symbol.Elements())
        {
            if (child.Name.LocalName == "Component")
            {
                if (afterComponent) text.Append('.');
                EmitComponent(child, text);
                afterComponent = true;
            }
            else
            {
                afterComponent = false;
                Emit(child, text);
            }
        }
    }

    /// <summary>A symbol part with its subscript: Token "[" ... Token "]" children, or Access children when AccessModifier="Array".</summary>
    private static void EmitComponent(XElement component, StringBuilder text)
    {
        text.Append(component.Attr("Name"));
        if (component.Attr("AccessModifier") == "Array" && component.Elements().Any(c => c.Name.LocalName == "Access"))
        {
            var index = new StringBuilder();
            foreach (var access in component.Elements().Where(c => c.Name.LocalName == "Access")) EmitAccess(access, index);
            text.Append('[').Append(index).Append(']');
            return;
        }
        foreach (var child in component.Elements()) Emit(child, text);
    }

    private static void EmitCallInfo(XElement call, StringBuilder text)
    {
        text.Append("CALL ");
        var instance = call.Child("Instance");
        var instanceName = instance == null ? "" : string.Join(".",
            instance.Descendants().Where(c => c.Name.LocalName == "Component").Select(c => c.Attr("Name")));
        if (call.Attr("Name").Length > 0) text.Append(call.Attr("Name"));
        if (call.Attr("Name").Length > 0 && instanceName.Length > 0) text.Append(", ");
        text.Append(instanceName);
        foreach (var child in call.Elements())
            if (child.Name.LocalName != "Instance") Emit(child, text);
    }

    private static int Count(XElement element) =>
        int.TryParse(element.Attr("Num"), out var count) && count > 0 ? count : 1;

    private static string CommentText(XElement element) => string.Join(" ",
        element.Children("Text").Select(t => t.Value.TrimEnd()));
}
