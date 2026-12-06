using System.Text;
using System.Xml.Linq;

namespace SuperTia.Merge.Exports;

public sealed class StlStatement
{
    /// <summary>Identifier of the statement inside its network. A statement keeps it while it is not touched; a retyped or pasted statement gets a new one.</summary>
    public string UId { get; set; } = "";
    public string Text { get; set; } = "";
}

public sealed class StlNetwork
{
    public string Title { get; set; } = "";
    public string Comment { get; set; } = "";
    public List<StlStatement> Statements { get; } = new();
}

public sealed class StlProgram
{
    public List<StlNetwork> Networks { get; } = new();
}

/// <summary>
/// Turns the token stream of an STL export back into readable statements, one per StlStatement. Every operand
/// is rendered, because statements whose text is equal are treated as unchanged by the diff: symbols with array
/// indexes, literal and named constants, absolute and indirect addresses, and instruction calls with their
/// template and call parameters.
/// </summary>
public static class StlRenderer
{
    private static readonly Dictionary<string, string> TokenMap = new(StringComparer.Ordinal)
    {
        ["Assign"] = "=", ["A_BRACK"] = "A(", ["AN_BRACK"] = "AN(", ["O_BRACK"] = "O(", ["ON_BRACK"] = "ON(",
        ["X_BRACK"] = "X(", ["XN_BRACK"] = "XN(", ["BRACKET"] = ")",
        ["Rise"] = "FP", ["Fall"] = "FN", ["NOP_0"] = "NOP 0", ["NOP_1"] = "NOP 1",
        ["DIV_I"] = "/I", ["DIV_R"] = "/R", ["DIV_D"] = "/D", ["MUL_I"] = "*I", ["MUL_R"] = "*R", ["MUL_D"] = "*D",
        ["ADD_I"] = "+I", ["ADD_R"] = "+R", ["ADD_D"] = "+D", ["SUB_I"] = "-I", ["SUB_R"] = "-R", ["SUB_D"] = "-D",
        ["EQ_I"] = "==I", ["EQ_R"] = "==R", ["EQ_D"] = "==D", ["NE_I"] = "<>I", ["NE_R"] = "<>R", ["NE_D"] = "<>D",
        ["LT_I"] = "<I", ["LT_R"] = "<R", ["LT_D"] = "<D", ["GT_I"] = ">I", ["GT_R"] = ">R", ["GT_D"] = ">D",
        ["LE_I"] = "<=I", ["LE_R"] = "<=R", ["LE_D"] = "<=D", ["GE_I"] = ">=I", ["GE_R"] = ">=R", ["GE_D"] = ">=D",
        ["OnDelay"] = "TON", ["OffDelay"] = "TOF", ["COMMENT"] = "", ["EMPTY_LINE"] = "(empty line)"
    };

    public static StlProgram Read(XDocument document)
    {
        var program = new StlProgram();
        foreach (var unit in BlockExport.CompileUnits(document))
        {
            var network = new StlNetwork
            {
                Title = BlockExport.NetworkText(unit, "Title"),
                Comment = BlockExport.NetworkText(unit, "Comment")
            };
            var list = unit.Descendants().FirstOrDefault(e => e.Name.LocalName == "StatementList");
            if (list != null)
                foreach (var statement in list.Children("StlStatement"))
                    network.Statements.Add(ReadStatement(statement));
            program.Networks.Add(network);
        }
        return program;
    }

    public static StlStatement ReadStatement(XElement statement)
    {
        var parts = new List<string>();
        foreach (var child in statement.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "StlToken": parts.Add(MapToken(child.Attr("Text"))); break;
                case "Access": parts.Add(AccessText(child)); break;
                case "LineComment": parts.Add("// " + CommentText(child)); break;
                case "LabelDeclaration": parts.Add(LabelName(child) + ":"); break;
            }
        }
        return new StlStatement
        {
            UId = statement.Attr("UId"),
            Text = string.Join(" ", parts.Where(p => p.Length > 0))
        };
    }

    private static string MapToken(string token) => TokenMap.TryGetValue(token, out var mapped) ? mapped : token;

    private static string LabelName(XElement declaration)
    {
        var label = declaration.Children("Label").FirstOrDefault();
        return label?.Attr("Name") ?? "";
    }

    private static string CommentText(XElement lineComment) => string.Join(" ",
        lineComment.Children("Text").Select(t => t.Value.Trim()).Where(t => t.Length > 0));

    /// <summary>A literal constant by value, a named constant (user constant or block constant) by name.</summary>
    public static string ConstantText(XElement constant)
    {
        var value = constant.ValueOf("ConstantValue");
        return value.Length > 0 ? value : constant.Attr("Name");
    }

    public static string AccessText(XElement access)
    {
        var texts = new List<string>();
        foreach (var child in access.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "Symbol": texts.Add(Components(child)); break;
                case "Constant": texts.Add(ConstantText(child)); break;
                case "Label": texts.Add(child.Attr("Name")); break;
                case "Instruction": texts.Add(InstructionText(child)); break;
                case "Indirect": texts.Add(IndirectText(child)); break;
                case "Address": texts.Add(AddressText(child)); break;
                case "CallInfo": texts.Add(CallText(child)); break;
                case "LineComment": texts.Add("// " + CommentText(child)); break;
            }
        }
        return string.Join(" ", texts.Where(t => t.Length > 0));
    }

    /// <summary>
    /// Symbol path. A component with AccessModifier="Array" carries its index as Access children:
    /// DB_DRUKKERS.BASIS_DIEPTE[1]. Only the components of the symbol itself count, not those inside an index.
    /// </summary>
    private static string Components(XElement symbol)
    {
        var parts = new List<string>();
        foreach (var component in symbol.Children("Component"))
        {
            var text = new StringBuilder(component.Attr("Name"));
            var indexes = component.Elements()
                .Where(c => c.Name.LocalName == "Access" && component.Attr("AccessModifier") == "Array")
                .Select(AccessText)
                .ToList();
            if (indexes.Count > 0) text.Append('[').Append(string.Join(", ", indexes)).Append(']');
            parts.Add(text.ToString());
        }
        return string.Join(".", parts);
    }

    /// <summary>Instruction call such as RD_LOC_T{date_type = Date_And_Time}(RET_VAL := ERROR_CODE, OUT := DATUM_EN_TIJD).</summary>
    private static string InstructionText(XElement instruction)
    {
        var text = new StringBuilder(instruction.Attr("Name"));
        var templates = instruction.Children("TemplateValue")
            .Select(t => t.Attr("Name") + " = " + t.Value.Trim()).ToList();
        if (templates.Count > 0) text.Append('{').Append(string.Join(", ", templates)).Append('}');

        var parameters = instruction.Elements().Where(c => c.Name.LocalName == "Parameter").ToList();
        if (parameters.Count > 0)
        {
            var rendered = new List<string>();
            foreach (var parameter in parameters)
            {
                var value = string.Join(" ", parameter.Elements().Select(AccessText).Where(v => v.Length > 0));
                rendered.Add(value.Length > 0 ? parameter.Attr("Name") + " := " + value : parameter.Attr("Name"));
            }
            return text.Append('(').Append(string.Join(", ", rendered)).Append(')').ToString();
        }
        // Positional form (as in SCL): tokens and nameless parameters in document order.
        var parts = instruction.Elements()
            .Select(child => child.Name.LocalName == "Token" ? child.Attr("Text") : AccessText(child))
            .Where(part => part.Length > 0)
            .ToList();
        return parts.Count > 0 ? text.Append(string.Concat(parts)).ToString() : text.ToString();
    }

    /// <summary>Absolute address: Area="Local" Type="Byte" BitOffset="16" is LB 2; Type="Word" BitOffset="320" is LW 40.</summary>
    private static string AddressText(XElement address)
    {
        int offset;
        var bits = int.TryParse(address.Attr("BitOffset"), out offset) ? offset : 0;
        var area = AreaLetter(address.Attr("Area"));
        var type = address.Attr("Type");
        if (string.Equals(type, "Bit", StringComparison.OrdinalIgnoreCase))
            return area + " " + (bits / 8) + "." + (bits % 8);
        return area + SizeLetter(type) + " " + (bits / 8);
    }

    /// <summary>Indirect address: Width="Word" Area="PeripheryInput" with an index operand is IW[INDEX].</summary>
    private static string IndirectText(XElement indirect)
    {
        var index = string.Join(" ", indirect.Elements().Select(AccessText).Where(v => v.Length > 0));
        return AreaLetter(indirect.Attr("Area")) + SizeLetter(indirect.Attr("Width")) + "[" + index + "]";
    }

    /// <summary>Area letter as in the STL source: I for inputs, Q for outputs, M for memory, L for local data.</summary>
    public static string AreaLetter(string area)
    {
        if (area.Length == 0) return "?";
        var first = char.ToUpperInvariant(area[0]);
        if (area.StartsWith("Periphery", StringComparison.OrdinalIgnoreCase)) return area.IndexOf("Output", StringComparison.OrdinalIgnoreCase) >= 0 ? "Q" : "I";
        if (area.StartsWith("Output", StringComparison.OrdinalIgnoreCase)) return "Q";
        if (area.StartsWith("Input", StringComparison.OrdinalIgnoreCase)) return "I";
        if (area.StartsWith("Memory", StringComparison.OrdinalIgnoreCase) || area.StartsWith("Global", StringComparison.OrdinalIgnoreCase)) return "M";
        if (area.StartsWith("Local", StringComparison.OrdinalIgnoreCase)) return "L";
        return first.ToString();
    }

    /// <summary>Size letter as in the STL source: B for byte, W for word, D for double word; empty for bits.</summary>
    public static string SizeLetter(string type)
    {
        if (string.Equals(type, "Bit", StringComparison.OrdinalIgnoreCase)) return "";
        if (type.StartsWith("Byte", StringComparison.OrdinalIgnoreCase)) return "B";
        if (type.StartsWith("LWord", StringComparison.OrdinalIgnoreCase)) return "LW";
        if (type.StartsWith("Word", StringComparison.OrdinalIgnoreCase)) return "W";
        if (type.StartsWith("DWord", StringComparison.OrdinalIgnoreCase)) return "D";
        return type.Length > 0 ? type.Substring(0, 1) : "";
    }

    private static string CallText(XElement call)
    {
        // The CALL token is a separate StlStatement child and is rendered by the caller, so it is not repeated here.
        var text = new StringBuilder(call.Attr("Name"));
        var instance = call.Child("Instance");
        if (instance != null) text.Append(", ").Append(Components(instance));
        var parameters = call.Children("Parameter").ToList();
        if (parameters.Count == 0) return text.ToString();
        text.Append("(");
        for (var i = 0; i < parameters.Count; i++)
        {
            if (i > 0) text.Append(", ");
            text.Append(parameters[i].Attr("Name"));
            var value = string.Join(" ", parameters[i].Elements().Select(AccessText).Where(v => v.Length > 0));
            if (value.Length > 0) text.Append(" := ").Append(value);
        }
        return text.Append(")").ToString();
    }
}
