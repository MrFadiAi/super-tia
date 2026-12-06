using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SuperTia.Openness.Openness;

/// <summary>
/// Reconstructs readable STL source from the tokenized Openness StatementList XML, so the read
/// tools (<c>get_block_content</c>) and the search index (<c>search_code</c> / <c>tag_usage</c>)
/// expose CODE instead of raw &lt;Component&gt;/&lt;StlToken&gt; XML. STL — the common case — is
/// fully reconstructed; any other language, or a parse failure, returns the raw XML unchanged
/// (safe fallback). Ported from the working Python parser in
/// <c>Extract_PLC_Data_GUI/extract_plc_full.py</c> (<c>reconstruct_stl</c> / <c>_collect_stl_symbol</c>
/// / <c>extract_code_from_block</c>).
/// </summary>
internal static class BlockSourceReconstructor
{
    /// <summary>STL tokens that are NOT already their own mnemonic. Everything else in Openness
    /// StatementList XML serializes as its mnemonic verbatim (A / AN / O / L / T / S / R / ...),
    /// so it is emitted unchanged. Mirrors the Python <c>token_map</c> exactly.</summary>
    private static readonly Dictionary<string, string> TokenMap = new(StringComparer.Ordinal)
    {
        ["Assign"]   = "=",
        ["A_BRACK"]  = "A(",
        ["AN_BRACK"] = "AN(",
        ["O_BRACK"]  = "O(",
        ["ON_BRACK"] = "ON(",
        ["BRACKET"]  = ")",
        ["NOP_0"]    = "NOP 0",
        ["ADD_R"]    = "+R",
        ["SUB_R"]    = "-R",
        ["MUL_R"]    = "*R",
        ["DIV_R"]    = "/R",
        // Comparisons: TIA exports them under internal box names (EQ_I/NE_I/...) while the
        // STL editor shows real mnemonics (==I/<>I/...). Left unmapped, the reconstructed
        // code taught the agent the internal names and it wrote EQ_I back into code it
        // showed the user — "EQ_I instead of ==I" (user-reported, 2026-10-13).
        ["EQ_I"]     = "==I",
        ["EQ_D"]     = "==D",
        ["EQ_R"]     = "==R",
        ["NE_I"]     = "<>I",
        ["NE_D"]     = "<>D",
        ["NE_R"]     = "<>R",
        ["GT_I"]     = ">I",
        ["GT_D"]     = ">D",
        ["GT_R"]     = ">R",
        ["LT_I"]     = "<I",
        ["LT_D"]     = "<D",
        ["LT_R"]     = "<R",
        ["GE_I"]     = ">=I",
        ["GE_D"]     = ">=D",
        ["GE_R"]     = ">=R",
        ["LE_I"]     = "<=I",
        ["LE_D"]     = "<=D",
        ["LE_R"]     = "<=R",
        ["Rise"]     = "FP",
        ["Fall"]     = "FN",
        ["OnDelay"]  = "SD",
        ["OffDelay"] = "SF",
    };

    /// <summary>"--- FILE: name ---" separator lines <see cref="BlockExporter"/> prepends to a
    /// multi-file <c>ExportAsDocuments</c> result — strip them before parsing.</summary>
    private static readonly Regex FileSeparator =
        new(@"(?m)^---\s*FILE:.*?---\s*$", RegexOptions.Compiled);

    /// <summary>Splits a concatenated export (multiple <c>&lt;?xml ?&gt;</c> documents) into
    /// individually-parseable chunks.</summary>
    private static readonly Regex XmlDeclaration =
        new(@"<\?xml[^>]*\?>", RegexOptions.Compiled | RegexOptions.Singleline);

    /// <summary>
    /// Reconstruct readable source for a block export. STL and SCL networks are reconstructed
    /// from their tokenized XML; DBs (any block whose <c>&lt;Interface&gt;</c> is the only
    /// meaningful content) render as a deterministic struct listing; any other programming
    /// language (or an unrecoverable parse failure) returns <paramref name="xml"/> unchanged so
    /// callers never lose data.
    /// </summary>
    /// <remarks>
    /// DB reconstruction MUST come before the STL/SCL fall-through. Without it, a DB returns the
    /// raw Openness XML, which (a) is unreadable in the PLC Compare drill-in diff and (b) leaks
    /// <c>&lt;DocumentInfo&gt;&lt;Created&gt;</c> timestamps that differ on every export, so two
    /// exports of an identical DB diff and every DB is falsely classified as "Changed".
    /// </remarks>
    public static string Reconstruct(string? xml, string? programmingLanguage)
    {
        if (string.IsNullOrEmpty(xml))
        {
            return string.Empty;
        }

        var isStl = IsStl(programmingLanguage);
        var isScl = IsScl(programmingLanguage);
        var isDbLanguage = IsDb(programmingLanguage);

        // DB interface rendering — handles DBs (language="DB" or GlobalDB/InstanceDB root) and
        // any other non-STL/SCL block that exposes an <Interface> (FBD/GRAPH blocks with
        // instance params). Rendered output derives ONLY from <AttributeList>(Name/Number) +
        // <Interface>, so it is timestamp-free and stable across exports.
        if (isDbLanguage || (!isStl && !isScl))
        {
            try
            {
                var cleaned = FileSeparator.Replace(xml, string.Empty);
                var doc = XDocument.Parse(cleaned);
                if (isDbLanguage || IsGlobalDbRoot(doc) || HasInterface(doc))
                {
                    // The label follows the shape, not only the language string: a DB by language or by
                    // root element (which sits under the export's <Document> wrapper) is DATA_BLOCK; any
                    // other interface-only text (LAD/FBD have no TIA text form) names its real language.
                    var isDbByShape = doc.Root is XElement shapeRoot
                        && shapeRoot.DescendantsAndSelf().Any(e =>
                            e.Name.LocalName == "SW.Blocks.GlobalDB" || e.Name.LocalName == "SW.Blocks.InstanceDB");
                    var text = ReconstructDb(doc, isDbLanguage || isDbByShape
                        ? "DATA_BLOCK"
                        : "BLOCK (" + programmingLanguage + ")");

                    if (!isDbLanguage && !isDbByShape)
                    {
                        // LAD/FBD have no statement-list form: the reconstructed text carries the
                        // interface only, and the body is the XML. Say so instead of a silent drop.
                        text += "\n\n// The body of this graphic-language block is not shown as text: LAD and FBD have no statement-list form. Call get_block_content again with raw=true to read the full XML with every network.";
                    }

                    return text;
                }
            }
            catch
            {
                if (isDbLanguage)
                {
                    // A DB we can't parse: emit a minimal stub rather than the raw XML, so a
                    // parse hiccup never reintroduces the timestamp-leak / false-"Changed" bug.
                    return "DATA_BLOCK\nSTRUCT\nEND_STRUCT\n";
                }
                // Non-DB without a parseable interface: fall through to the raw-XML return.
            }
        }

        if (!isStl && !isScl)
        {
            return xml;
        }

        try
        {
            var compileUnits = CollectCompileUnits(xml);
            if (compileUnits.Count == 0)
            {
                return xml;
            }

            var sb = new StringBuilder();
            var network = 0;
            foreach (var compileUnit in compileUnits)
            {
                var languageRoot = isStl ? FindStatementList(compileUnit) : FindStructuredText(compileUnit);
                if (languageRoot == null)
                {
                    continue;
                }

                network++;
                if (sb.Length > 0)
                {
                    sb.Append('\n');
                }

                var title = CompileUnitTitle(compileUnit);
                sb.Append("// Network ").Append(network);
                if (!string.IsNullOrWhiteSpace(title))
                {
                    sb.Append(": ").Append(title.Trim());
                }
                sb.Append('\n');
                sb.Append(isStl ? ReconstructStl(languageRoot) : ReconstructScl(languageRoot));
            }

            return sb.Length == 0 ? xml : sb.ToString();
        }
        catch
        {
            return xml;
        }
    }

    /// <summary>The network title of a compile unit, or "" when it has none. Reads the unit's
    /// direct ObjectList MultilingualText(CompositionName="Title") dialect and the
    /// AttributeList Title fallback; the block-level title lives on the block's own ObjectList
    /// and must not leak into network headers.</summary>
    private static string CompileUnitTitle(XElement compileUnit)
    {
        foreach (var objectList in compileUnit.Elements().Where(e => e.Name.LocalName == "ObjectList"))
        {
            foreach (var text in objectList.Elements()
                .Where(e => e.Name.LocalName == "MultilingualText"
                    && string.Equals(e.Attribute("CompositionName")?.Value, "Title", StringComparison.Ordinal))
                .SelectMany(mlt => mlt.Elements().Where(e => e.Name.LocalName == "ObjectList"))
                .SelectMany(ol => ol.Elements().Where(e => e.Name.LocalName == "MultilingualTextItem"))
                .SelectMany(item => item.Elements().Where(e => e.Name.LocalName == "AttributeList"))
                .Select(attrs => attrs.Elements().FirstOrDefault(e => e.Name.LocalName == "Text")?.Value))
            {
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text.Trim();
                }
            }
        }

        var titleElement = compileUnit.Elements().FirstOrDefault(e => e.Name.LocalName == "AttributeList")
            ?.Elements().FirstOrDefault(e => e.Name.LocalName == "Title");
        var multi = titleElement?.Elements().FirstOrDefault(e => e.Name.LocalName == "MultiLanguageText");
        if (multi is not null)
        {
            var text = multi.Attribute("Text")?.Value;
            if (string.IsNullOrWhiteSpace(text))
            {
                text = multi.Value;
            }
            if (!string.IsNullOrWhiteSpace(text))
            {
                return text.Trim();
            }
        }

        return "";
    }

    // ---------------------------------------------------------------- DB reconstruction
    // Real TIA Openness DB exports carry <SW.Blocks.GlobalDB> + <AttributeList>(Name/Number/
    // ProgrammingLanguage=DB) + <Interface><Sections xmlns="...Interface/v5"><Section Name="Static">
    // with nested <Member>s. Members can themselves be Structs containing further Members
    // (recursion required). The renderer matches by LocalName so the interface namespace does
    // not matter. Everything is derived from <AttributeList> + <Interface>; never from
    // <DocumentInfo>/<Created>/<InstalledProducts> (those carry export timestamps that would
    // make identical DBs falsely "Changed" in PLC Compare).

    private static bool IsDb(string? programmingLanguage)
        => !string.IsNullOrEmpty(programmingLanguage)
           && programmingLanguage.Equals("DB", StringComparison.OrdinalIgnoreCase);

    private static bool IsGlobalDbRoot(XDocument doc)
        => doc.Root is XElement root
           && (root.Name.LocalName == "SW.Blocks.GlobalDB"
               || root.Name.LocalName == "SW.Blocks.InstanceDB");

    private static bool HasInterface(XDocument doc)
        => doc.Descendants().Any(e => e.Name.LocalName == "Interface");

    /// <summary>Render a DB (or any block with an <Interface>) as a readable STRUCT listing.
    /// Never throws — on a parse hiccup, emits whatever was parsed, NOT the raw XML.</summary>
    private static string ReconstructDb(XDocument doc, string label)
    {
        var root = doc.Root;
        var sb = new StringBuilder();

        // Header: <label> "Name" / DB Number — derives from <AttributeList> only. The label is
        // DATA_BLOCK for data blocks; a graphics-language block whose only text form is the
        // interface is labeled with its real language (BLOCK (LAD)), not as a data block.
        var attributeList = root?.Descendants().FirstOrDefault(e => e.Name.LocalName == "AttributeList");
        var name = attributeList?.Elements().FirstOrDefault(e => e.Name.LocalName == "Name")?.Value;
        var number = attributeList?.Elements().FirstOrDefault(e => e.Name.LocalName == "Number")?.Value;

        if (!string.IsNullOrEmpty(name))
        {
            sb.Append(label).Append(" \"").Append(name).Append("\"");
            if (!string.IsNullOrEmpty(number))
            {
                sb.Append(" / DB ").Append(number);
            }
            sb.Append('\n');
        }

        sb.Append("STRUCT\n");

        var interfaceElement = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Interface");
        var sectionsElement = interfaceElement?.Elements().FirstOrDefault(e => e.Name.LocalName == "Sections");

        if (sectionsElement != null)
        {
            foreach (var section in sectionsElement.Elements().Where(e => e.Name.LocalName == "Section"))
            {
                var sectionName = section.Attribute("Name")?.Value ?? "Static";
                sb.Append("  // ").Append(sectionName).Append('\n');
                foreach (var member in section.Elements().Where(e => e.Name.LocalName == "Member"))
                {
                    AppendDbMember(sb, member, indent: 1);
                }
            }
        }

        sb.Append("END_STRUCT\n");
        return sb.ToString();
    }

    /// <summary>Append one Member line and, if it has child Members (a Struct), recurse with
    /// one more indent level followed by an <c>END_STRUCT</c> at the opener's indent. Leaf
    /// members render <c>Name : Type := StartValue;</c> plus a <c>(* Accessibility, Remanence *)</c>
    /// annotation when those attributes are present and non-default.</summary>
    private static void AppendDbMember(StringBuilder sb, XElement member, int indent)
    {
        var name = member.Attribute("Name")?.Value ?? "";
        var datatype = member.Attribute("Datatype")?.Value
                       ?? member.Attribute("DataType")?.Value
                       ?? "";

        var indentStr = new string(' ', indent * 2);
        var childMembers = member.Elements().Where(e => e.Name.LocalName == "Member").ToList();
        // Treat as a struct when it has child Members OR declares Datatype="Struct" (an empty
        // struct has no children but should still open/close with END_STRUCT, not emit a ';').
        var isStruct = childMembers.Count > 0
                       || datatype.Equals("Struct", StringComparison.OrdinalIgnoreCase);

        sb.Append(indentStr).Append(name).Append(" : ").Append(datatype);

        if (isStruct)
        {
            var annotations = CollectDbAnnotations(member);
            if (annotations.Count > 0)
            {
                sb.Append(" (* ").Append(string.Join(", ", annotations)).Append(" *)");
            }
            sb.Append('\n');

            foreach (var child in childMembers)
            {
                AppendDbMember(sb, child, indent + 1);
            }

            sb.Append(indentStr).Append("END_STRUCT\n");
        }
        else
        {
            // Leaf: start value + semicolon + optional annotations + the member's comment (as TIA's
            // own text shows it, after the member).
            var startValue = member.Elements().FirstOrDefault(e => e.Name.LocalName == "StartValue")?.Value;
            if (!string.IsNullOrEmpty(startValue))
            {
                sb.Append(" := ").Append(startValue);
            }
            sb.Append(';');

            var annotations = CollectDbAnnotations(member);
            if (annotations.Count > 0)
            {
                sb.Append(" (* ").Append(string.Join(", ", annotations)).Append(" *)");
            }

            var comment = member.Elements().FirstOrDefault(e => e.Name.LocalName == "Comment")
                ?.Elements().FirstOrDefault(e => e.Name.LocalName == "MultiLanguageText")?.Value;
            if (!string.IsNullOrWhiteSpace(comment))
            {
                sb.Append("  // ").Append(comment.Trim());
            }
            sb.Append('\n');
        }
    }

    /// <summary>Non-default Accessibility / Remanence values, used for the trailing
    /// <c>(* ... *)</c> annotation. Default/empty values are omitted to keep output minimal.</summary>
    private static List<string> CollectDbAnnotations(XElement member)
    {
        var annotations = new List<string>();
        var accessibility = member.Attribute("Accessibility")?.Value;
        if (!string.IsNullOrEmpty(accessibility)
            && !accessibility.Equals("Default", StringComparison.OrdinalIgnoreCase))
        {
            annotations.Add(accessibility);
        }

        var remanence = member.Attribute("Remanence")?.Value;
        if (!string.IsNullOrEmpty(remanence)
            && !remanence.Equals("Default", StringComparison.OrdinalIgnoreCase))
        {
            annotations.Add(remanence);
        }

        return annotations;
    }

    /// <summary>Every <c>&lt;CompileUnit&gt;</c> / <c>&lt;SW.Blocks.CompileUnit&gt;</c> across the
    /// (possibly multi-document) export, each representing one network.</summary>
    private static List<XElement> CollectCompileUnits(string xml)
    {
        var result = new List<XElement>();
        var cleaned = FileSeparator.Replace(xml, string.Empty);
        foreach (var part in XmlDeclaration.Split(cleaned))
        {
            var trimmed = part.TrimStart();
            if (trimmed.Length == 0)
            {
                continue;
            }

            try
            {
                var root = XDocument.Parse(trimmed).Root;
                if (root != null)
                {
                    result.AddRange(root.Descendants().Where(IsCompileUnit));
                }
            }
            catch
            {
                /* skip an unparseable chunk; caller falls back to raw XML if nothing parses */
            }
        }

        return result;
    }

    /// <summary>Walk <c>CompileUnit &gt; AttributeList &gt; NetworkSource &gt; StatementList</c>
    /// and return the StatementList (the STL token stream) for one network.</summary>
    private static XElement? FindStatementList(XElement compileUnit)
    {
        var attributeList = compileUnit.Elements().FirstOrDefault(e => e.Name.LocalName == "AttributeList");
        var networkSource = attributeList?.Elements().FirstOrDefault(e => e.Name.LocalName == "NetworkSource");
        return networkSource?.Elements().FirstOrDefault(e => e.Name.LocalName == "StatementList");
    }

    /// <summary>As <see cref="FindStatementList"/> but for SCL: returns the
    /// <c>StructuredText</c> element under <c>NetworkSource</c>.</summary>
    private static XElement? FindStructuredText(XElement compileUnit)
    {
        var attributeList = compileUnit.Elements().FirstOrDefault(e => e.Name.LocalName == "AttributeList");
        var networkSource = attributeList?.Elements().FirstOrDefault(e => e.Name.LocalName == "NetworkSource");
        return networkSource?.Elements().FirstOrDefault(e => e.Name.LocalName == "StructuredText");
    }

    /// <summary>
    /// Reconstruct readable SCL from a <c>StructuredText</c> element. SCL XML is a flat stream of
    /// layout tokens (Token/Blank/Text/NewLine) plus operands (Access). The common operands reuse
    /// <see cref="AppendOperand"/> (GlobalVariable/LocalVariable/Constant). Ported from the Python
    /// <c>_append_scl_part</c>; rare constructs (call parameter lists, absolute addresses) are
    /// skipped gracefully rather than crashing.
    /// </summary>
    private static string ReconstructScl(XElement structuredText)
    {
        var sb = new StringBuilder();
        foreach (var child in structuredText.Elements())
        {
            AppendSclPart(sb, child);
        }

        return sb.ToString();
    }

    private static void AppendSclPart(StringBuilder sb, XElement element)
    {
        switch (element.Name.LocalName)
        {
            case "Token":
            case "NamePart":
                AppendAttribute(sb, element, "Text");
                break;

            case "Blank":
                sb.Append(' ', ParseIntAttribute(element, "Num", 1));
                break;

            case "Text":
                sb.Append(element.Value ?? string.Empty);
                break;

            case "NewLine":
                sb.Append('\n', ParseIntAttribute(element, "Num", 1));
                break;

            case "Date":
            case "Time":
                AppendAttribute(sb, element, "Value");
                break;

            case "LineComment":
                AppendCommentText(sb, element, "//");
                break;

            case "BlockComment":
                sb.Append("(*");
                foreach (var sub in element.Elements())
                {
                    if (sub.Name.LocalName == "Text")
                    {
                        sb.Append(sub.Value ?? string.Empty);
                    }
                    else if (sub.Name.LocalName == "NewLine")
                    {
                        sb.Append('\n');
                    }
                }

                sb.Append("*)");
                break;

            case "Access":
                // Reuses the STL operand handler: GlobalVariable -> "Tag", LocalVariable -> #name,
                // Literal/TypedConstant -> value, Call -> "Block", Label -> bare name. SCL-only
                // scopes (Address/LocalConstant/Input/...) are not handled here and are skipped.
                AppendOperand(sb, element);
                break;
        }
    }

    /// <summary>Absolute address operand: %I0.7 / %QW4 / %MD10 / %LB16 / %DB1002.DBD64, from the
    /// access XML's Area, Type and (Byte/Bit)Offset attributes. Real TIA exports carry them on a
    /// child &lt;Address&gt; element; attributes directly on &lt;Access&gt; stay supported as the
    /// fallback dialect. Unknown areas render with the raw area name.</summary>
    private static string FormatAddress(XElement access)
    {
        var addr = access.Elements().FirstOrDefault(e => e.Name.LocalName == "Address") ?? access;
        var area = addr.Attribute("Area")?.Value ?? "";
        var type = addr.Attribute("Type")?.Value ?? "";
        var blockNumber = addr.Attribute("BlockNumber")?.Value ?? "";
        if (area == "DB" && blockNumber.Length > 0)
        {
            var dbByte = ParseIntAttribute(addr, "ByteOffset", 0);
            var dbBit = ParseIntAttribute(addr, "BitOffset", 0);
            return type == "Bool"
                ? $"%DB{blockNumber}.DBX{dbByte}.{dbBit}"
                : $"%DB{blockNumber}.DB{SizeLetter(type)}{dbByte}";
        }
        var letter = area switch
        {
            "Inputs" => "I",
            "Outputs" => "Q",
            "Memory" => "M",
            "Local" => "L",
            "Timers" => "T",
            "Counters" => "C",
            "Diagnostics" => "P",
            _ => area.Length > 0 ? area : "",
        };
        var byteOffset = ParseIntAttribute(addr, "ByteOffset", 0);
        var bitOffset = ParseIntAttribute(addr, "BitOffset", 0);
        var prefix = "%" + letter + SizeLetter(type);
        return type == "Bit" ? prefix + byteOffset + "." + bitOffset : prefix + byteOffset;
    }

    /// <summary>The size letter of an address type: B/W/D, empty for Bit and unknown types.</summary>
    private static string SizeLetter(string type) => type switch
    {
        "Byte" => "B",
        "Word" => "W",
        "DWord" => "D",
        "Real" => "D",
        _ => "",
    };

    private static void AppendAttribute(StringBuilder sb, XElement element, string attributeName)
    {
        var value = element.Attribute(attributeName)?.Value;
        if (!string.IsNullOrEmpty(value))
        {
            sb.Append(value);
        }
    }

    private static int ParseIntAttribute(XElement element, string attributeName, int defaultValue)
        => int.TryParse(element.Attribute(attributeName)?.Value, out var n) ? n : defaultValue;

    /// <summary>Append a line/block comment's text. SCL comments carry their text in
    /// <c>&lt;Text&gt;</c> children (or directly). <paramref name="prefix"/> is <c>//</c> or empty.</summary>
    private static void AppendCommentText(StringBuilder sb, XElement element, string prefix)
    {
        var hasTextChild = false;
        foreach (var text in element.Elements().Where(e => e.Name.LocalName == "Text"))
        {
            hasTextChild = true;
            sb.Append(prefix).Append(text.Value ?? string.Empty);
        }

        if (!hasTextChild && !string.IsNullOrEmpty(element.Value))
        {
            sb.Append(prefix).Append(element.Value);
        }
    }

    private static string ReconstructStl(XElement statementList)
    {
        var sb = new StringBuilder();
        foreach (var stmt in statementList.Elements())
        {
            if (stmt.Name.LocalName != "StlStatement")
            {
                continue;
            }

            var tokenText = stmt.Elements()
                .FirstOrDefault(e => e.Name.LocalName == "StlToken")?
                .Attribute("Text")?.Value ?? string.Empty;

            if (tokenText == "EMPTY_LINE")
            {
                sb.Append('\n');
                continue;
            }

            if (tokenText == "COMMENT")
            {
                foreach (var lineComment in stmt.Elements().Where(e => e.Name.LocalName == "LineComment"))
                {
                    foreach (var text in lineComment.Elements().Where(e => e.Name.LocalName == "Text"))
                    {
                        sb.Append("      //").Append(text.Value ?? string.Empty).Append('\n');
                    }
                }
                continue;
            }

            var mnemonic = MapToken(tokenText);
            if (mnemonic == ")")
            {
                sb.Append("      )\n");
                continue;
            }

            // Label DEFINITION: a <LabelDeclaration><Label Name="KLAAR"/></LabelDeclaration>
            // child (before the token). Real TIA renders the label at column 0 with the
            // statement on the SAME line and no instruction indent ("KLAAR: NOP 0"). Jump
            // TARGETS are the other role — <Access Scope="Label"> handled by AppendOperand.
            var labelDeclaration = stmt.Elements()
                .FirstOrDefault(e => e.Name.LocalName == "LabelDeclaration");
            if (labelDeclaration != null)
            {
                var labelName = labelDeclaration.Elements()
                    .FirstOrDefault(e => e.Name.LocalName == "Label")?
                    .Attribute("Name")?.Value ?? string.Empty;
                sb.Append(labelName).Append(": ");
            }
            else
            {
                sb.Append("      ");
            }

            sb.Append(mnemonic).Append("     ");
            foreach (var child in stmt.Elements())
            {
                var localName = child.Name.LocalName;
                if (localName == "StlToken" || localName == "LineComment" || localName == "LabelDeclaration")
                {
                    continue;
                }

                if (localName == "Access")
                {
                    AppendOperand(sb, child);
                }
            }
            sb.Append('\n');
        }

        return sb.ToString();
    }

    private static string MapToken(string tokenText)
        => TokenMap.TryGetValue(tokenText, out var mnemonic) ? mnemonic : tokenText;

    private static void AppendOperand(StringBuilder sb, XElement access)
    {
        switch (access.Attribute("Scope")?.Value ?? string.Empty)
        {
            case "GlobalVariable":
                foreach (var symbol in access.Elements().Where(e => e.Name.LocalName == "Symbol"))
                {
                    sb.Append(CollectSymbol(symbol));
                }
                break;

            case "LocalVariable":
                sb.Append('#');
                // Locals are '#name' (never quoted, unlike globals '"Name"').
                foreach (var symbol in access.Elements().Where(e => e.Name.LocalName == "Symbol"))
                {
                    sb.Append(CollectSymbol(symbol, quoteFirst: false));
                }
                break;

            case "Address":
                // Absolute addresses (%I0.7, %QW4, %MD10, %LB16 ...): the area letter, the size letter
                // from the access Type, and the offsets the XML carries. Without this case the operand
                // vanished silently - four operand-less "L" lines in one V21 block were the swarm proof.
                sb.Append(FormatAddress(access));
                break;

            case "LiteralConstant":
            case "TypedConstant":
                foreach (var constant in access.Elements().Where(e => e.Name.LocalName == "Constant"))
                {
                    var value = constant.Elements().FirstOrDefault(e => e.Name.LocalName == "ConstantValue");
                    if (value != null)
                    {
                        sb.Append(value.Value ?? string.Empty);
                    }
                }
                break;

            case "Call":
                AppendCall(sb, access);
                break;

            case "Label":
                // Jump target ("JCN     KLAAR"). No colon here — the definition site
                // (ReconstructStl) writes its own "KLAAR: " prefix.
                foreach (var label in access.Elements().Where(e => e.Name.LocalName == "Label"))
                {
                    sb.Append(label.Attribute("Name")?.Value ?? string.Empty);
                }
                break;
        }
    }

    /// <summary>Reconstruct a block call: "NAME" followed by one "PARAM := value"
    /// line per parameter. Real TIA Openness stores each &lt;Parameter&gt; with only
    /// the value &lt;Access&gt; (no ':=' token, no newline), so the reconstructor
    /// renders the separator and line breaks itself. Without this the call rendered
    /// as a bare "NAME" with every parameter dropped — which made the AI report
    /// "call has NO parameters" (a false finding). Handles STL block calls and the
    /// SCL Access=Call path (same shape).</summary>
    private static void AppendCall(StringBuilder sb, XElement access)
    {
        foreach (var info in access.Elements().Where(e => e.Name.LocalName == "CallInfo" || e.Name.LocalName == "Instruction"))
        {
            var name = info.Attribute("Name")?.Value;
            if (info.Name.LocalName == "Instruction")
            {
                // A typed basic instruction of SCL ("LIMIT" with the value_type template Int is LIMIT_INT
                // in the editor): unquoted, with the type appended upper-case (the editor's mnemonic
                // form, the way TIA's own "generate externals" text writes it). A CallInfo (a block
                // call) keeps its quotes.
                var type = info.Elements().FirstOrDefault(e => e.Name.LocalName == "TemplateValue"
                    && string.Equals(e.Attribute("Name")?.Value, "value_type", StringComparison.Ordinal))?.Value;
                if (!string.IsNullOrEmpty(name))
                {
                    sb.Append(name).Append(string.IsNullOrEmpty(type) ? "" : "_" + type.ToUpperInvariant());
                }
            }
            else if (!string.IsNullOrEmpty(name))
            {
                sb.Append('"').Append(name).Append('"');
                // An FB call carries its instance DB as a CallInfo <Instance> child; TIA's own
                // text renders the call as CALL "FB", "DB".
                var instance = info.Elements().FirstOrDefault(e => e.Name.LocalName == "Instance");
                if (instance is not null)
                {
                    var dbName = instance.Attribute("Name")?.Value;
                    if (string.IsNullOrEmpty(dbName))
                    {
                        var symbol = instance.Elements().FirstOrDefault(e => e.Name.LocalName == "Symbol");
                        dbName = symbol is null ? null : CollectSymbol(symbol);
                    }
                    if (!string.IsNullOrEmpty(dbName))
                    {
                        sb.Append(", \"").Append(dbName).Append('"');
                    }
                }
            }

            foreach (var parameter in info.Elements().Where(e => e.Name.LocalName == "Parameter"))
            {
                var pname = parameter.Attribute("Name")?.Value ?? string.Empty;
                // Output parameters assign with "=>" instead of ":=" — pick the separator
                // from the parameter's own assignment token.
                var separator = " := ";
                foreach (var token in parameter.Elements().Where(e => e.Name.LocalName == "Token"))
                {
                    var text = token.Attribute("Text")?.Value;
                    if (text == ":=" || text == "=>")
                    {
                        separator = " " + text + " ";
                        break;
                    }
                }

                sb.Append('\n').Append("      ").Append(pname).Append(separator);
                foreach (var child in parameter.Elements())
                {
                    // SCL call parameters carry full EXPRESSIONS — Token (OR/NOT/AND/=/
                    // parens), Blank, NewLine, comments and multiple Accesses — not just
                    // one value Access. Rendering only the Access children glued operands
                    // together ("A""B") and silently dropped every NOT/AND/paren/comparison,
                    // which made the AI report the user's NOT inversions as missing (false
                    // finding, chat 5332e496). Render every child through the SCL token
                    // renderer; only the assignment token is skipped — already emitted above.
                    if (child.Name.LocalName == "Token")
                    {
                        var text = child.Attribute("Text")?.Value;
                        if (text == ":=" || text == "=>")
                        {
                            continue;
                        }
                    }

                    AppendSclPart(sb, child);
                }
                // Unconnected parameter (no <Access>) leaves a bare separator — rare,
                // and still better than silently dropping it.
            }
        }
    }

    /// <summary>Build the dotted symbol path for an operand. The first <c>Component</c>
    /// (DB/FC/FB) is quoted for GLOBAL symbols (<c>"Name"</c>) but left unquoted for LOCAL
    /// symbols (<c>#name</c>); later components quote only when HasQuotes=true. Array indexes
    /// (<c>data[1]</c>, <c>data[#i]</c>) are reconstructed from the indexed Component.</summary>
    private static string CollectSymbol(XElement symbol, bool quoteFirst = true)
    {
        var segments = new List<string>();
        foreach (var child in symbol.Elements())
        {
            if (child.Name.LocalName != "Component")
            {
                continue;
            }

            var name = child.Attribute("Name")?.Value ?? string.Empty;
            string segment;
            if (segments.Count == 0)
            {
                segment = quoteFirst ? "\"" + name + "\"" : name;
            }
            else
            {
                var hasQuotes = false;
                foreach (var attr in child.Elements().Where(e => e.Name.LocalName == "BooleanAttribute"))
                {
                    if ((attr.Attribute("Name")?.Value ?? string.Empty) == "HasQuotes")
                    {
                        hasQuotes = (attr.Value ?? string.Empty)
                            .Trim()
                            .Equals("true", StringComparison.OrdinalIgnoreCase);
                    }
                }
                segment = hasQuotes ? "\"" + name + "\"" : name;
            }

            // Array index: current TIA encodes it as Component AccessModifier="Array"
            // with a child <Access>; older TIA uses Token "[" + Access + Token "]"
            // inside the Component. Without this the index is silently dropped
            // (data[1] -> data), which produced false "all registers collide" findings.
            var index = CollectArrayIndex(child);
            if (!string.IsNullOrEmpty(index))
            {
                segment += "[" + index + "]";
            }

            segments.Add(segment);
        }

        return string.Join(".", segments);
    }

    /// <summary>Extract an array index from a Component's children. Handles both the
    /// current TIA form (<c>Component AccessModifier="Array"</c> with a child
    /// <c>&lt;Access&gt;</c>) and the older <c>Token "[" + Access + Token "]"</c> form.
    /// Ported from the Python <c>_collect_array_index</c>.</summary>
    private static string CollectArrayIndex(XElement component)
    {
        // Current form: <Component Name="x" AccessModifier="Array"><Access>idx</Access></Component>
        if ((component.Attribute("AccessModifier")?.Value ?? string.Empty) == "Array")
        {
            var sb = new StringBuilder();
            foreach (var access in component.Elements().Where(e => e.Name.LocalName == "Access"))
            {
                AppendOperand(sb, access);
            }

            return sb.ToString();
        }

        // Older form: Token "[" + Access + Token "]" as children of the Component.
        var hasOpenBracket = component.Elements()
            .Any(e => e.Name.LocalName == "Token" && (e.Attribute("Text")?.Value ?? string.Empty) == "[");
        if (!hasOpenBracket)
        {
            return string.Empty;
        }

        var idx = new StringBuilder();
        var inBracket = false;
        foreach (var c in component.Elements())
        {
            var tag = c.Name.LocalName;
            if (tag == "Token")
            {
                var text = c.Attribute("Text")?.Value ?? string.Empty;
                if (text == "[")
                {
                    inBracket = true;
                    continue;
                }

                if (text == "]")
                {
                    break; // closes the index; exits the foreach
                }

                if (inBracket)
                {
                    idx.Append(text);
                }
            }
            else if (tag == "Access" && inBracket)
            {
                AppendOperand(idx, c);
            }
        }

        return idx.ToString();
    }

    private static bool IsCompileUnit(XElement e)
    {
        var localName = e.Name.LocalName;
        return localName == "CompileUnit" || localName == "SW.Blocks.CompileUnit";
    }

    private static bool IsStl(string? programmingLanguage)
        => !string.IsNullOrEmpty(programmingLanguage)
           && programmingLanguage.Equals("STL", StringComparison.OrdinalIgnoreCase);

    private static bool IsScl(string? programmingLanguage)
        => !string.IsNullOrEmpty(programmingLanguage)
           && programmingLanguage.Equals("SCL", StringComparison.OrdinalIgnoreCase);
}
