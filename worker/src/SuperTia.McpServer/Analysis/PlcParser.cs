// Ported from the MIT-licensed Python host (dive-mcp-host, fork of
// OpenAgentPlatform/dive-mcp-host): dive_mcp_host/extraction/plc_parser.py
// ("PLC Program Block Extractor (Offline)", itself adapted from
// Extract_PLC_Data_GUI/src/extract_plc_full.py).
//
// Differences to the Python module (all deliberate, see worker/docs/plc-analysis.md):
//  * XML is read with System.Xml.Linq; element matching is namespace-agnostic (LocalName) exactly
//    like Python's strip_ns().
//  * Only the metadata that ends up in the BlockResult model is read (Python also collected
//    memory layout, installed products, cultures, ... and then dropped them).
//  * The STL reconstructor maps the internal comparison box names (EQ_I, NE_D, ...) to the real
//    STL mnemonics (==I, <>D, ...) — the same map the worker's BlockSourceReconstructor uses.
//    The Python module emitted the internal names and relied on a prompt rule to fix them up.
//  * ParseBlockDocument / BuildExtraction are public so the live (plcName) source of
//    extract_plc_blocks can reuse them on the XML the worker sends.

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace SuperTia.McpServer.Analysis;

/// <summary>Result of parsing one block file: a block, or an error, or neither (not a block file).</summary>
public sealed record BlockFileResult(BlockResult? Block, string? Error, string? ErrorFile)
{
    public static readonly BlockFileResult NotABlock = new(null, null, null);
}

/// <summary>Raw interface sections of a block (Python: the dict returned by parse_interface).</summary>
public sealed class InterfaceRaw
{
    public List<InterfaceMember> Inputs { get; } = new();
    public List<InterfaceMember> Outputs { get; } = new();
    public List<InterfaceMember> Inouts { get; } = new();
    public List<InterfaceMember> Statics { get; } = new();
    public List<InterfaceMember> Temps { get; } = new();
    public List<InterfaceMember> Constants { get; } = new();
    public List<InterfaceMember> Returns { get; } = new();

    /// <summary>Members of a section named "None" (global DB data) — counted, but not shown as interface.</summary>
    public List<InterfaceMember> Members { get; } = new();

    public BlockInterface ToBlockInterface() => new()
    {
        Inputs = new List<InterfaceMember>(Inputs),
        Outputs = new List<InterfaceMember>(Outputs),
        Inouts = new List<InterfaceMember>(Inouts),
        Statics = new List<InterfaceMember>(Statics),
        Temps = new List<InterfaceMember>(Temps),
        Constants = new List<InterfaceMember>(Constants),
        Returns = new List<InterfaceMember>(Returns),
    };

    public IEnumerable<List<InterfaceMember>> AllSections()
    {
        yield return Inputs;
        yield return Outputs;
        yield return Inouts;
        yield return Statics;
        yield return Temps;
        yield return Constants;
        yield return Members;
        yield return Returns;
    }
}

public static partial class PlcParser
{
    public const string DefaultLanguage = "en-US";

    /// <summary>Block type from the root's first recognised child element (Python: BLOCK_TYPES).</summary>
    public static readonly IReadOnlyDictionary<string, string> BlockTypes = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["SW.Blocks.FB"] = "FB",
        ["SW.Blocks.FC"] = "FC",
        ["SW.Blocks.OB"] = "OB",
        ["SW.Blocks.GlobalDB"] = "DB",
        ["SW.Blocks.InstanceDB"] = "IDB",
        ["SW.Types.PlcDataType"] = "UDT",
        ["SW.Types.PlcStruct"] = "STRUCT",
    };

    /// <summary>IEC address type mapping for DB areas (Python: IEC_TYPE_MAP).</summary>
    private static readonly IReadOnlyDictionary<string, string> IecTypeMap = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Bool"] = "X",
        ["Byte"] = "B",
        ["Word"] = "W",
        ["DWord"] = "D",
    };

    /// <summary>IEC address type mapping for I/Q/M areas, no X for Bool (Python: IEC_TYPE_MAP_FLAT).</summary>
    private static readonly IReadOnlyDictionary<string, string> IecTypeMapFlat = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Bool"] = "",
        ["Byte"] = "B",
        ["Word"] = "W",
        ["DWord"] = "D",
    };

    private static readonly IReadOnlyDictionary<string, string> SectionMap = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Input"] = "inputs",
        ["Output"] = "outputs",
        ["InOut"] = "inouts",
        ["Static"] = "statics",
        ["Temp"] = "temps",
        ["Constant"] = "constants",
        ["None"] = "members",
        ["Return"] = "returns",
    };

    /// <summary>STL tokens that are not their own mnemonic. Comparison box names (EQ_I ...) map to
    /// the real STL mnemonics (==I ...) — the fix the Python module left to a prompt rule.</summary>
    public static readonly IReadOnlyDictionary<string, string> StlTokenMap = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Assign"] = "=",
        ["A_BRACK"] = "A(",
        ["AN_BRACK"] = "AN(",
        ["O_BRACK"] = "O(",
        ["ON_BRACK"] = "ON(",
        ["BRACKET"] = ")",
        ["NOP_0"] = "NOP 0",
        ["ADD_R"] = "+R",
        ["SUB_R"] = "-R",
        ["MUL_R"] = "*R",
        ["DIV_R"] = "/R",
        ["EQ_I"] = "==I",
        ["EQ_D"] = "==D",
        ["EQ_R"] = "==R",
        ["NE_I"] = "<>I",
        ["NE_D"] = "<>D",
        ["NE_R"] = "<>R",
        ["GT_I"] = ">I",
        ["GT_D"] = ">D",
        ["GT_R"] = ">R",
        ["LT_I"] = "<I",
        ["LT_D"] = "<D",
        ["LT_R"] = "<R",
        ["GE_I"] = ">=I",
        ["GE_D"] = ">=D",
        ["GE_R"] = ">=R",
        ["LE_I"] = "<=I",
        ["LE_D"] = "<=D",
        ["LE_R"] = "<=R",
        ["Rise"] = "FP",
        ["Fall"] = "FN",
        ["OnDelay"] = "SD",
        ["OffDelay"] = "SF",
    };

    private static readonly XmlReaderSettings ReaderSettings = new()
    {
        DtdProcessing = DtdProcessing.Ignore,
        XmlResolver = null,
    };

    // ------------------------------------------------------------------ utility

    private static string Attr(XElement? e, string name)
    {
        var value = e?.Attribute(name)?.Value;
        return value ?? "";
    }

    private static XElement? Child(XElement e, string local)
        => e.Elements().FirstOrDefault(c => c.Name.LocalName == local);

    /// <summary>Python's <c>element.text</c>: the text between the start tag and the first child
    /// element (System.Xml.Linq's Value would concatenate every descendant text node).</summary>
    private static string PyText(XElement? e)
    {
        if (e is null)
        {
            return "";
        }

        var sb = new StringBuilder();
        foreach (var node in e.Nodes())
        {
            if (node is XText text)
            {
                sb.Append(text.Value);
            }
            else
            {
                break;
            }
        }

        return sb.ToString();
    }

    /// <summary>Python: <c>" " * int(num) if num else " "</c> (truthiness of the attribute string).</summary>
    private static string Repeated(string? attribute, char c)
    {
        if (attribute is not null && int.TryParse(attribute.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n))
        {
            return new string(c, n);
        }

        return c.ToString();
    }

    private static bool HasQuotes(XElement component)
        => component.Elements().Any(a => a.Name.LocalName == "BooleanAttribute"
                                          && Attr(a, "Name") == "HasQuotes"
                                          && PyText(a) == "true");

    /// <summary>Resolve a path the way Python's Path.resolve().as_posix() did (absolute, forward slashes).</summary>
    public static string ResolvePosix(string path)
    {
        var full = Path.GetFullPath(path);
        if (full.Length >= 2 && full[1] == ':' && full[0] is >= 'a' and <= 'z')
        {
            full = char.ToUpperInvariant(full[0]) + full.Substring(1);
        }

        return full.Replace('\\', '/');
    }

    // ------------------------------------------------------------------ block XML discovery

    /// <summary>Walk the directory recursively for .xml block files, skipping the "PLC tags"
    /// subdirectory. Returns sorted (full path, path relative to <paramref name="basePath"/>).</summary>
    public static IReadOnlyList<(string FullPath, string RelPath)> FindBlockFiles(string basePath)
    {
        var baseFull = Path.GetFullPath(basePath);
        var tagsNormalized = Path.GetFullPath(Path.Combine(baseFull, "PLC tags"))
            .TrimEnd('\\', '/').ToLowerInvariant().Replace('\\', '/');
        var blocks = new List<(string, string)>();

        Walk(baseFull);

        blocks.Sort((a, b) => string.CompareOrdinal(a.Item1, b.Item1));
        return blocks;

        void Walk(string dir)
        {
            IEnumerable<string> files;
            IEnumerable<string> dirs;
            try
            {
                files = Directory.EnumerateFiles(dir);
                dirs = Directory.EnumerateDirectories(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                return; // os.walk(onerror=None) skips unreadable folders
            }

            var dirNormalized = Path.GetFullPath(dir).TrimEnd('\\', '/').ToLowerInvariant().Replace('\\', '/');
            var skip = dirNormalized == tagsNormalized || dirNormalized.StartsWith(tagsNormalized + "/", StringComparison.Ordinal);
            if (!skip)
            {
                foreach (var file in files)
                {
                    if (!file.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    blocks.Add((file, Path.GetRelativePath(baseFull, file)));
                }
            }

            foreach (var sub in dirs)
            {
                Walk(sub);
            }
        }
    }

    /// <summary>Detect the block type from the root's children. Returns (type, block element) or
    /// (null, last child) when the document is not a block (Python: detect_block_type).</summary>
    public static (string? Type, XElement? Elem) DetectBlockType(XElement root)
    {
        XElement? last = null;
        foreach (var child in root.Elements())
        {
            last = child;
            if (BlockTypes.TryGetValue(child.Name.LocalName, out var type))
            {
                return (type, child);
            }
        }

        return (null, last);
    }

    // ------------------------------------------------------------------ interface parsing

    /// <summary>Parse the block interface sections (Python: parse_interface).</summary>
    public static InterfaceRaw ParseInterface(XElement blockElem, string lang = DefaultLanguage)
    {
        var iface = new InterfaceRaw();
        var ifaceElem = blockElem.DescendantsAndSelf().FirstOrDefault(e => e.Name.LocalName == "Interface");
        if (ifaceElem is null)
        {
            return iface;
        }

        var sectionsElem = Child(ifaceElem, "Sections");
        if (sectionsElem is null)
        {
            return iface;
        }

        foreach (var section in sectionsElem.Elements())
        {
            if (section.Name.LocalName != "Section")
            {
                continue;
            }

            var sectionName = Attr(section, "Name");
            if (!SectionMap.TryGetValue(sectionName, out var targetKey))
            {
                // Nested Sections inside unmapped sections (e.g. "Base")
                foreach (var sub in section.Elements())
                {
                    if (sub.Name.LocalName != "Sections")
                    {
                        continue;
                    }

                    foreach (var nestedSec in sub.Elements())
                    {
                        if (nestedSec.Name.LocalName != "Section")
                        {
                            continue;
                        }

                        if (SectionMap.TryGetValue(Attr(nestedSec, "Name"), out var nestedKey))
                        {
                            foreach (var member in nestedSec.Elements())
                            {
                                if (member.Name.LocalName == "Member")
                                {
                                    Add(iface, nestedKey, ParseMember(member, lang));
                                }
                            }
                        }
                    }
                }

                continue;
            }

            foreach (var member in section.Elements())
            {
                if (member.Name.LocalName == "Member")
                {
                    Add(iface, targetKey, ParseMember(member, lang));
                }
            }
        }

        return iface;
    }

    private static void Add(InterfaceRaw iface, string key, InterfaceMember member)
    {
        switch (key)
        {
            case "inputs": iface.Inputs.Add(member); break;
            case "outputs": iface.Outputs.Add(member); break;
            case "inouts": iface.Inouts.Add(member); break;
            case "statics": iface.Statics.Add(member); break;
            case "temps": iface.Temps.Add(member); break;
            case "constants": iface.Constants.Add(member); break;
            case "members": iface.Members.Add(member); break;
            case "returns": iface.Returns.Add(member); break;
        }
    }

    /// <summary>Recursively collect Members from a Sections > Section > [Sections...] hierarchy (Python: _collect_members).</summary>
    private static void CollectMembers(XElement sectionsElem, List<InterfaceMember> result, string lang)
    {
        foreach (var section in sectionsElem.Elements())
        {
            if (section.Name.LocalName != "Section")
            {
                continue;
            }

            foreach (var item in section.Elements())
            {
                switch (item.Name.LocalName)
                {
                    case "Member":
                        result.Add(ParseMember(item, lang));
                        break;
                    case "Sections":
                        CollectMembers(item, result, lang);
                        break;
                }
            }
        }
    }

    /// <summary>Parse a single interface member, including nested struct members (Python: parse_member).</summary>
    public static InterfaceMember ParseMember(XElement memberElem, string lang = DefaultLanguage)
    {
        var result = new InterfaceMember
        {
            Name = Attr(memberElem, "Name"),
            DataType = Attr(memberElem, "Datatype"),
            Remanence = Attr(memberElem, "Remanence"),
            Accessibility = Attr(memberElem, "Accessibility"),
        };

        // Start value
        var startValueText = PyText(Child(memberElem, "StartValue"));
        if (startValueText.Length > 0)
        {
            result.StartValue = startValueText.Trim();
        }

        // Comment: preferred language first, then any language with text
        var commentElem = Child(memberElem, "Comment");
        if (commentElem is not null)
        {
            foreach (var mlt in commentElem.Elements())
            {
                if (mlt.Name.LocalName == "MultiLanguageText" && Attr(mlt, "Lang") == lang && PyText(mlt).Length > 0)
                {
                    result.Comment = PyText(mlt).Trim();
                    break;
                }
            }

            if (result.Comment.Length == 0)
            {
                foreach (var mlt in commentElem.Elements())
                {
                    if (mlt.Name.LocalName == "MultiLanguageText" && PyText(mlt).Length > 0)
                    {
                        result.Comment = PyText(mlt).Trim();
                        break;
                    }
                }
            }
        }

        // Nested members (structs/UDTs)
        foreach (var child in memberElem.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "Member":
                    result.Members.Add(ParseMember(child, lang));
                    break;
                case "Sections":
                    CollectMembers(child, result.Members, lang);
                    break;
            }
        }

        // Subelement start values (every descendant, as Python's member_elem.iter())
        foreach (var sub in memberElem.DescendantsAndSelf())
        {
            if (sub.Name.LocalName != "Subelement")
            {
                continue;
            }

            XElement? startValueElem = null;
            foreach (var subChild in sub.Elements())
            {
                if (subChild.Name.LocalName == "StartValue" && PyText(subChild).Length > 0)
                {
                    startValueElem = subChild;
                    break;
                }
            }

            if (startValueElem is not null)
            {
                result.SubelementValues.Add(new SubelementValue
                {
                    Path = Attr(sub, "Path"),
                    StartValue = PyText(startValueElem).Trim(),
                });
            }
        }

        // Accessibility from BooleanAttribute children of AttributeList
        if (result.Accessibility.Length == 0)
        {
            var attrList = Child(memberElem, "AttributeList");
            if (attrList is not null)
            {
                var boolAttrs = new Dictionary<string, bool>(StringComparer.Ordinal);
                foreach (var attr in attrList.Elements())
                {
                    if (attr.Name.LocalName == "BooleanAttribute" && PyText(attr).Length > 0)
                    {
                        boolAttrs[Attr(attr, "Name")] = PyText(attr).Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
                    }
                }

                var parts = new List<string>();
                if (boolAttrs.GetValueOrDefault("ExternalAccessible"))
                {
                    parts.Add("Read");
                }

                if (boolAttrs.GetValueOrDefault("ExternalWritable"))
                {
                    parts.Add("Write");
                }

                if (boolAttrs.GetValueOrDefault("ExternalVisible"))
                {
                    parts.Add("Visible");
                }

                if (parts.Count > 0)
                {
                    result.Accessibility = string.Join("/", parts);
                }
            }
        }

        return result;
    }

    /// <summary>Count total variables across all interface sections, nested included (Python: count_interface_vars).</summary>
    public static int CountInterfaceVars(InterfaceRaw iface)
    {
        var total = 0;
        foreach (var section in iface.AllSections())
        {
            foreach (var member in section)
            {
                total += 1 + CountNested(member);
            }
        }

        return total;
    }

    private static int CountNested(InterfaceMember member)
    {
        var count = 0;
        foreach (var child in member.Members)
        {
            count += 1 + CountNested(child);
        }

        return count;
    }

    // ------------------------------------------------------------------ SCL reconstruction

    /// <summary>Reconstruct readable SCL from tokenized StructuredText XML (Python: reconstruct_scl).</summary>
    public static string ReconstructScl(XElement stElem)
    {
        var children = stElem.Elements().ToList();
        if (children.Count == 0)
        {
            // Plain text content (V14 format)
            return PyText(stElem).Trim();
        }

        var parts = new List<string>();
        foreach (var child in children)
        {
            AppendSclPart(child, child.Name.LocalName, parts);
        }

        return string.Concat(parts).Trim();
    }

    private static void AppendSclPart(XElement elem, string tag, List<string> parts)
    {
        switch (tag)
        {
            case "Token":
                parts.Add(Attr(elem, "Text"));
                break;
            case "Blank":
                parts.Add(Repeated(Attr(elem, "Num"), ' '));
                break;
            case "Text":
                parts.Add(PyText(elem));
                break;
            case "NewLine":
                parts.Add(Repeated(Attr(elem, "Num"), '\n'));
                break;
            case "LineComment":
            {
                var textElem = Child(elem, "Text");
                if (textElem is not null && PyText(textElem).Length > 0)
                {
                    parts.Add("//" + PyText(textElem));
                }
                else if (PyText(elem).Length > 0)
                {
                    parts.Add("//" + PyText(elem));
                }

                break;
            }

            case "BlockComment":
                parts.Add("(*");
                foreach (var sub in elem.Elements())
                {
                    switch (sub.Name.LocalName)
                    {
                        case "Text":
                            parts.Add(PyText(sub));
                            break;
                        case "NewLine":
                            parts.Add("\n");
                            break;
                    }
                }

                parts.Add("*)");
                break;
            case "Access":
                ReconstructAccess(elem, parts);
                break;
            case "NamePart":
                parts.Add(Attr(elem, "Text"));
                break;
            case "Date":
            case "Time":
                parts.Add(Attr(elem, "Value"));
                break;
        }
    }

    private static void ReconstructAccess(XElement accessElem, List<string> parts)
    {
        var scope = Attr(accessElem, "Scope");

        switch (scope)
        {
            case "Call":
                ReconstructCall(accessElem, parts);
                return;
            case "GlobalVariable":
                ReconstructSymbol(accessElem, parts, globalVar: true);
                return;
            case "LocalVariable":
                parts.Add("#");
                ReconstructSymbol(accessElem, parts, globalVar: false);
                return;
            case "LocalConstant":
                foreach (var child in accessElem.Elements())
                {
                    if (child.Name.LocalName == "Constant")
                    {
                        var cname = Attr(child, "Name");
                        if (cname.Length > 0)
                        {
                            parts.Add("#" + cname);
                            return;
                        }
                    }
                }

                ReconstructSymbol(accessElem, parts, globalVar: false);
                return;
            case "Address":
                foreach (var child in accessElem.Elements())
                {
                    if (child.Name.LocalName == "Address")
                    {
                        parts.Add(FormatAddress(child));
                        return;
                    }
                }

                break;
            case "Label":
                foreach (var child in accessElem.Elements())
                {
                    if (child.Name.LocalName == "Label")
                    {
                        parts.Add(Attr(child, "Name") + ":");
                    }
                }

                return;
            case "LiteralConstant":
            case "TypedConstant":
            {
                var constElem = Child(accessElem, "Constant");
                if (constElem is not null)
                {
                    var valElem = Child(constElem, "ConstantValue");
                    if (valElem is not null && PyText(valElem).Length > 0)
                    {
                        parts.Add(PyText(valElem));
                    }
                    else
                    {
                        var typeElem = Child(constElem, "ConstantType");
                        var val = PyText(constElem);
                        if (typeElem is not null && PyText(typeElem) == "String")
                        {
                            parts.Add("'" + val + "'");
                        }
                        else
                        {
                            parts.Add(val);
                        }
                    }
                }

                return;
            }

            case "Input":
            case "Output":
            case "InOut":
            case "Static":
            case "Temp":
                parts.Add("#");
                ReconstructSymbol(accessElem, parts, globalVar: false);
                return;
        }

        // Fallback: process children normally
        foreach (var child in accessElem.Elements())
        {
            var childTag = child.Name.LocalName;
            if (childTag is not ("Symbol" or "Constant" or "CallInfo" or "Instance" or "Instruction"))
            {
                AppendSclPart(child, childTag, parts);
            }
        }
    }

    private static void ReconstructSymbol(XElement parentElem, List<string> parts, bool globalVar)
    {
        var symbols = new List<string>();
        foreach (var child in parentElem.Elements())
        {
            var tag = child.Name.LocalName;
            switch (tag)
            {
                case "Symbol":
                    CollectSymbolPath(child, symbols, globalVar);
                    break;
                case "Component":
                {
                    var name = Attr(child, "Name");
                    symbols.Add(globalVar && HasQuotes(child) ? "\"" + name + "\"" : name);
                    break;
                }

                case "Token":
                case "Blank":
                case "Text":
                case "NewLine":
                    AppendSclPart(child, tag, parts);
                    break;
            }
        }

        if (symbols.Count > 0)
        {
            parts.Add(string.Join(".", symbols));
        }
    }

    private static void CollectSymbolPath(XElement symbolElem, List<string> parts, bool globalVar)
    {
        var segments = new List<string>();
        foreach (var child in symbolElem.Elements())
        {
            var tag = child.Name.LocalName;
            if (tag == "Component")
            {
                var name = Attr(child, "Name");
                var hasQuotes = false;
                var arrayIndex = "";
                foreach (var attr in child.Elements())
                {
                    var atag = attr.Name.LocalName;
                    if (atag == "BooleanAttribute" && Attr(attr, "Name") == "HasQuotes")
                    {
                        hasQuotes = PyText(attr) == "true";
                    }
                    else if (atag == "Token" && Attr(attr, "Text") == "[")
                    {
                        arrayIndex = CollectArrayIndex(child);
                    }
                }

                if (globalVar && hasQuotes)
                {
                    segments.Add("\"" + name + "\"");
                }
                else
                {
                    var seg = name;
                    if (arrayIndex.Length > 0)
                    {
                        seg += "[" + arrayIndex + "]";
                    }

                    segments.Add(seg);
                }
            }
            else if (tag == "Token")
            {
                var tok = Attr(child, "Text");
                if (tok == "." || tok == "[" || tok == "]")
                {
                    continue;
                }

                segments.Add(tok);
            }
            else if (tag == "Access" && Attr(child, "AccessModifier") == "Array")
            {
                var innerParts = new List<string>();
                foreach (var sub in child.Elements())
                {
                    switch (sub.Name.LocalName)
                    {
                        case "Symbol":
                            CollectSymbolPath(sub, innerParts, false);
                            break;
                        case "Access":
                            ReconstructAccess(sub, innerParts);
                            break;
                    }
                }

                if (segments.Count > 0)
                {
                    segments[^1] += "[" + string.Concat(innerParts) + "]";
                }
            }
        }

        parts.Add(string.Join(".", segments));
    }

    private static string CollectArrayIndex(XElement componentElem)
    {
        var indexParts = new List<string>();
        var inBracket = false;
        foreach (var child in componentElem.Elements())
        {
            var tag = child.Name.LocalName;
            if (tag == "Token")
            {
                var tok = Attr(child, "Text");
                if (tok == "[")
                {
                    inBracket = true;
                    continue;
                }

                if (tok == "]")
                {
                    break;
                }

                if (inBracket)
                {
                    indexParts.Add(tok);
                }
            }
            else if (tag == "Access" && inBracket)
            {
                ReconstructAccess(child, indexParts);
            }
        }

        return string.Concat(indexParts);
    }

    private static void ReconstructCall(XElement callElem, List<string> parts)
    {
        foreach (var child in callElem.Elements())
        {
            var tag = child.Name.LocalName;
            if (tag is "CallInfo" or "Instruction")
            {
                var blockName = Attr(child, "Name");
                if (blockName.Length > 0)
                {
                    parts.Add("\"" + blockName + "\"");
                }

                foreach (var sub in child.Elements())
                {
                    var subTag = sub.Name.LocalName;
                    switch (subTag)
                    {
                        case "Instance":
                        {
                            var instParts = new List<string>();
                            foreach (var instChild in sub.Elements())
                            {
                                if (instChild.Name.LocalName == "Component")
                                {
                                    instParts.Add(Attr(instChild, "Name"));
                                }
                            }

                            if (instParts.Count > 0)
                            {
                                var instName = string.Join(".", instParts);
                                if (Attr(sub, "Scope") == "LocalVariable")
                                {
                                    instName = "#" + instName;
                                }

                                parts.Add(", " + instName);
                            }

                            break;
                        }

                        case "Token":
                            parts.Add(Attr(sub, "Text"));
                            break;
                        case "Parameter":
                        {
                            parts.Add(Attr(sub, "Name"));
                            var hasChildren = false;
                            foreach (var paramChild in sub.Elements())
                            {
                                hasChildren = true;
                                AppendParameterChild(paramChild, parts);
                            }

                            if (!hasChildren)
                            {
                                parts.Add(" := ");
                            }

                            AppendSectionTypeAnnotation(sub, parts);
                            break;
                        }

                        case "NamelessParameter":
                            foreach (var paramChild in sub.Elements())
                            {
                                AppendParameterChild(paramChild, parts);
                            }

                            break;
                        case "NewLine":
                            parts.Add(Repeated(Attr(sub, "Num"), '\n'));
                            break;
                        case "Blank":
                            parts.Add(Repeated(Attr(sub, "Num"), ' '));
                            break;
                    }
                }
            }
            else if (tag == "Token")
            {
                parts.Add(Attr(child, "Text"));
            }
        }
    }

    private static void AppendParameterChild(XElement paramChild, List<string> parts)
    {
        switch (paramChild.Name.LocalName)
        {
            case "Access":
                ReconstructAccess(paramChild, parts);
                break;
            case "Token":
                parts.Add(Attr(paramChild, "Text"));
                break;
            case "Blank":
                parts.Add(Repeated(Attr(paramChild, "Num"), ' '));
                break;
            case "NewLine":
                parts.Add(Repeated(Attr(paramChild, "Num"), '\n'));
                break;
            case "LineComment":
                foreach (var lc in paramChild.Elements())
                {
                    if (lc.Name.LocalName == "Text" && PyText(lc).Length > 0)
                    {
                        parts.Add(" // " + PyText(lc));
                    }
                }

                break;
        }
    }

    /// <summary>"  [Section]" / "  [Section/Type]" annotation on call parameters (Python, both reconstructors).</summary>
    private static void AppendSectionTypeAnnotation(XElement param, List<string> parts)
    {
        var psection = Attr(param, "Section");
        var ptype = Attr(param, "Type");
        if (psection.Length == 0 && ptype.Length == 0)
        {
            return;
        }

        var label = psection;
        if (ptype.Length > 0)
        {
            label = label.Length > 0 ? label + "/" + ptype : ptype;
        }

        parts.Add("  [" + label + "]");
    }

    // ------------------------------------------------------------------ STL reconstruction

    /// <summary>Reconstruct readable STL from tokenized StatementList XML (Python: reconstruct_stl).</summary>
    public static string ReconstructStl(XElement stlElem)
    {
        var parts = new List<string>();
        foreach (var stmt in stlElem.Elements())
        {
            if (stmt.Name.LocalName != "StlStatement")
            {
                continue;
            }

            // STL token
            var tokenElem = Child(stmt, "StlToken");
            if (tokenElem is not null)
            {
                var tokenText = Attr(tokenElem, "Text");
                if (tokenText == "EMPTY_LINE")
                {
                    parts.Add("\n");
                    continue;
                }

                if (tokenText == "COMMENT")
                {
                    foreach (var child in stmt.Elements())
                    {
                        if (child.Name.LocalName != "LineComment")
                        {
                            continue;
                        }

                        foreach (var txt in child.Elements())
                        {
                            if (txt.Name.LocalName == "Text" && PyText(txt).Length > 0)
                            {
                                parts.Add("      //" + PyText(txt) + "\n");
                            }
                        }

                        break;
                    }

                    continue;
                }

                tokenText = StlTokenMap.TryGetValue(tokenText, out var mapped) ? mapped : tokenText;
                if (tokenText == ")")
                {
                    parts.Add("      )\n");
                    continue;
                }

                parts.Add("      " + tokenText + "     ");
            }

            // Operand (Access elements)
            foreach (var child in stmt.Elements())
            {
                var childTag = child.Name.LocalName;
                if (childTag == "StlToken")
                {
                    continue;
                }

                if (childTag == "Access")
                {
                    AppendStlAccess(child, parts);
                }
                else if (childTag == "Comment")
                {
                    foreach (var txt in child.Elements())
                    {
                        if (txt.Name.LocalName == "Text" && PyText(txt).Length > 0)
                        {
                            parts.Add("  //" + PyText(txt));
                        }
                    }
                }
                else if (childTag == "LineComment")
                {
                    foreach (var txt in child.Elements())
                    {
                        if (txt.Name.LocalName == "Text" && PyText(txt).Length > 0)
                        {
                            parts.Add("  //" + PyText(txt).Trim());
                        }
                    }
                }
            }

            parts.Add("\n");
        }

        return string.Concat(parts).TrimEnd();
    }

    private static void AppendStlAccess(XElement child, List<string> parts)
    {
        var scope = Attr(child, "Scope");
        var accessComment = "";
        switch (scope)
        {
            case "GlobalVariable":
            case "LocalVariable":
            {
                var symParts = scope == "LocalVariable" ? new List<string> { "#" } : new List<string>();
                foreach (var sym in child.Elements())
                {
                    if (sym.Name.LocalName == "Symbol")
                    {
                        CollectStlSymbol(sym, symParts, scope != "LocalVariable");
                    }
                    else if (sym.Name.LocalName == "LineComment")
                    {
                        accessComment = FirstText(sym).Trim();
                    }
                }

                parts.Add(string.Concat(symParts));
                break;
            }

            case "LiteralConstant":
            case "TypedConstant":
                foreach (var constElem in child.Elements())
                {
                    if (constElem.Name.LocalName == "Constant")
                    {
                        var val = Child(constElem, "ConstantValue");
                        if (val is not null && PyText(val).Length > 0)
                        {
                            parts.Add(PyText(val));
                        }
                    }
                    else if (constElem.Name.LocalName == "LineComment")
                    {
                        accessComment = FirstText(constElem).Trim();
                    }
                }

                break;

            case "Call":
                foreach (var sub in child.Elements())
                {
                    var subTag = sub.Name.LocalName;
                    if (subTag == "CallInfo")
                    {
                        var callName = Attr(sub, "Name");
                        if (callName.Length > 0)
                        {
                            parts.Add("\"" + callName + "\"");
                        }

                        // Instance DB (for FB calls)
                        foreach (var inst in sub.Elements())
                        {
                            if (inst.Name.LocalName != "Instance" || Attr(inst, "Scope") != "GlobalVariable")
                            {
                                continue;
                            }

                            var instName = "";
                            foreach (var ic in inst.Elements())
                            {
                                if (ic.Name.LocalName == "Component")
                                {
                                    instName = Attr(ic, "Name");
                                }
                                else if (ic.Name.LocalName == "Symbol")
                                {
                                    var isegs = new List<string>();
                                    CollectStlSymbol(ic, isegs);
                                    instName = string.Concat(isegs);
                                }
                            }

                            if (instName.Length > 0)
                            {
                                parts.Add(", \"" + instName + "\"");
                            }
                        }

                        foreach (var param in sub.Elements())
                        {
                            if (param.Name.LocalName == "Parameter")
                            {
                                AppendStlCallParameter(param, parts);
                            }
                        }
                    }
                    else if (subTag == "Instruction")
                    {
                        var instrName = Attr(sub, "Name");
                        if (instrName.Length > 0)
                        {
                            parts.Add(instrName);
                        }

                        // Instance (local variable like #S_1)
                        foreach (var inst in sub.Elements())
                        {
                            if (inst.Name.LocalName != "Instance")
                            {
                                continue;
                            }

                            var instScope = Attr(inst, "Scope");
                            var instName = "";
                            foreach (var ic in inst.Elements())
                            {
                                if (ic.Name.LocalName == "Component")
                                {
                                    instName = Attr(ic, "Name");
                                }
                            }

                            if (instName.Length > 0)
                            {
                                parts.Add(instScope == "LocalVariable" ? ", #" + instName : ", \"" + instName + "\"");
                            }
                        }

                        foreach (var param in sub.Elements())
                        {
                            if (param.Name.LocalName == "Parameter")
                            {
                                AppendStlCallParameter(param, parts);
                            }
                        }
                    }
                }

                break;
        }

        if (accessComment.Length > 0)
        {
            parts.Add("  //" + accessComment);
        }
    }

    private static string FirstText(XElement elem)
    {
        foreach (var txt in elem.Elements())
        {
            if (txt.Name.LocalName == "Text" && PyText(txt).Length > 0)
            {
                return PyText(txt);
            }
        }

        return "";
    }

    private static void AppendStlCallParameter(XElement param, List<string> parts)
    {
        parts.Add("\n        " + Attr(param, "Name") + " := ");
        foreach (var pc in param.Elements())
        {
            var pcTag = pc.Name.LocalName;
            if (pcTag == "Access")
            {
                var pcScope = Attr(pc, "Scope");
                if (pcScope == "GlobalVariable")
                {
                    var sp = new List<string>();
                    foreach (var sym in pc.Elements())
                    {
                        if (sym.Name.LocalName == "Symbol")
                        {
                            CollectStlSymbol(sym, sp);
                        }
                    }

                    parts.Add(string.Concat(sp));
                }
                else if (pcScope == "LocalVariable")
                {
                    var sp = new List<string> { "#" };
                    foreach (var sym in pc.Elements())
                    {
                        if (sym.Name.LocalName == "Symbol")
                        {
                            CollectStlSymbol(sym, sp, false);
                        }
                    }

                    parts.Add(string.Concat(sp));
                }
                else if (pcScope is "LiteralConstant" or "TypedConstant")
                {
                    foreach (var constElem in pc.Elements())
                    {
                        if (constElem.Name.LocalName == "Constant")
                        {
                            var val = Child(constElem, "ConstantValue");
                            if (val is not null && PyText(val).Length > 0)
                            {
                                parts.Add(PyText(val));
                            }
                        }
                    }
                }
                else if (pcScope == "Address")
                {
                    foreach (var addr in pc.Elements())
                    {
                        if (addr.Name.LocalName == "Address")
                        {
                            parts.Add(FormatAddress(addr));
                        }
                    }
                }
            }
            else if (pcTag == "LineComment")
            {
                foreach (var txt in pc.Elements())
                {
                    if (txt.Name.LocalName == "Text" && PyText(txt).Length > 0)
                    {
                        parts.Add(" // " + PyText(txt));
                    }
                }
            }
        }

        AppendSectionTypeAnnotation(param, parts);
    }

    /// <summary>Collect the dot-joined symbol path of an STL operand. The first component of a global
    /// symbol (the tag, DB or instance name) is always quoted, as TIA Portal shows it; later components
    /// only with HasQuotes. A local variable's first component follows HasQuotes like the later ones
    /// (Python quoted every first component, so a local `Start` read `#"Start"`).</summary>
    private static void CollectStlSymbol(XElement symbolElem, List<string> parts, bool quoteFirst = true)
    {
        var segments = new List<string>();
        foreach (var child in symbolElem.Elements())
        {
            var tag = child.Name.LocalName;
            if (tag == "Component")
            {
                var name = Attr(child, "Name");
                var isArray = Attr(child, "AccessModifier") == "Array";
                var quoted = segments.Count == 0 ? quoteFirst || HasQuotes(child) : HasQuotes(child);
                var seg = quoted ? "\"" + name + "\"" : name;
                if (isArray)
                {
                    seg += "[" + ExtractArrayIndex(child) + "]";
                }

                segments.Add(seg);
            }
            else if (tag == "Access" && Attr(child, "AccessModifier") == "Array")
            {
                var idx = ExtractAccessValue(child);
                if (segments.Count > 0)
                {
                    segments[^1] += "[" + idx + "]";
                }
            }
        }

        parts.Add(string.Join(".", segments));
    }

    private static string ExtractArrayIndex(XElement elem)
    {
        foreach (var sub in elem.Elements())
        {
            if (sub.Name.LocalName == "Access")
            {
                return ExtractAccessValue(sub);
            }
        }

        return "";
    }

    private static string ExtractAccessValue(XElement accessElem)
    {
        var scope = Attr(accessElem, "Scope");
        var inner = new List<string>();
        switch (scope)
        {
            case "LiteralConstant":
            case "TypedConstant":
                foreach (var constElem in accessElem.Elements())
                {
                    if (constElem.Name.LocalName == "Constant")
                    {
                        var val = Child(constElem, "ConstantValue");
                        if (val is not null && PyText(val).Length > 0)
                        {
                            return PyText(val);
                        }
                    }
                }

                break;
            case "GlobalVariable":
                foreach (var sym in accessElem.Elements())
                {
                    if (sym.Name.LocalName == "Symbol")
                    {
                        CollectStlSymbol(sym, inner);
                    }
                }

                return string.Concat(inner);
            case "LocalVariable":
                inner.Add("#");
                foreach (var sym in accessElem.Elements())
                {
                    if (sym.Name.LocalName == "Symbol")
                    {
                        CollectStlSymbol(sym, inner, false);
                    }
                }

                return string.Concat(inner);
        }

        return "";
    }

    /// <summary>Format an &lt;Address Area="DB" Type="DWord" BlockNumber="1002" BitOffset="64" /&gt; element (Python: _format_address).</summary>
    public static string FormatAddress(XElement addrElem)
    {
        var area = Attr(addrElem, "Area");
        var dtype = Attr(addrElem, "Type");
        var blk = Attr(addrElem, "BlockNumber");
        var offsetStr = addrElem.Attribute("BitOffset")?.Value ?? "0";
        var offset = int.TryParse(offsetStr?.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
        if (area == "DB" && blk.Length > 0)
        {
            var byteOff = offset / 8;
            var tp = IecTypeMap.TryGetValue(dtype, out var t) ? t : "B";
            return dtype == "Bool"
                ? $"%DB{blk}.DB{tp}{byteOff}.{offset % 8}"
                : $"%DB{blk}.DB{tp}{byteOff}";
        }

        if (area is "I" or "Q" or "M")
        {
            var byteOff = offset / 8;
            var tp = IecTypeMapFlat.TryGetValue(dtype, out var t) ? t : "";
            return dtype == "Bool"
                ? $"%{area}{byteOff}.{offset % 8}"
                : $"%{area}{tp}{byteOff}";
        }

        return $"[{area}:{dtype}@{offset}]";
    }

    // ------------------------------------------------------------------ code extraction from CompileUnit

    private static string ExtractNetworkText(XElement cuElem, string compositionName)
    {
        foreach (var child in cuElem.Elements())
        {
            if (child.Name.LocalName != "ObjectList")
            {
                continue;
            }

            foreach (var obj in child.Elements())
            {
                if (obj.Name.LocalName != "MultilingualText" || Attr(obj, "CompositionName") != compositionName)
                {
                    continue;
                }

                foreach (var item in obj.Elements())
                {
                    if (item.Name.LocalName != "ObjectList")
                    {
                        continue;
                    }

                    foreach (var mti in item.Elements())
                    {
                        if (mti.Name.LocalName != "MultilingualTextItem")
                        {
                            continue;
                        }

                        foreach (var al in mti.Elements())
                        {
                            if (al.Name.LocalName != "AttributeList")
                            {
                                continue;
                            }

                            string? text = null;
                            foreach (var attr in al.Elements())
                            {
                                if (attr.Name.LocalName == "Text" && PyText(attr).Length > 0)
                                {
                                    text = PyText(attr);
                                }
                            }

                            if (text is not null)
                            {
                                return text;
                            }
                        }
                    }
                }
            }
        }

        return "";
    }

    /// <summary>Extract all code networks from the block's CompileUnits (Python: extract_code_from_block).</summary>
    public static List<Network> ExtractCodeFromBlock(XElement blockElem)
    {
        var networks = new List<Network>();
        foreach (var cu in blockElem.DescendantsAndSelf())
        {
            if (cu.Name.LocalName is not ("CompileUnit" or "SW.Blocks.CompileUnit"))
            {
                continue;
            }

            var title = ExtractNetworkText(cu, "Title");
            var netComment = ExtractNetworkText(cu, "Comment");

            XElement? nsElem = null;
            foreach (var child in cu.Elements())
            {
                if (child.Name.LocalName != "AttributeList")
                {
                    continue;
                }

                foreach (var attr in child.Elements())
                {
                    if (attr.Name.LocalName == "NetworkSource")
                    {
                        nsElem = attr;
                    }
                }
            }

            if (nsElem is null)
            {
                continue;
            }

            foreach (var langElem in nsElem.Elements())
            {
                string? code = null;
                string? language = null;
                switch (langElem.Name.LocalName)
                {
                    case "StructuredText":
                        code = ReconstructScl(langElem);
                        language = "SCL";
                        break;
                    case "StatementList":
                        code = ReconstructStl(langElem);
                        language = "STL";
                        break;
                }

                if (code is not null && code.Length > 0)
                {
                    networks.Add(new Network { Language = language!, Code = code, Title = title, Comment = netComment });
                }
            }
        }

        return networks;
    }

    // ------------------------------------------------------------------ tag and call references

    /// <summary>Every GlobalVariable reference and every called block (prefixed "CALL:") found in the
    /// block's XML (Python: extract_global_vars_from_xml).</summary>
    public static HashSet<string> ExtractGlobalVarsFromXml(XElement blockElem)
    {
        var refs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var access in blockElem.DescendantsAndSelf())
        {
            if (access.Name.LocalName != "Access")
            {
                continue;
            }

            var scope = Attr(access, "Scope");
            if (scope == "GlobalVariable")
            {
                var pathParts = new List<string>();
                foreach (var child in access.Elements())
                {
                    if (child.Name.LocalName == "Symbol")
                    {
                        CollectVarPath(child, pathParts);
                    }
                }

                if (pathParts.Count > 0)
                {
                    refs.Add(string.Join(".", pathParts));
                }
            }
            else if (scope == "Call")
            {
                foreach (var child in access.Elements())
                {
                    if (child.Name.LocalName != "CallInfo")
                    {
                        continue;
                    }

                    // STL format: <CallInfo Name="FC_LIJN" BlockType="FC" />
                    var callName = Attr(child, "Name");
                    if (callName.Length > 0)
                    {
                        refs.Add("CALL:" + callName);
                    }

                    // SCL format: <Instance Scope="GlobalVariable"><Symbol>...
                    foreach (var sub in child.Elements())
                    {
                        if (sub.Name.LocalName != "Instance")
                        {
                            continue;
                        }

                        foreach (var inst in sub.Elements())
                        {
                            if (inst.Name.LocalName != "Symbol")
                            {
                                continue;
                            }

                            var nameParts = new List<string>();
                            CollectVarPath(inst, nameParts);
                            if (nameParts.Count > 0)
                            {
                                refs.Add("CALL:" + string.Join(".", nameParts));
                            }
                        }
                    }
                }
            }
        }

        return refs;
    }

    private static void CollectVarPath(XElement symbolElem, List<string> parts)
    {
        var segments = new List<string>();
        foreach (var child in symbolElem.Elements())
        {
            if (child.Name.LocalName == "Component")
            {
                segments.Add(Attr(child, "Name"));
            }
        }

        if (segments.Count > 0)
        {
            parts.Add(string.Join(".", segments));
        }
    }

    /// <summary>Split global refs into sorted, deduplicated tag references and block calls (Python: classify_references).</summary>
    public static (List<string> TagReferences, List<string> Calls) ClassifyReferences(IEnumerable<string> globalRefs)
    {
        var tagRefs = new SortedSet<string>(StringComparer.Ordinal);
        var calls = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var reference in globalRefs)
        {
            if (reference.StartsWith("CALL:", StringComparison.Ordinal))
            {
                calls.Add(reference.Substring(5));
            }
            else
            {
                tagRefs.Add(reference);
            }
        }

        return (tagRefs.ToList(), calls.ToList());
    }

    // ------------------------------------------------------------------ PLC tag tables

    /// <summary>Parse all PLC tag table XML files in a directory (non-recursive; later tables win on
    /// duplicate tag names) (Python: parse_tag_tables).</summary>
    public static (Dictionary<string, PlcTagInfo> Tags, List<string> TableNames) ParseTagTables(string tagsDir, string lang = DefaultLanguage)
    {
        var allTags = new Dictionary<string, PlcTagInfo>(StringComparer.Ordinal);
        var tagTables = new List<string>();
        if (!Directory.Exists(tagsDir))
        {
            return (allTags, tagTables);
        }

        var files = new List<string>();
        try
        {
            files.AddRange(Directory.EnumerateFiles(tagsDir).Where(f => f.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (allTags, tagTables);
        }

        // Path objects sort case-insensitively on Windows (Python: sorted(tags_path.iterdir()))
        files.Sort(StringComparer.OrdinalIgnoreCase);

        foreach (var filepath in files)
        {
            XElement? root;
            try
            {
                using var stream = File.OpenRead(filepath);
                using var reader = XmlReader.Create(stream, ReaderSettings);
                root = XDocument.Load(reader).Root;
            }
            catch (XmlException)
            {
                continue;
            }

            if (root is null)
            {
                continue;
            }

            var tableName = "";
            foreach (var child in root.Elements())
            {
                if (child.Name.LocalName != "SW.Tags.PlcTagTable")
                {
                    continue;
                }

                foreach (var attrList in child.Elements())
                {
                    if (attrList.Name.LocalName == "AttributeList")
                    {
                        var nameElem = Child(attrList, "Name");
                        if (nameElem is not null && PyText(nameElem).Length > 0)
                        {
                            tableName = PyText(nameElem).Trim();
                        }
                    }
                }

                break;
            }

            if (tableName.Length == 0)
            {
                tableName = Path.GetFileNameWithoutExtension(filepath);
            }

            tagTables.Add(tableName);

            foreach (var tagElem in root.DescendantsAndSelf())
            {
                if (tagElem.Name.LocalName != "SW.Tags.PlcTag")
                {
                    continue;
                }

                var attrs = Child(tagElem, "AttributeList");
                if (attrs is null)
                {
                    continue;
                }

                var name = "";
                var dataType = "";
                var address = "";
                var comment = "";
                foreach (var field in attrs.Elements())
                {
                    switch (field.Name.LocalName)
                    {
                        case "Name":
                            name = PyText(field).Trim();
                            break;
                        case "DataTypeName":
                            dataType = PyText(field).Trim();
                            break;
                        case "LogicalAddress":
                            address = PyText(field).Trim();
                            break;
                    }
                }

                // Comment
                foreach (var child in tagElem.Elements())
                {
                    if (child.Name.LocalName != "ObjectList")
                    {
                        continue;
                    }

                    foreach (var obj in child.Elements())
                    {
                        if (obj.Name.LocalName != "MultilingualText")
                        {
                            continue;
                        }

                        foreach (var sub in obj.Elements())
                        {
                            if (sub.Name.LocalName == "ObjectList")
                            {
                                foreach (var item in sub.Elements())
                                {
                                    if (item.Name.LocalName != "MultilingualTextItem")
                                    {
                                        continue;
                                    }

                                    var culture = "";
                                    var text = "";
                                    foreach (var ia in item.Elements())
                                    {
                                        if (ia.Name.LocalName == "AttributeList")
                                        {
                                            // TIA writes <Culture> and <Text> inside the AttributeList. (The Python
                                            // module only looked for a direct <Text> child and therefore never
                                            // read a tag comment; both shapes are accepted here.)
                                            foreach (var iaField in ia.Elements())
                                            {
                                                if (iaField.Name.LocalName == "Culture")
                                                {
                                                    culture = PyText(iaField).Trim();
                                                }
                                                else if (iaField.Name.LocalName == "Text" && text.Length == 0)
                                                {
                                                    text = PyText(iaField).Trim();
                                                }
                                            }
                                        }
                                        else if (ia.Name.LocalName == "Text")
                                        {
                                            text = PyText(ia).Trim();
                                        }
                                    }

                                    if (culture == lang && text.Length > 0)
                                    {
                                        comment = text;
                                        break;
                                    }
                                }
                            }
                        }

                        break;
                    }

                    break;
                }

                if (name.Length > 0)
                {
                    allTags[name] = new PlcTagInfo
                    {
                        Name = name,
                        Table = tableName,
                        DataType = dataType,
                        Address = address,
                        Comment = comment,
                    };
                }
            }
        }

        return (allTags, tagTables);
    }

    // ------------------------------------------------------------------ single block file

    /// <summary>Parse one exported block XML file (Python: parse_block_file).</summary>
    public static BlockFileResult ParseBlockFile(string filepath, string relPath, string lang = DefaultLanguage)
    {
        try
        {
            using var stream = File.OpenRead(filepath);
            using var reader = XmlReader.Create(stream, ReaderSettings);
            var root = XDocument.Load(reader).Root;
            if (root is null)
            {
                return new BlockFileResult(null, "XML parse error: empty document", relPath);
            }

            return ParseBlockDocument(root, relPath, lang);
        }
        catch (XmlException ex)
        {
            return new BlockFileResult(null, "XML parse error: " + ex.Message, relPath);
        }
    }

    /// <summary>Parsed roots of a (possibly multi-document) export string: "--- FILE: x ---"
    /// separators removed, one root per &lt;?xml ?&gt; declaration. Unparseable chunks are skipped.</summary>
    public static IReadOnlyList<XElement> ParseDocuments(string xml)
    {
        var roots = new List<XElement>();
        if (string.IsNullOrWhiteSpace(xml))
        {
            return roots;
        }

        var text = xml.TrimStart('﻿', ' ', '\t', '\r', '\n');
        text = FileSeparator().Replace(text, string.Empty);
        foreach (var part in XmlDeclaration().Split(text))
        {
            var trimmed = part.TrimStart();
            if (trimmed.Length == 0)
            {
                continue;
            }

            try
            {
                var root = XDocument.Parse(trimmed, LoadOptions.None).Root;
                if (root is not null)
                {
                    roots.Add(root);
                }
            }
            catch (XmlException)
            {
                // skip an unparseable chunk
            }
        }

        return roots;
    }

    [GeneratedRegex(@"(?m)^---\s*FILE:.*?---\s*$", RegexOptions.Compiled)]
    private static partial Regex FileSeparator();

    [GeneratedRegex(@"<\?xml[^>]*\?>", RegexOptions.Compiled | RegexOptions.Singleline)]
    private static partial Regex XmlDeclaration();

    /// <summary>Parse one block document (the root of an exported block file, or one document of a
    /// live export). Returns <see cref="BlockFileResult.NotABlock"/> when the root has no block child.</summary>
    public static BlockFileResult ParseBlockDocument(XElement root, string relPath, string lang = DefaultLanguage)
    {
        var (blockType, blockElem) = DetectBlockType(root);
        if (blockType is null || blockElem is null)
        {
            return BlockFileResult.NotABlock;
        }

        var blockName = "";
        var blockNumber = "";
        var progLanguage = "";
        var headerAuthor = "";
        var headerFamily = "";
        var headerName = "";
        var headerVersion = "";
        var instanceOfName = "";
        var instanceOfType = "";

        foreach (var child in blockElem.Elements())
        {
            if (child.Name.LocalName != "AttributeList")
            {
                continue;
            }

            foreach (var attr in child.Elements())
            {
                var value = PyText(attr).Trim();
                switch (attr.Name.LocalName)
                {
                    case "Name": blockName = value; break;
                    case "Number": blockNumber = value; break;
                    case "ProgrammingLanguage": progLanguage = value; break;
                    case "HeaderAuthor": headerAuthor = value; break;
                    case "HeaderFamily": headerFamily = value; break;
                    case "HeaderName": headerName = value; break;
                    case "HeaderVersion": headerVersion = value; break;
                    case "InstanceOfName": instanceOfName = value; break;
                    case "InstanceOfType": instanceOfType = value; break;
                }
            }
        }

        // Comment, Title (preferred language only, like the Python module)
        var blockTitle = "";
        var comment = "";
        foreach (var child in blockElem.Elements())
        {
            if (child.Name.LocalName != "ObjectList")
            {
                continue;
            }

            foreach (var obj in child.Elements())
            {
                if (obj.Name.LocalName != "MultilingualText")
                {
                    continue;
                }

                var compName = Attr(obj, "CompositionName");
                foreach (var sub in obj.Elements())
                {
                    if (sub.Name.LocalName != "ObjectList")
                    {
                        continue;
                    }

                    foreach (var item in sub.Elements())
                    {
                        if (item.Name.LocalName != "MultilingualTextItem")
                        {
                            continue;
                        }

                        var culture = "";
                        var text = "";
                        foreach (var field in item.Elements())
                        {
                            if (field.Name.LocalName == "AttributeList")
                            {
                                foreach (var af in field.Elements())
                                {
                                    switch (af.Name.LocalName)
                                    {
                                        case "Culture":
                                            culture = PyText(af).Trim();
                                            break;
                                        case "Text":
                                            text = PyText(af).Trim();
                                            break;
                                    }
                                }
                            }
                            else if (field.Name.LocalName == "Text")
                            {
                                text = PyText(field).Trim();
                            }
                        }

                        if (culture == lang && text.Length > 0)
                        {
                            if (compName == "Title")
                            {
                                blockTitle = text;
                            }
                            else
                            {
                                comment = text;
                            }
                        }
                    }
                }
            }
        }

        // Fallbacks
        var relPosix = relPath.Replace('\\', '/');
        if (blockName.Length == 0)
        {
            blockName = Path.GetFileNameWithoutExtension(relPosix);
        }

        if (progLanguage.Length == 0 && blockType is "STRUCT" or "UDT")
        {
            progLanguage = blockType;
        }

        var folder = Path.GetDirectoryName(relPosix)?.Replace('\\', '/') ?? "";
        if (folder == ".")
        {
            folder = "";
        }

        var interfaceRaw = ParseInterface(blockElem, lang);

        var networks = ExtractCodeFromBlock(blockElem);
        var fullCode = JoinNetworks(networks);

        var (tagRefs, calls) = ClassifyReferences(ExtractGlobalVarsFromXml(blockElem));

        return new BlockFileResult(new BlockResult
        {
            BlockName = blockName,
            BlockNumber = BlockResult.NormalizeBlockNumber(blockNumber),
            BlockType = blockType,
            ProgrammingLanguage = progLanguage,
            HeaderAuthor = headerAuthor,
            HeaderFamily = headerFamily,
            HeaderName = headerName,
            HeaderVersion = headerVersion,
            InstanceOfName = instanceOfName,
            InstanceOfType = instanceOfType,
            Comment = comment,
            BlockTitle = blockTitle,
            Folder = folder,
            SourceFile = relPosix,
            Interface = interfaceRaw.ToBlockInterface(),
            InterfaceCount = CountInterfaceVars(interfaceRaw),
            Networks = networks,
            Code = fullCode,
            TagReferences = tagRefs,
            Calls = calls,
        }, null, null);
    }

    /// <summary>Full block code: per network "// Network {i}[: title]", optional "// Comment: ...", then
    /// the network's code, all joined by newlines (Python: the code_parts loop of parse_block_file).</summary>
    public static string JoinNetworks(IReadOnlyList<Network> networks)
    {
        var codeParts = new List<string>();
        for (var i = 0; i < networks.Count; i++)
        {
            var header = "Network " + (i + 1);
            if (networks[i].Title.Length > 0)
            {
                header += ": " + networks[i].Title;
            }

            codeParts.Add("// " + header);
            if (networks[i].Comment.Length > 0)
            {
                codeParts.Add("// Comment: " + networks[i].Comment);
            }

            codeParts.Add(networks[i].Code);
        }

        return string.Join("\n", codeParts);
    }

    // ------------------------------------------------------------------ analysis: tag xref and call tree

    /// <summary>Build the final extraction from parsed blocks: tag xref, call tree, summary (the
    /// second half of Python's parse_plc_directory).</summary>
    public static PlcExtraction BuildExtraction(
        string sourcePath,
        IReadOnlyList<BlockResult> blocks,
        IReadOnlyDictionary<string, PlcTagInfo> plcTags,
        IReadOnlyList<ExtractionError>? errors = null)
    {
        // --- Build indexes ---
        var tagXrefRaw = new Dictionary<string, List<(string Block, string BlockType)>>(StringComparer.Ordinal);
        foreach (var block in blocks)
        {
            foreach (var tag in block.TagReferences)
            {
                if (!tagXrefRaw.TryGetValue(tag, out var usage))
                {
                    usage = new List<(string, string)>();
                    tagXrefRaw[tag] = usage;
                }

                usage.Add((block.BlockName, block.BlockType));
            }
        }

        var callTree = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var reverse = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var block in blocks)
        {
            callTree[block.BlockName] = block.Calls;
            foreach (var called in block.Calls)
            {
                if (!reverse.TryGetValue(called, out var callers))
                {
                    callers = new List<string>();
                    reverse[called] = callers;
                }

                callers.Add(block.BlockName);
            }
        }

        var calledBy = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var pair in reverse)
        {
            calledBy[pair.Key] = pair.Value.Distinct(StringComparer.Ordinal).OrderBy(c => c, StringComparer.Ordinal).ToList();
        }

        // --- Resolve tag references against tag tables ---
        var tagXref = new Dictionary<string, TagUsage>(StringComparer.Ordinal);
        foreach (var tagRef in tagXrefRaw.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var usage = tagXrefRaw[tagRef];
            var dot = tagRef.IndexOf('.');
            var baseName = dot >= 0 ? tagRef.Substring(0, dot) : tagRef;
            PlcTagInfo? tagDetail = null;
            if (!plcTags.TryGetValue(tagRef, out tagDetail) && !plcTags.TryGetValue(baseName, out tagDetail))
            {
                tagDetail = null;
            }

            tagXref[tagRef] = new TagUsage
            {
                PlcTagAddress = tagDetail is not null ? tagDetail.Address : "(not in tag table)",
                DataType = tagDetail is not null ? tagDetail.DataType : "?",
                UsedIn = usage.Select(u => u.Block).ToList(),
            };
        }

        // --- Summary ---
        var typeCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var langCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var totalIface = 0;
        var totalCalls = 0;
        var totalTagRefs = 0;
        foreach (var b in blocks)
        {
            typeCounts[b.BlockType] = typeCounts.GetValueOrDefault(b.BlockType) + 1;
            langCounts[b.ProgrammingLanguage] = langCounts.GetValueOrDefault(b.ProgrammingLanguage) + 1;
            totalIface += b.InterfaceCount;
            totalCalls += b.Calls.Count;
            totalTagRefs += b.TagReferences.Count;
        }

        var summary = new PlcSummary
        {
            TotalBlocks = blocks.Count,
            FbCount = typeCounts.GetValueOrDefault("FB"),
            FcCount = typeCounts.GetValueOrDefault("FC"),
            ObCount = typeCounts.GetValueOrDefault("OB"),
            DbCount = typeCounts.GetValueOrDefault("DB"),
            IdbCount = typeCounts.GetValueOrDefault("IDB"),
            SclCount = langCounts.GetValueOrDefault("SCL"),
            StlCount = langCounts.GetValueOrDefault("STL"),
            TotalInterfaces = totalIface,
            TotalCalls = totalCalls,
            TotalTagRefs = totalTagRefs,
            UniqueTagRefs = tagXrefRaw.Count,
            PlcTagsLoaded = plcTags.Count,
        };

        return new PlcExtraction
        {
            SourcePath = sourcePath,
            Summary = summary,
            Blocks = blocks.ToList(),
            CallTree = callTree,
            CalledBy = calledBy,
            TagXref = tagXref,
            PlcTags = plcTags.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal),
            Errors = errors?.ToList() ?? new List<ExtractionError>(),
        };
    }

    // ------------------------------------------------------------------ main entry point (folder of exported XML)

    /// <summary>Parse all PLC blocks and tag tables under <paramref name="blocksPath"/> (Python: parse_plc_directory).</summary>
    /// <param name="blocksPath">Path to the "DATA_Program blocks" directory with exported Openness XML files.</param>
    /// <param name="tagsDir">Optional PLC tags directory; defaults to &lt;blocksPath&gt;/PLC tags.</param>
    /// <param name="lang">Preferred culture for multi-language texts (default en-US).</param>
    public static PlcExtraction ParsePlcDirectory(string blocksPath, string? tagsDir = null, string lang = DefaultLanguage)
    {
        var resolved = ResolvePosix(blocksPath);
        if (!Directory.Exists(resolved) && !File.Exists(resolved))
        {
            return new PlcExtraction
            {
                SourcePath = resolved,
                Errors = { new ExtractionError("Path does not exist: " + resolved, "") },
            };
        }

        var resolvedTagsDir = tagsDir is not null && tagsDir.Length > 0 ? tagsDir : Path.Combine(blocksPath, "PLC tags");

        // --- Discover block files ---
        var blockFiles = FindBlockFiles(blocksPath);

        // --- Parse tag tables ---
        var plcTags = new Dictionary<string, PlcTagInfo>(StringComparer.Ordinal);
        var tagTableNames = new List<string>();
        if (Directory.Exists(resolvedTagsDir))
        {
            (plcTags, tagTableNames) = ParseTagTables(resolvedTagsDir, lang);
        }

        // Also parse tag tables found in the blocks directory (AI, DI, etc.) — first one wins
        var (inlineTags, inlineTableNames) = ParseTagTables(blocksPath, lang);
        foreach (var tableName in inlineTableNames)
        {
            if (!tagTableNames.Contains(tableName))
            {
                tagTableNames.Add(tableName);
            }
        }

        foreach (var pair in inlineTags)
        {
            if (!plcTags.ContainsKey(pair.Key))
            {
                plcTags[pair.Key] = pair.Value;
            }
        }

        // --- Parse blocks ---
        var blocks = new List<BlockResult>();
        var errors = new List<ExtractionError>();
        foreach (var (fullPath, relPath) in blockFiles)
        {
            var result = ParseBlockFile(fullPath, relPath, lang);
            if (result.Block is null && result.Error is null)
            {
                continue; // Not a block file
            }

            if (result.Error is not null)
            {
                errors.Add(new ExtractionError(result.Error, result.ErrorFile ?? relPath));
                continue;
            }

            blocks.Add(result.Block!);
        }

        return BuildExtraction(resolved, blocks, plcTags, errors);
    }
}
