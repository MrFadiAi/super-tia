// The two data sources of the extract tools and their summary texts.
//
// Summary texts ported from the MIT-licensed Python host (dive-mcp-host, fork of
// OpenAgentPlatform/dive-mcp-host): dive_mcp_host/internal_tools/tools/extract_plc.py and
// extract_hmi.py (plus _resolve_hmi_tags_path of the latter).
//
// New in the port (decision D3 of the Super Tia design): extract_plc_blocks can read a PLC live
// from TIA Portal (plcName) through the worker's extract_plc_blocks + list_tag_tables methods,
// and extract_hmi_screens can read one HMI device live (deviceName) through browse_hmi_screens
// in detail mode. The XML the worker sends is parsed with the same PlcParser the folder source
// uses; the readable source the worker made from it becomes the block's code.

using System.Text.Json;
using System.Xml.Linq;
using SuperTia.Contracts;

namespace SuperTia.McpServer.Analysis;

/// <summary>Host-side shape of one block of the worker's extract_plc_blocks payload
/// (worker: ExtractedBlockInfo, camelCase JSON). The XML and the number arrive with it.</summary>
public sealed class LiveBlockInfo
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public int Number { get; set; }
    public string Language { get; set; } = "";
    public string Source { get; set; } = "";

    /// <summary>The Openness XML export the source was made from; empty when the block could not be exported.</summary>
    public string Xml { get; set; } = "";
    public bool IsConsistent { get; set; } = true;
    public bool IsKnowHowProtected { get; set; }

    /// <summary>Why the block could not be read (empty when it read fine); mirrors the worker's
    /// ExtractedBlockInfo so a detail query explains the empty code.</summary>
    public string ReadIssue { get; set; } = "";
}

/// <summary>Worker JSON (camelCase) → host DTOs; "Error: ..." texts from the client stay texts.</summary>
public static class LiveExtraction
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    public const int MaxSummaryBlockRows = 50;
    public const int MaxSummaryScreenRows = 30;

    // ------------------------------------------------------------------ worker payloads

    public static (IReadOnlyList<LiveBlockInfo>? Blocks, string? Error) ParseExtractedBlocks(string payload)
        => ParseList<LiveBlockInfo>(payload);

    public static (IReadOnlyList<TagTableInfo>? Tables, string? Error) ParseTagTables(string payload)
        => ParseList<TagTableInfo>(payload);

    public static (IReadOnlyList<HmiDeviceInfo>? Devices, string? Error) ParseHmiDevices(string payload)
        => ParseList<HmiDeviceInfo>(payload);

    private static (IReadOnlyList<T>? Items, string? Error) ParseList<T>(string payload)
    {
        if (payload.StartsWith("Error:", StringComparison.Ordinal))
        {
            return (null, payload);
        }

        try
        {
            var items = JsonSerializer.Deserialize<List<T>>(payload, JsonOptions);
            return (items ?? new List<T>(), null);
        }
        catch (JsonException ex)
        {
            return (null, "Error: The worker's answer could not be read: " + ex.Message);
        }
    }

    // ------------------------------------------------------------------ PLC: live source

    /// <summary>Python's plc_tags shape from the worker's list_tag_tables payload: tag name → {name, table, data_type, address, comment}.</summary>
    public static Dictionary<string, PlcTagInfo> PlcTagsFromTagTables(IReadOnlyList<TagTableInfo> tagTables)
    {
        var plcTags = new Dictionary<string, PlcTagInfo>(StringComparer.Ordinal);
        foreach (var table in tagTables)
        {
            foreach (var tag in table.Tags)
            {
                if (string.IsNullOrEmpty(tag.Name))
                {
                    continue;
                }

                plcTags[tag.Name] = new PlcTagInfo
                {
                    Name = tag.Name,
                    Table = table.Name,
                    DataType = tag.DataType ?? "",
                    Address = tag.LogicalAddress ?? "",
                    Comment = tag.Comment ?? "",
                };
            }
        }

        return plcTags;
    }

    /// <summary>The roster names block types the way the API does (GlobalDB, InstanceDB, ArrayDB);
    /// the Python block_type comes from the XML root (DB, IDB). Normalise for blocks without XML.</summary>
    internal static string NormalizeRosterType(string type)
    {
        return type switch
        {
            "GlobalDB" => "DB",
            "InstanceDB" => "IDB",
            _ => type,
        };
    }

    /// <summary>True when the worker's source is readable code rather than the raw-XML fallback of
    /// its reconstructor (which returns the XML unchanged for languages it does not reconstruct).</summary>
    internal static bool IsReadableSource(string source)
    {
        var trimmed = source.TrimStart('﻿', ' ', '\t', '\r', '\n');
        return trimmed.Length > 0 && !trimmed.StartsWith("<", StringComparison.Ordinal);
    }

    /// <summary>Build the extraction of one PLC from the worker's live payload: structure from the XML
    /// (interfaces, accesses, calls), code text from the worker's source. Blocks whose XML is empty
    /// (not compiled / know-how protected) are listed with zero counts and reported as parse errors.</summary>
    public static PlcExtraction BuildLiveExtraction(
        string sourceName,
        string plcName,
        IReadOnlyList<LiveBlockInfo> liveBlocks,
        IReadOnlyList<TagTableInfo> tagTables,
        string lang = PlcParser.DefaultLanguage)
    {
        var plcTags = PlcTagsFromTagTables(tagTables);
        var blocks = new List<BlockResult>();
        var errors = new List<ExtractionError>();
        var unreadableProgram = 0;

        foreach (var info in liveBlocks)
        {
            var relPath = plcName + "/" + info.Name + ".xml";
            var rosterBlock = new BlockResult
            {
                BlockName = info.Name,
                BlockNumber = info.Number.ToString(),
                BlockType = NormalizeRosterType(info.Type),
                ProgrammingLanguage = info.Language,
                Folder = plcName,
                SourceFile = plcName + "/" + info.Name,
            };

            // The worker sends the XML and the source made from it. A payload that carries only a raw
            // XML source (the reconstructor's fallback for languages it cannot render) still has its
            // structure in that text.
            var xml = !string.IsNullOrWhiteSpace(info.Xml) ? info.Xml : IsReadableSource(info.Source) ? "" : info.Source.Trim();
            if (string.IsNullOrWhiteSpace(xml))
            {
                var issue = !info.IsConsistent
                    ? "not readable — stale or UDT-inconsistent (not compiled in this session); run compile_check on this PLC, then extract again"
                    : info.IsKnowHowProtected
                        ? "not readable — know-how protected; use knowhow_unlock"
                        : "not readable — the XML export came back empty; run compile_check on this PLC, then extract again";
                rosterBlock.ReadIssue = issue;
                errors.Add(new ExtractionError(issue, relPath));
                blocks.Add(rosterBlock);
                if (NormalizeRosterType(info.Type) is "OB" or "FB" or "FC")
                {
                    unreadableProgram++;
                }

                continue;
            }

            // The export may hold several XML documents (ExportAsDocuments concatenates them); the
            // first recognised block document is the block, further documents of the SAME block add
            // their networks and accesses.
            var roots = PlcParser.ParseDocuments(xml);
            XElement? mainRoot = null;
            string? mainName = null;
            var sameBlockDocs = new List<XElement>();
            foreach (var root in roots)
            {
                var (type, elem) = PlcParser.DetectBlockType(root);
                if (type is null || elem is null)
                {
                    continue;
                }

                var name = elem.Elements()
                    .Where(c => c.Name.LocalName == "AttributeList")
                    .SelectMany(c => c.Elements())
                    .FirstOrDefault(c => c.Name.LocalName == "Name")?.Value?.Trim();
                if (mainRoot is null)
                {
                    mainRoot = root;
                    mainName = name;
                }
                else if (string.Equals(name, mainName, StringComparison.Ordinal))
                {
                    sameBlockDocs.Add(elem);
                }
            }

            if (mainRoot is null)
            {
                errors.Add(new ExtractionError("XML export is not a block document", relPath));
                blocks.Add(rosterBlock);
                continue;
            }

            var parsed = PlcParser.ParseBlockDocument(mainRoot, relPath, lang);
            if (parsed.Block is null)
            {
                errors.Add(new ExtractionError(parsed.Error ?? "XML parse error", relPath));
                blocks.Add(rosterBlock);
                continue;
            }

            var block = parsed.Block;
            if (sameBlockDocs.Count > 0)
            {
                var refs = PlcParser.ExtractGlobalVarsFromXml(mainRoot);
                foreach (var doc in sameBlockDocs)
                {
                    block.Networks.AddRange(PlcParser.ExtractCodeFromBlock(doc));
                    refs.UnionWith(PlcParser.ExtractGlobalVarsFromXml(doc));
                }

                (block.TagReferences, block.Calls) = PlcParser.ClassifyReferences(refs);
                block.Code = PlcParser.JoinNetworks(block.Networks);
            }

            // The worker's readable source IS the code (its reconstructor is more complete than the
            // Python one ported here, which stays the fallback for folders and odd cases).
            if (IsReadableSource(info.Source))
            {
                block.Code = info.Source;
            }

            if (block.BlockName.Length == 0)
            {
                block.BlockName = info.Name;
            }

            blocks.Add(block);
        }

        var extraction = PlcParser.BuildExtraction(sourceName, blocks, plcTags, errors);
        extraction.Summary.UnreadableProgramBlocks = unreadableProgram;
        return extraction;
    }

    // ------------------------------------------------------------------ summary texts (extract tools)

    /// <summary>Python's os.path.basename without its trailing-separator quirk: the last path element.</summary>
    public static string BaseName(string path)
    {
        var trimmed = path.TrimEnd('\\', '/');
        if (trimmed.Length == 0)
        {
            return path;
        }

        var name = trimmed.Replace('\\', '/');
        var slash = name.LastIndexOf('/');
        return slash >= 0 ? name.Substring(slash + 1) : name;
    }

    /// <summary>The text extract_plc_blocks returns (Python: extract_plc.py summary).</summary>
    /// <param name="result">The extraction.</param>
    /// <param name="cacheKey">The cache key it was stored under.</param>
    /// <param name="titleName">What follows "## PLC Block Extraction:" — the folder's name, or the PLC's name for a live extraction.</param>
    public static string FormatExtractPlcSummary(PlcExtraction result, string cacheKey, string titleName)
    {
        var summary = result.Summary;
        var lines = new List<string>
        {
            "## PLC Block Extraction: " + titleName,
            "",
            $"**Blocks found:** {summary.TotalBlocks} ({summary.FbCount} FB, {summary.FcCount} FC, {summary.ObCount} OB, {summary.DbCount} DB, {summary.IdbCount} IDB)",
            $"**Languages:** {summary.SclCount} SCL, {summary.StlCount} STL",
            $"**PLC tags loaded:** {summary.PlcTagsLoaded}",
            $"**Tag references:** {summary.UniqueTagRefs} unique tags across all blocks",
            $"**Block calls:** {summary.TotalCalls} calls between blocks" +
            (summary.UnreadableProgramBlocks > 0
                ? $" ({summary.UnreadableProgramBlocks} program blocks unreadable — their calls are missing)"
                : ""),
            $"**Cache key:** `{cacheKey}` (reference this for follow-up queries)",
            "",
            "| Block | Type | # | Lang | Interface | Calls | Tags |",
            "|-------|------|---|------|-----------|-------|------|",
        };

        var shown = 0;
        foreach (var block in result.Blocks)
        {
            if (shown >= MaxSummaryBlockRows)
            {
                var remaining = result.Blocks.Count - shown;
                lines.Add($"| ... and {remaining} more blocks | | | | | | |");
                break;
            }

            lines.Add($"| {block.BlockName} | {block.BlockType} | {block.BlockNumber} | {block.ProgrammingLanguage} | {block.InterfaceCount} | {block.Calls.Count} | {block.TagReferences.Count} |");
            shown++;
        }

        if (result.Errors.Count > 0)
        {
            lines.Add($"\n⚠️ {result.Errors.Count} of {summary.TotalBlocks} blocks could not be read (stale/not compiled in this session — compile the PLC to make them readable)");
        }

        lines.Add("\nAsk follow-up questions about any block, tag, or call relationship. For example: 'Show me the code of FC102', 'Which blocks use tag Motor_Speed?', or 'Draw the call tree starting from OB1'.");
        return string.Join("\n", lines);
    }

    /// <summary>The text extract_hmi_screens returns (Python: extract_hmi.py summary).</summary>
    /// <param name="result">The extraction.</param>
    /// <param name="cacheKey">The cache key it was stored under.</param>
    /// <param name="titleName">What follows "## HMI Screen Extraction:" — the project folder's name, or the device's name for a live extraction.</param>
    public static string FormatExtractHmiSummary(HmiExtraction result, string cacheKey, string titleName)
    {
        var summary = result.Summary;
        var deviceName = result.HmiDevice is not null && result.HmiDevice.TryGetValue("device_name", out var dn) ? dn : "Unknown";
        var lines = new List<string>
        {
            "## HMI Screen Extraction: " + titleName,
            "",
            $"**Device:** {deviceName}",
            $"**Screens found:** {summary.TotalScreens}",
            $"**Total elements:** {summary.TotalElements} ({summary.TotalElementsWithEvents} with JS events)",
            $"**Tag bindings:** {summary.TotalTagBindings} ({summary.TotalUniquePlcTags} unique PLC tags)",
            $"**JS functions:** {summary.TotalJsFunctions}",
            $"**Navigation links:** {summary.TotalNavigationLinks}",
            $"**Cache key:** `{cacheKey}` (reference this for follow-up queries)",
            "",
            "| Screen | Elements | Tags | JS | Nav |",
            "|--------|----------|------|----|-----|",
        };

        var shown = 0;
        foreach (var screen in result.Screens)
        {
            if (shown >= MaxSummaryScreenRows)
            {
                var remaining = result.Screens.Count - shown;
                lines.Add($"| ... and {remaining} more screens | | | | |");
                break;
            }

            var nTags = screen.Elements.Sum(e => e.TagBindings.Count);
            var nJs = screen.JavascriptFunctions.Count;
            lines.Add($"| {screen.ScreenName} | {screen.ElementCount} | {nTags} | {nJs} | {screen.ScreenNavigations.Count} |");
            shown++;
        }

        if (result.Errors.Count > 0)
        {
            lines.Add($"\n⚠️ {result.Errors.Count} screens had parse errors");
        }

        foreach (var warning in result.Warnings)
        {
            lines.Add("\n⚠️ " + warning);
        }

        if (summary.TotalScreens == 0)
        {
            lines.Add("\nℹ️ No compiled Unified screens were found in this project's IM/HMI/I tree (Comfort panels keep no .rdf screens; a V21 runtime may store them under Context/screens). Use the live reads (browse_hmi_screens) when TIA Portal is open.");
        }

        if (result.NavigationMap.Count > 0)
        {
            lines.Add("\n**Navigation map:**");
            foreach (var (src, targets) in result.NavigationMap)
            {
                lines.Add($"- {src} → {string.Join(", ", targets)}");
            }
        }

        lines.Add("\nAsk follow-up questions about any screen, element, or tag binding. For example: 'Show me the elements on START_SCHERM', 'Which screens use Motor_Speed tag?', or 'List all navigation buttons on the main screen'.");
        return string.Join("\n", lines);
    }

    /// <summary>Resolve the HMITags.xlsx path (Python: _resolve_hmi_tags_path): an explicit path wins
    /// as-is (even when absent); otherwise DATA_HMI/HMITags.xlsx, then HMITags.xlsx, under the project;
    /// null when none exists.</summary>
    public static string? ResolveHmiTagsPath(string projectPath, string? hmiTagsPath)
    {
        if (!string.IsNullOrEmpty(hmiTagsPath))
        {
            return hmiTagsPath;
        }

        foreach (var candidate in new[]
                 {
                     Path.Combine(projectPath, "DATA_HMI", "HMITags.xlsx"),
                     Path.Combine(projectPath, "HMITags.xlsx"),
                 })
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Python's project_path was the project ROOT DIRECTORY; this host's projectPath is usually
    /// the project FILE (.ap16/.ap18/...). Accept both: a file resolves to its folder.</summary>
    public static string ResolveProjectDirectory(string projectPath)
    {
        var trimmed = projectPath.Trim();
        if (File.Exists(trimmed))
        {
            var folder = Path.GetDirectoryName(trimmed);
            if (!string.IsNullOrEmpty(folder))
            {
                return folder;
            }
        }

        return trimmed;
    }
}
