// Ported from the MIT-licensed Python host (dive-mcp-host, fork of
// OpenAgentPlatform/dive-mcp-host): dive_mcp_host/extraction/models.py.
// Same fields (C# PascalCase), same defaults, same semantics. The XML docs name the
// Python field each property mirrors.

using System.Globalization;

namespace SuperTia.McpServer.Analysis;

// ---------------------------------------------------------------------------
// PLC block extraction
// ---------------------------------------------------------------------------

/// <summary>A single variable in a block interface section (Python: InterfaceMember).</summary>
public sealed class InterfaceMember
{
    public string Name { get; set; } = "";
    public string DataType { get; set; } = "";
    public string Comment { get; set; } = "";
    public string StartValue { get; set; } = "";
    public string Remanence { get; set; } = "";
    public string Accessibility { get; set; } = "";
    public List<InterfaceMember> Members { get; set; } = new();
    public List<SubelementValue> SubelementValues { get; set; } = new();
}

/// <summary>Start value of one array/struct sub-element (Python: {"path", "start_value"}).</summary>
public sealed class SubelementValue
{
    public string Path { get; set; } = "";
    public string StartValue { get; set; } = "";
}

/// <summary>Block interface sections (Python: BlockInterface).</summary>
public sealed class BlockInterface
{
    public List<InterfaceMember> Inputs { get; set; } = new();
    public List<InterfaceMember> Outputs { get; set; } = new();
    public List<InterfaceMember> Inouts { get; set; } = new();
    public List<InterfaceMember> Statics { get; set; } = new();
    public List<InterfaceMember> Temps { get; set; } = new();
    public List<InterfaceMember> Constants { get; set; } = new();
    public List<InterfaceMember> Returns { get; set; } = new();
}

/// <summary>A single code network within a block (Python: Network).</summary>
public sealed class Network
{
    public string Language { get; set; } = "";
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string Comment { get; set; } = "";
}

/// <summary>A single parsed PLC block (FB, FC, OB, DB, ...) (Python: BlockResult).</summary>
public sealed class BlockResult
{
    /// <summary>Python keeps the number as int when it is all digits (so "007" prints "7"); same normalisation here.</summary>
    public string BlockNumber { get; set; } = "";

    public string BlockName { get; set; } = "";
    public string BlockType { get; set; } = "";
    public string ProgrammingLanguage { get; set; } = "";
    public string Comment { get; set; } = "";
    public string BlockTitle { get; set; } = "";
    public string Folder { get; set; } = "";
    public string SourceFile { get; set; } = "";
    public BlockInterface Interface { get; set; } = new();
    public int InterfaceCount { get; set; }
    public List<Network> Networks { get; set; } = new();
    public string Code { get; set; } = "";
    public List<string> TagReferences { get; set; } = new();
    public List<string> Calls { get; set; } = new();
    public string HeaderAuthor { get; set; } = "";
    public string HeaderFamily { get; set; } = "";
    public string HeaderName { get; set; } = "";
    public string HeaderVersion { get; set; } = "";
    public string InstanceOfName { get; set; } = "";
    public string InstanceOfType { get; set; } = "";

    /// <summary>Why a block carries no code/interface (stale/not compiled in this session,
    /// know-how protected) — empty when the block read fine. The detail query answers with it
    /// instead of the old false "parse error" label.</summary>
    public string ReadIssue { get; set; } = "";

    /// <summary>Python: <c>int(block_number) if block_number.isdigit() else block_number</c>.</summary>
    public static string NormalizeBlockNumber(string number)
    {
        if (number.Length > 0 && IsAllDigits(number) && long.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed.ToString(CultureInfo.InvariantCulture);
        }

        return number;
    }

    private static bool IsAllDigits(string s)
    {
        foreach (var c in s)
        {
            if (c < '0' || c > '9')
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>Summary statistics of a PLC extraction (Python: PlcSummary).</summary>
public sealed class PlcSummary
{
    public int TotalBlocks { get; set; }
    public int FbCount { get; set; }
    public int FcCount { get; set; }
    public int ObCount { get; set; }
    public int DbCount { get; set; }
    public int IdbCount { get; set; }
    public int SclCount { get; set; }
    public int StlCount { get; set; }
    public int TotalInterfaces { get; set; }
    public int TotalCalls { get; set; }
    public int TotalTagRefs { get; set; }
    public int UniqueTagRefs { get; set; }
    public int PlcTagsLoaded { get; set; }

    /// <summary>How many OB/FB/FC blocks of a live extraction could not be read (stale or
    /// know-how protected) — their call edges are missing from TotalCalls.</summary>
    public int UnreadableProgramBlocks { get; set; }
}

/// <summary>One PLC tag as read from a tag table (Python: plc_tags[name] = {name, table, data_type, address, comment}).</summary>
public sealed record PlcTagInfo
{
    public string Name { get; set; } = "";
    public string Table { get; set; } = "";
    public string DataType { get; set; } = "";
    public string Address { get; set; } = "";
    public string Comment { get; set; } = "";
}

/// <summary>A tag's usage across blocks (Python: tag_xref[tag] = {plc_tag_address, data_type, used_in}).</summary>
public sealed class TagUsage
{
    public string PlcTagAddress { get; set; } = "";
    public string DataType { get; set; } = "";
    public string Connection { get; set; } = "";
    public List<string> UsedIn { get; set; } = new();

    /// <summary>Keys the parser does not know; the formatter appends them as "- key: value" (Python dict fall-through).</summary>
    public Dictionary<string, string> Extra { get; set; } = new();
}

/// <summary>A parse error of one file (Python: errors = [{error, file}]).</summary>
public sealed class ExtractionError
{
    public string Error { get; set; } = "";
    public string File { get; set; } = "";

    public ExtractionError()
    {
    }

    public ExtractionError(string error, string file)
    {
        Error = error;
        File = file;
    }
}

/// <summary>Complete PLC block extraction result (Python: PlcExtraction).</summary>
public sealed class PlcExtraction
{
    public string SourcePath { get; set; } = "";
    public PlcSummary Summary { get; set; } = new();
    public List<BlockResult> Blocks { get; set; } = new();

    /// <summary>caller -> callees (Python: call_tree).</summary>
    public Dictionary<string, List<string>> CallTree { get; set; } = new();

    /// <summary>callee -> sorted unique callers (Python: called_by).</summary>
    public Dictionary<string, List<string>> CalledBy { get; set; } = new();

    /// <summary>tag reference -> usage (Python: tag_xref).</summary>
    public Dictionary<string, TagUsage> TagXref { get; set; } = new();

    /// <summary>tag name -> tag table row (Python: plc_tags).</summary>
    public Dictionary<string, PlcTagInfo> PlcTags { get; set; } = new();

    public List<ExtractionError> Errors { get; set; } = new();
}

// ---------------------------------------------------------------------------
// HMI screen extraction
// ---------------------------------------------------------------------------

/// <summary>A PLC tag binding for an HMI element (Python: TagBinding).</summary>
public sealed record TagBinding
{
    public string Property { get; set; } = "";
    public string HmiTag { get; set; } = "";
    public string PlcTag { get; set; } = "";
    public string PlcName { get; set; } = "";
    public string DataType { get; set; } = "";
    public string Connection { get; set; } = "";
}

/// <summary>A JavaScript event on an HMI element (Python: ElementEvent).</summary>
public sealed class ElementEvent
{
    public string Function { get; set; } = "";
    public string EventType { get; set; } = "";
    public List<string> PlcTags { get; set; } = new();
    public List<string> NavigatesTo { get; set; } = new();
    public string Code { get; set; } = "";
}

/// <summary>A single UI element on an HMI screen (Python: ScreenElement).</summary>
public sealed class ScreenElement
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public string IoRole { get; set; } = "";
    public List<TagBinding> TagBindings { get; set; } = new();
    public List<ElementEvent> Events { get; set; } = new();
}

/// <summary>One JavaScript function found in a screen file (Python: javascript_functions = [{name, body}]).</summary>
public sealed class JavaScriptFunction
{
    public string Name { get; set; } = "";
    public string Body { get; set; } = "";

    public JavaScriptFunction()
    {
    }

    public JavaScriptFunction(string name, string body)
    {
        Name = name;
        Body = body;
    }
}

/// <summary>A single parsed HMI screen (Python: ScreenResult).</summary>
public sealed class ScreenResult
{
    public string ScreenName { get; set; } = "";
    public string File { get; set; } = "";
    public int ElementCount { get; set; }
    public List<ScreenElement> Elements { get; set; } = new();
    public Dictionary<string, int> ElementSummary { get; set; } = new();
    public List<JavaScriptFunction> JavascriptFunctions { get; set; } = new();
    public List<string> ScreenNavigations { get; set; } = new();
    public string? OnLoadedEvent { get; set; }
    public List<string> PlcTagsReferenced { get; set; } = new();
}

/// <summary>Summary statistics of an HMI extraction (Python: HmiSummary).</summary>
public sealed class HmiSummary
{
    public int TotalScreens { get; set; }
    public int TotalElements { get; set; }
    public int TotalElementsWithEvents { get; set; }
    public int TotalTagBindings { get; set; }
    public int TotalJsFunctions { get; set; }
    public int TotalUniquePlcTags { get; set; }
    public int TotalNavigationLinks { get; set; }
}

/// <summary>An HMI-referenced tag and where it is used (Python: plc_tag_index[tag] = {plc_tag, data_type, connection, used_in_screens}).</summary>
public sealed class HmiTagUsage
{
    public string PlcTag { get; set; } = "";
    public string DataType { get; set; } = "";
    public string Connection { get; set; } = "";
    public List<string> UsedInScreens { get; set; } = new();

    /// <summary>Keys the parser does not know; rendered as "- key: value" (Python dict fall-through).</summary>
    public Dictionary<string, string> Extra { get; set; } = new();
}

/// <summary>Complete HMI screen extraction result (Python: HmiExtraction).</summary>
public sealed class HmiExtraction
{
    public string SourceProject { get; set; } = "";
    public HmiSummary Summary { get; set; } = new();
    public List<ScreenResult> Screens { get; set; } = new();

    /// <summary>source screen -> targets; only screens with navigation links (Python: navigation_map).</summary>
    public Dictionary<string, List<string>> NavigationMap { get; set; } = new();

    /// <summary>tag -> usage (Python: plc_tag_index).</summary>
    public Dictionary<string, HmiTagUsage> PlcTagIndex { get; set; } = new();

    /// <summary>Device/instance info (Python: hmi_device dict).</summary>
    public Dictionary<string, string>? HmiDevice { get; set; }

    public List<ExtractionError> Errors { get; set; } = new();

    /// <summary>Additive honesty lines (e.g. the Compile.dirty staleness marker) — renderers show
    /// them near the summary; old consumers that do not know the field simply never see it.</summary>
    public List<string> Warnings { get; set; } = new();
}

/// <summary>One row of HMITags.xlsx keyed by tag name (Python: load_hmi_tags values).</summary>
public sealed record HmiTagRow
{
    public string HmiTag { get; set; } = "";
    public string Path { get; set; } = "";
    public string Connection { get; set; } = "";
    public string PlcTag { get; set; } = "";
    public string DataType { get; set; } = "";
    public string HmiDataType { get; set; } = "";
    public string Length { get; set; } = "";
    public string AccessMethod { get; set; } = "";
    public string Address { get; set; } = "";
    public string StartValue { get; set; } = "";
    public string Comment { get; set; } = "";
    public string AcquisitionMode { get; set; } = "";
    public string AcquisitionCycle { get; set; } = "";
    public string LimitUpper { get; set; } = "";
    public string LimitLower { get; set; } = "";
}
