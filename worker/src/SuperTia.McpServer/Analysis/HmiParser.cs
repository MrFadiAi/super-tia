// Ported from the MIT-licensed Python host (dive-mcp-host, fork of
// OpenAgentPlatform/dive-mcp-host): dive_mcp_host/extraction/hmi_parser.py
// ("TIA Portal HMI screen data extractor").
//
// The Python module ran its regexes over raw bytes (re on bytes). .NET has no byte regexes, so
// the file is decoded as Latin-1 first (one char per byte, positions unchanged); text that
// Python decoded as UTF-8 with errors="ignore" (function bodies, regions) is decoded the same way
// here (DecodeUtf8Ignore). HMITags.xlsx is read by XlsxReader instead of openpyxl.
//
// New in the port: FromLiveDevices maps the parsed screen structure the worker returns for
// browse_hmi_screens(mode="detail") into the same HmiExtraction shape, so extract_hmi_screens
// can read one HMI device live from TIA Portal (deviceName) as well as scrape the compiled
// runtime files of a project folder (projectPath).

using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SuperTia.Contracts;

namespace SuperTia.McpServer.Analysis;

/// <summary>An HMI tag name resolved against HMITags.xlsx, with the element property it is bound to.</summary>
public sealed record ResolvedTag(string Property, HmiTagRow Row);

/// <summary>Element as scraped from the RDF bytes, before it becomes a ScreenElement (Python: the element dict).</summary>
public sealed class RawElement
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public List<RawEvent> Events { get; } = new();
    public List<string> TagReferencesInRegion { get; } = new();
    public List<ResolvedTag> HmiTags { get; set; } = new();
    public string IoRole { get; set; } = "";
}

/// <summary>Event as linked to an element (Python: the event dict).</summary>
public sealed class RawEvent
{
    public string Function { get; set; } = "";
    public string EventType { get; set; } = "";
    public string Code { get; set; } = "";
    public List<string> PlcTags { get; set; } = new();
    public List<string> NavigatesTo { get; set; } = new();
}

public static class HmiParser
{
    // Python: \s and \w in bytes patterns are ASCII only — spelled out here.
    private const string Ws = @"[ \t\n\r\f\v]";
    private const string Word = @"[A-Za-z0-9_]";

    private static readonly Regex JsFunctionPattern = new(
        @"export" + Ws + "+async" + Ws + "+function" + Ws + "+(" + Word + "+)" + Ws + @"*\([^)]*\)" + Ws + @"\{",
        RegexOptions.Compiled);

    private static readonly Regex PrintableStrings = new(@"[\x20-\x7e]{3,}", RegexOptions.Compiled);

    private static readonly Regex ElementPattern = new(
        @"((?:Button|Text box|Screen window|IO field|Bar|Symbolic IO field|Status display|Switch|Slider|Clock|Date|Text list|Image|Rectangle|Line|Circle|Faceplate|Trend control|Graphic|Logo)_" + Word + "+)",
        RegexOptions.Compiled);

    private static readonly Regex RegionTagPattern = new(@"([A-Z][A-Z0-9_]*_[A-Z0-9_ .\-]{4,})", RegexOptions.Compiled);

    private static readonly string[] PlcTagPatterns =
    {
        @"GetTagValue\(""([^""]+)""\)",
        @"SetTagValue\(""([^""]+)""",
        @"SetBitInTag\(""([^""]+)""",
        @"ResetBitInTag\(""([^""]+)""",
        @"TagValue\(""([^""]+)""\)",
        @"""([A-Z][A-Z0-9_]*_[A-Z0-9_ .\-]+)""",
        @"""(DB_[A-Z_0-9][A-Z_0-9 .\-]+)""",
    };

    private static readonly Regex NavigationPattern = new(@"(?:ChangeScreen|OpenScreenInPopup)\(""([^""]+)""", RegexOptions.Compiled);

    private static readonly Regex ScreenNamePattern = new(@"^[A-Z0-9][A-Z0-9_ ]{2,}$", RegexOptions.Compiled);

    private static readonly Regex ScreenNameFallbackPattern = new(@"^[A-Za-z][A-Za-z0-9_ ]{2,}$", RegexOptions.Compiled);

    private static readonly string[] EventSuffixes =
    {
        "_OnUp", "_OnDown", "_OnClick", "_OnChange", "_OnLoaded", "_OnMouseEnter", "_OnMouseLeave",
        "_OnFocus", "_OnBlur", "_OnKeyPress", "_OnKeyDown", "_OnKeyUp", "_OnShow", "_OnHide",
    };

    private static readonly (string Prefix, string Type)[] TypeMap =
    {
        ("Button", "button"),
        ("Text box", "text_display"),
        ("Screen window", "screen_window"),
        ("IO field", "io_field"),
        ("Bar", "bar_graph"),
        ("Symbolic IO field", "symbolic_io_field"),
        ("Status display", "status_display"),
        ("Switch", "switch"),
        ("Slider", "slider"),
        ("Rectangle", "rectangle"),
        ("Line", "line"),
        ("Circle", "circle"),
        ("Image", "image"),
        ("Faceplate", "faceplate"),
        ("Trend control", "trend"),
        ("Graphic", "image"),
        ("Logo", "image"),
    };

    private static readonly (string Suffix, string Label)[] EventTypeMap =
    {
        ("_OnUp", "OnUp (release)"),
        ("_OnDown", "OnDown (press)"),
        ("_OnLoaded", "OnLoaded (screen init)"),
        ("_OnClick", "OnClick"),
        ("_OnChange", "OnChange"),
        ("_OnMouseEnter", "OnMouseEnter"),
        ("_OnMouseLeave", "OnMouseLeave"),
    };

    private static readonly string[] SkipPatterns =
    {
        "LAYER", "MODULE", "FONT", "COLOR", "IMAGE", "STYLE",
        "TOOLBAR", "BUTTON_", "FACEPLATE", "TEMPLATE", "VERSION",
        "AUTHOR", "CREATED", "MODIFIED", "SIEMENS",
    };

    // ------------------------------------------------------------------ HMITags.xlsx

    /// <summary>Load HMITags.xlsx keyed by HMI tag name (Python: load_hmi_tags). Missing file or a
    /// workbook this reader cannot open → empty dictionary (the Python module let openpyxl's
    /// exceptions escape and fail the whole extraction; the port degrades to unresolved tags).</summary>
    public static Dictionary<string, HmiTagRow> LoadHmiTags(string? xlsxPath)
    {
        var tags = new Dictionary<string, HmiTagRow>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(xlsxPath) || !File.Exists(xlsxPath))
        {
            return tags;
        }

        List<XlsxSheet> sheets;
        try
        {
            sheets = XlsxReader.ReadAll(xlsxPath);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or System.Xml.XmlException or InvalidOperationException)
        {
            Console.Error.WriteLine($"[HMI] HMITags.xlsx could not be read ({ex.Message}); tag bindings stay unresolved");
            return tags;
        }

        foreach (var sheet in sheets)
        {
            if (sheet.Rows.Count == 0)
            {
                continue;
            }

            // Header row → per-row dict (a repeated header name keeps its last column, like Python's dict)
            var headers = new Dictionary<string, int>(StringComparer.Ordinal);
            var headerCells = sheet.Rows[0];
            for (var idx = 0; idx < headerCells.Count; idx++)
            {
                var h = headerCells[idx];
                var header = string.IsNullOrEmpty(h) ? "" : h.Trim();
                headers[header] = idx;
            }

            foreach (var row in sheet.Rows.Skip(1))
            {
                string? Value(string key) => headers.TryGetValue(key, out var idx) && idx < row.Count ? row[idx] : null;
                var name = Value("Name");
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                var length = Value("Length") ?? "";
                tags[name] = new HmiTagRow
                {
                    HmiTag = name,
                    Path = Value("Path") ?? "",
                    Connection = Value("Connection") ?? "",
                    PlcTag = Value("PLC tag") ?? "",
                    DataType = Value("DataType") ?? "",
                    HmiDataType = Value("HMI DataType") ?? "",
                    Length = length,
                    AccessMethod = Value("Access Method") ?? "",
                    Address = Value("Address") ?? "",
                    StartValue = Value("Start value") ?? "",
                    Comment = Value("Comment [en-US]") ?? "",
                    AcquisitionMode = Value("Acquisition mode") ?? "",
                    AcquisitionCycle = Value("Acquisition cycle") ?? "",
                    LimitUpper = Value("Limit Upper 2") ?? "",
                    LimitLower = Value("Limit Lower 2") ?? "",
                };
            }
        }

        return tags;
    }

    // ------------------------------------------------------------------ RDF binary parser helpers

    /// <summary>Python's bytes.decode("utf-8", errors="ignore"): invalid sequences are dropped, not replaced.</summary>
    internal static string DecodeUtf8Ignore(byte[] data, int offset, int length)
    {
        var sb = new StringBuilder(length);
        var span = new ReadOnlySpan<byte>(data, offset, length);
        while (span.Length > 0)
        {
            var status = Rune.DecodeFromUtf8(span, out var rune, out var consumed);
            if (status == OperationStatus.Done)
            {
                sb.Append(rune.ToString());
            }
            else if (status == OperationStatus.NeedMoreData)
            {
                break; // truncated sequence at the end of the slice
            }

            if (consumed <= 0)
            {
                consumed = 1; // OperationStatus.InvalidData: skip the offending byte
            }

            span = span[consumed..];
        }

        return sb.ToString();
    }

    /// <summary>Extract JavaScript "export async function" blocks from RDF bytes (Python: extract_js_functions).</summary>
    public static List<JavaScriptFunction> ExtractJsFunctions(byte[] data)
    {
        var functions = new List<JavaScriptFunction>();
        var text = Encoding.Latin1.GetString(data);
        foreach (Match match in JsFunctionPattern.Matches(text))
        {
            var funcName = match.Groups[1].Value;
            var funcStart = text.IndexOf('{', match.Index);
            if (funcStart < 0)
            {
                continue;
            }

            var braceCount = 0;
            var pos = funcStart;
            while (pos < text.Length && pos - funcStart < 10000)
            {
                var c = text[pos];
                if (c == '{')
                {
                    braceCount++;
                }
                else if (c == '}')
                {
                    braceCount--;
                    if (braceCount == 0)
                    {
                        functions.Add(new JavaScriptFunction(funcName, DecodeUtf8Ignore(data, match.Index, pos + 1 - match.Index)));
                        break;
                    }
                }

                pos++;
            }
        }

        return functions;
    }

    /// <summary>Sorted unique PLC tag references found in JS code (Python: extract_plc_tags).</summary>
    public static List<string> ExtractPlcTags(string jsCode)
    {
        var tags = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var pattern in PlcTagPatterns)
        {
            foreach (Match m in Regex.Matches(jsCode, pattern))
            {
                tags.Add(m.Groups[1].Value.Trim());
            }
        }

        return tags.ToList();
    }

    /// <summary>ChangeScreen("...") targets from JS code, in order (Python: extract_screen_navigation).</summary>
    public static List<string> ExtractScreenNavigation(string jsCode)
    {
        var targets = new List<string>();
        foreach (Match m in NavigationPattern.Matches(jsCode))
        {
            targets.Add(m.Groups[1].Value);
        }

        return targets;
    }

    /// <summary>Extract UI element names and types from RDF binary data (Python: extract_element_details).</summary>
    public static List<RawElement> ExtractElementDetails(byte[] data)
    {
        var elements = new List<RawElement>();
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        var text = Encoding.Latin1.GetString(data);
        foreach (Match match in ElementPattern.Matches(text))
        {
            var elemName = match.Groups[1].Value;
            var elemStart = match.Index;

            // Skip JS function names (e.g. Button_9_OnUp)
            if (EventSuffixes.Any(s => elemName.EndsWith(s, StringComparison.Ordinal)))
            {
                continue;
            }

            if (!seenNames.Add(elemName))
            {
                continue;
            }

            var elemType = "unknown";
            foreach (var (prefix, t) in TypeMap)
            {
                if (elemName.StartsWith(prefix, StringComparison.Ordinal))
                {
                    elemType = t;
                    break;
                }
            }

            // Scan the binary region after the element name for tag references
            var regionLength = Math.Min(200, data.Length - elemStart);
            var region = DecodeUtf8Ignore(data, elemStart, regionLength);
            var tagRefs = new List<string>();
            foreach (Match tm in RegionTagPattern.Matches(region))
            {
                tagRefs.Add(tm.Groups[1].Value.Trim());
            }

            var element = new RawElement { Name = elemName, Type = elemType };
            element.TagReferencesInRegion.AddRange(tagRefs);
            elements.Add(element);
        }

        return elements;
    }

    // ------------------------------------------------------------------ screen-level orchestrator

    /// <summary>Parse one screen RDF file (Python: parse_screen_rdf). Null when the file is too small.</summary>
    public static ScreenResult? ParseScreenRdf(string filepath, IReadOnlyDictionary<string, HmiTagRow> hmiTags)
    {
        var data = File.ReadAllBytes(filepath);
        return ParseScreenBytes(data, Path.GetFileName(filepath), hmiTags);
    }

    /// <summary>Parse one screen's bytes (the RDF file content) — the testable core of parse_screen_rdf.</summary>
    public static ScreenResult? ParseScreenBytes(byte[] data, string fileName, IReadOnlyDictionary<string, HmiTagRow> hmiTags)
    {
        if (data.Length < 10)
        {
            return null;
        }

        // -- Screen name ------------------------------------------------------
        // Compiled screens store their strings as 0x0e-tagged length-prefixed records; the file's
        // first bytes are the "RDF\0" magic, which the old printable-strings pass picked up as a
        // 3-letter "name" — every screen then answered "RDF". The real screen name is the record
        // immediately before the first structural element-name record; the old heuristic stays as
        // the fallback with the leading magic run stripped from the candidate list.
        var records = RdfRecords.ReadTagged(data);
        var screenName = DetectScreenNameFromRecords(records) ?? DetectScreenName(AllStringsWithoutMagic(data));

        // -- JavaScript functions ---------------------------------------------
        var jsFunctions = ExtractJsFunctions(data);
        var allJsCode = string.Join("\n", jsFunctions.Select(f => f.Body));
        var navigations = ExtractScreenNavigation(allJsCode);
        // Navigation targets are not PLC tags: the old generic quoted-uppercase patterns matched
        // ChangeScreen/OpenScreenInPopup arguments (289+74 of them on one real panel), flooding
        // event tags, bindings, the tag index and every orphan answer built on them.
        var plcTagsFromJs = ExtractPlcTags(allJsCode);
        plcTagsFromJs.RemoveAll(t => navigations.Contains(t));

        // -- Elements ---------------------------------------------------------
        var elements = ExtractElementDetails(data);

        // -- Link JS functions to elements ------------------------------------
        foreach (var func in jsFunctions)
        {
            var funcNavs = ExtractScreenNavigation(func.Body);
            var funcTags = ExtractPlcTags(func.Body);
            funcTags.RemoveAll(t => funcNavs.Contains(t));
            foreach (var elem in elements)
            {
                var elemKey = elem.Name.Replace(" ", "_");
                if (!func.Name.StartsWith(elemKey + "_", StringComparison.Ordinal))
                {
                    continue;
                }

                elem.Events.Add(new RawEvent
                {
                    Function = func.Name,
                    EventType = EventTypeFromSuffix(func.Name),
                    Code = func.Body,
                    PlcTags = funcTags,
                    NavigatesTo = funcNavs,
                });
            }
        }

        // -- OnLoaded screen event (last function whose name contains OnLoaded) --
        string? onLoaded = null;
        foreach (var func in jsFunctions)
        {
            if (func.Name.Contains("OnLoaded"))
            {
                onLoaded = func.Body;
            }
        }

        // -- Enrich elements with HMITag data -----------------------------------
        foreach (var elem in elements)
        {
            var allElemTags = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var ev in elem.Events)
            {
                allElemTags.UnionWith(ev.PlcTags);
            }

            foreach (var regionRef in elem.TagReferencesInRegion)
            {
                // A navigation target, or a region-window TRUNCATION of one (the 200-byte window can
                // cut a target name mid-string), is not a PLC tag.
                if (!navigations.Contains(regionRef) && !navigations.Any(nav => nav.StartsWith(regionRef, StringComparison.Ordinal) && regionRef.Length >= 8))
                {
                    allElemTags.Add(regionRef);
                }
            }

            elem.HmiTags = ResolveTags(allElemTags.ToList(), hmiTags).Select(row => new ResolvedTag("process_value", row)).ToList();
            elem.IoRole = ClassifyIoRole(elem);
        }

        return new ScreenResult
        {
            ScreenName = screenName is { Length: > 0 } n ? n : "UNKNOWN",
            File = fileName,
            ElementCount = elements.Count,
            Elements = BuildScreenElements(elements),
            ElementSummary = SummarizeElements(elements),
            JavascriptFunctions = jsFunctions,
            ScreenNavigations = navigations,
            OnLoadedEvent = onLoaded,
            PlcTagsReferenced = plcTagsFromJs,
        };
    }

    // ------------------------------------------------------------------ element classification

    /// <summary>Classify an element as input, output, display, navigation, or control (Python: classify_io_role).</summary>
    public static string ClassifyIoRole(RawElement elem)
    {
        var events = elem.Events;
        var elemType = elem.Type;

        if (elemType == "button")
        {
            foreach (var ev in events)
            {
                if (ev.NavigatesTo.Count > 0)
                {
                    return "navigation_button";
                }

                if (ev.PlcTags.Count > 0)
                {
                    return "control_button (writes to PLC)";
                }
            }

            return "button";
        }

        if (elemType == "io_field")
        {
            var hasWrite = false;
            foreach (var ev in events)
            {
                if (ev.Code.Contains("Set") || ev.Code.Contains("Write"))
                {
                    hasWrite = true;
                }
            }

            return hasWrite ? "input (writes to PLC)" : "output (reads from PLC)";
        }

        if (elemType == "symbolic_io_field")
        {
            return "selection_input";
        }

        if (elemType == "screen_window")
        {
            return "screen_container";
        }

        if (elemType is "text_display" or "rectangle" or "line" or "circle" or "image")
        {
            return "display/static";
        }

        if (elemType == "bar_graph")
        {
            return "output (visualizes PLC value)";
        }

        if (elemType == "status_display")
        {
            return "output (PLC status)";
        }

        if (elemType == "switch")
        {
            return "input (writes to PLC)";
        }

        return "display/static";
    }

    /// <summary>Element type counts of a screen (Python: summarize_elements; insertion-ordered like the defaultdict).</summary>
    public static Dictionary<string, int> SummarizeElements(IEnumerable<RawElement> elements)
    {
        var summary = new Dictionary<string, int>(StringComparer.Ordinal);
        void Bump(string key) => summary[key] = summary.GetValueOrDefault(key) + 1;
        foreach (var e in elements)
        {
            Bump(e.Type.Length > 0 ? e.Type : "unknown");
            if (e.Events.Count > 0)
            {
                Bump("with_events");
            }

            if (e.HmiTags.Count > 0)
            {
                Bump("with_tag_bindings");
            }

            var io = e.IoRole;
            if (io.Contains("input"))
            {
                Bump("inputs");
            }
            else if (io.Contains("output") || io.Contains("display"))
            {
                Bump("outputs");
            }
            else if (io.Contains("control") || io.Contains("navigation"))
            {
                Bump("controls");
            }
        }

        return summary;
    }

    // ------------------------------------------------------------------ HMI instance discovery

    /// <summary>All HMI instances under IM/HMI/I/ keyed by instance directory name (Python: list_hmi_instances).</summary>
    public static Dictionary<string, Dictionary<string, string>> ListHmiInstances(string projectPath)
    {
        var instances = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        var baseDir = Path.Combine(projectPath, "IM", "HMI", "I");
        if (!Directory.Exists(baseDir))
        {
            return instances;
        }

        var entries = new List<string>();
        try
        {
            entries.AddRange(Directory.EnumerateDirectories(baseDir));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return instances;
        }

        entries.Sort(StringComparer.OrdinalIgnoreCase); // sorted(base_dir.iterdir()): Windows paths compare case-insensitively
        foreach (var entry in entries)
        {
            foreach (var sub in new[] { "Saved", "Context" })
            {
                var dtPath = Path.Combine(entry, sub, "DownloadTask.xml");
                if (!File.Exists(dtPath))
                {
                    continue;
                }

                var instanceName = Path.GetFileName(entry.TrimEnd('\\', '/'));
                try
                {
                    var content = File.ReadAllText(dtPath, Encoding.UTF8);
                    var info = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var field in new[] { "ESDeviceName", "RtProjectFolderName", "DeviceType", "DeviceVersion", "CreationTime" })
                    {
                        var m = Regex.Match(content, field + "=\"([^\"]*)\"");
                        if (m.Success)
                        {
                            info[field] = m.Groups[1].Value;
                        }
                    }

                    var screensDir = Path.Combine(entry, sub, "screens");
                    var screenCount = 0;
                    if (Directory.Exists(screensDir))
                    {
                        foreach (var f in Directory.EnumerateFiles(screensDir))
                        {
                            var name = Path.GetFileName(f);
                            if (name.StartsWith("screen_", StringComparison.Ordinal) && name.EndsWith(".rdf", StringComparison.Ordinal))
                            {
                                screenCount++;
                            }
                        }
                    }

                    instances[instanceName] = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["source"] = sub,
                        ["device_type"] = info.GetValueOrDefault("DeviceType", "Unknown"),
                        ["device_version"] = info.GetValueOrDefault("DeviceVersion", "?"),
                        ["device_name"] = info.GetValueOrDefault("RtProjectFolderName", "Unknown"),
                        ["es_device"] = info.GetValueOrDefault("ESDeviceName", "?"),
                        ["creation_time"] = info.GetValueOrDefault("CreationTime", "?"),
                        ["screen_count"] = screenCount.ToString(),
                    };
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    instances[instanceName] = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["source"] = sub,
                        ["error"] = "could not parse",
                    };
                }

                break; // only the first hit (Saved preferred over Context)
            }
        }

        return instances;
    }

    /// <summary>Discover screen *.rdf files for one HMI instance (Python: find_screen_files).
    /// Shallow enumeration of <c>&lt;instance&gt;/Saved/screens/screen_*.rdf</c>, falling back to
    /// <c>Context/screens</c> when Saved has none (newer runtimes store compiled screens there).
    /// Never descends into any "deltas" segment: those files are byte-identical change-set copies
    /// of the originals and only ever doubled the count (94 rows for 72 real screens).</summary>
    public static List<string> FindScreenFiles(string projectPath, int? instanceId = null)
    {
        var baseDir = Path.Combine(projectPath, "IM", "HMI", "I");
        if (!Directory.Exists(baseDir))
        {
            return new List<string>();
        }

        string instanceDir;
        if (instanceId is not null)
        {
            instanceDir = Path.Combine(baseDir, instanceId.Value.ToString());
            if (!Directory.Exists(instanceDir))
            {
                return new List<string>();
            }
        }
        else
        {
            // Auto-detect: the newest instance (CreationTime parsed when possible) that actually
            // has screens — a newest-but-screenless instance must not blank the extraction.
            string? latest = null;
            var latestKey = DateTime.MinValue;
            var latestHasScreens = false;
            foreach (var dir in Directory.EnumerateDirectories(baseDir))
            {
                var hasScreens = ScreensIn(dir, "Saved") + ScreensIn(dir, "Context") > 0;
                var creation = ReadCreationTime(dir);
                if (!latestHasScreens && hasScreens
                    || (hasScreens == latestHasScreens && hasScreens && creation > latestKey)
                    || (hasScreens == latestHasScreens && !hasScreens && latest is null))
                {
                    latest = dir;
                    latestKey = creation;
                    latestHasScreens = hasScreens;
                }
            }

            if (latest is null)
            {
                return new List<string>();
            }

            instanceDir = latest;
        }

        var saved = Path.Combine(instanceDir, "Saved", "screens");
        var context = Path.Combine(instanceDir, "Context", "screens");
        var source = Directory.Exists(saved) ? saved : context;
        var screenFiles = new List<string>();
        if (!Directory.Exists(source))
        {
            return screenFiles;
        }

        try
        {
            foreach (var file in Directory.EnumerateFiles(source, "screen_*.rdf"))
            {
                screenFiles.Add(Path.GetFullPath(file));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // unreadable folder: what was collected stands
        }

        screenFiles.Sort(StringComparer.OrdinalIgnoreCase);
        return screenFiles;
    }

    /// <summary>Number of screen_*.rdf files directly inside <c>&lt;instance&gt;/&lt;sub&gt;/screens</c>.</summary>
    private static int ScreensIn(string instanceDir, string sub)
    {
        var dir = Path.Combine(instanceDir, sub, "screens");
        if (!Directory.Exists(dir))
        {
            return 0;
        }

        var count = 0;
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir, "screen_*.rdf"))
            {
                count++;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }

        return count;
    }

    /// <summary>CreationTime from the instance's DownloadTask.xml (either tree), parsed to DateTime
    /// with a fallback to the folder's own write time when the string will not parse.</summary>
    private static DateTime ReadCreationTime(string instanceDir)
    {
        foreach (var sub in new[] { "Saved", "Context" })
        {
            var dtPath = Path.Combine(instanceDir, sub, "DownloadTask.xml");
            if (!File.Exists(dtPath))
            {
                continue;
            }

            try
            {
                var content = File.ReadAllText(dtPath, Encoding.UTF8);
                var m = Regex.Match(content, @"CreationTime=""([^""]*)""");
                if (m.Success && DateTime.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                {
                    return parsed.ToUniversalTime();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // fall through to the folder write time
            }
        }

        try
        {
            return Directory.GetLastWriteTimeUtc(instanceDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DateTime.MinValue;
        }
    }

    // ------------------------------------------------------------------ public entry point

    /// <summary>Parse all HMI screens in a TIA Portal project folder (Python: parse_hmi_project).</summary>
    /// <param name="projectPath">Root directory of the TIA Portal project (containing IM/HMI/), or the project file.</param>
    /// <param name="hmiTagsPath">Optional path to HMITags.xlsx; when given, tag bindings resolve to PLC tag details.</param>
    /// <param name="instanceId">Specific HMI instance ID; when null the newest instance is selected.</param>
    public static HmiExtraction ParseHmiProject(string projectPath, string? hmiTagsPath = null, int? instanceId = null)
    {
        var hmiTags = hmiTagsPath is not null ? LoadHmiTags(hmiTagsPath) : new Dictionary<string, HmiTagRow>(StringComparer.Ordinal);
        var warnings = new List<string>();

        // -- Offline tag fallback ------------------------------------------------
        // Without HMITags.xlsx the compiled tag-name catalog (dpIdentification.rdf) at least proves
        // which tags exist; the misleading "(not found in HMITags.xlsx)" marker stays only when the
        // name is in neither source. The xlsx keeps precedence wherever it exists.
        if (hmiTags.Count == 0)
        {
            var compiled = HmiCompiledTags.LoadAll(projectPath);
            if (compiled.Names.Count > 0)
            {
                hmiTags = HmiCompiledTags.BuildFallback(compiled);
            }
        }

        var screenFiles = FindScreenFiles(projectPath, instanceId);

        var screens = new List<ScreenResult>();
        var errors = new List<ExtractionError>();
        foreach (var sf in screenFiles)
        {
            try
            {
                var result = ParseScreenRdf(sf, hmiTags);
                if (result is not null)
                {
                    screens.Add(result);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                errors.Add(new ExtractionError(ex.Message, sf));
            }
        }

        // -- Compile.dirty staleness marker --------------------------------------
        var instanceDir = InstanceDirOf(screenFiles, projectPath, instanceId);
        if (instanceDir is not null)
        {
            var dirty = Path.Combine(instanceDir, "Compile.dirty");
            if (File.Exists(dirty))
            {
                var dirtyTime = File.GetLastWriteTimeUtc(dirty);
                var newestScreen = screenFiles.Count > 0
                    ? screenFiles.Max(File.GetLastWriteTimeUtc)
                    : dirtyTime;
                if (dirtyTime > newestScreen)
                {
                    warnings.Add(
                        "compiled screens may be stale: Compile.dirty (" + dirtyTime.ToString("u") + ") is newer than the newest screen file (" +
                        newestScreen.ToString("u") + ") — recompile/download before trusting content");
                }
            }
        }

        // -- Device info --------------------------------------------------------
        Dictionary<string, string>? hmiDevice = null;
        if (screenFiles.Count > 0)
        {
            var first = screenFiles[0].Replace('\\', '/');
            var m = Regex.Match(first, @"/I/(\d+)/");
            if (m.Success)
            {
                var instances = ListHmiInstances(projectPath);
                hmiDevice = instances.GetValueOrDefault(m.Groups[1].Value) is { } found
                    ? new Dictionary<string, string>(found, StringComparer.Ordinal)
                    : new Dictionary<string, string>(StringComparer.Ordinal);
                hmiDevice["instance_id"] = m.Groups[1].Value;
            }
        }

        var sourceProject = ProjectName(projectPath);
        var extraction = BuildExtraction(sourceProject, screens, hmiTags, hmiDevice, errors);
        extraction.Warnings = warnings;
        return extraction;
    }

    /// <summary>The instance directory the screen files came from (explicit id, else the /I/&lt;n&gt;/
    /// segment of the first screen file; else the newest instance directory that has screens).</summary>
    private static string? InstanceDirOf(IReadOnlyList<string> screenFiles, string projectPath, int? instanceId)
    {
        if (instanceId is not null)
        {
            return Path.Combine(projectPath, "IM", "HMI", "I", instanceId.Value.ToString());
        }

        if (screenFiles.Count > 0)
        {
            var m = Regex.Match(screenFiles[0].Replace('\\', '/'), @"/I/(\d+)/");
            if (m.Success)
            {
                return Path.Combine(projectPath, "IM", "HMI", "I", m.Groups[1].Value);
            }
        }

        return null;
    }

    /// <summary>Python's Path(project_path).name (a trailing separator does not matter).</summary>
    public static string ProjectName(string projectPath)
    {
        var trimmed = projectPath.TrimEnd('\\', '/');
        if (trimmed.Length == 0)
        {
            return projectPath;
        }

        var name = Path.GetFileName(trimmed);
        return name.Length > 0 ? name : trimmed;
    }

    /// <summary>The second half of parse_hmi_project, shared with the live source: navigation map,
    /// PLC tag index and summary counts.</summary>
    public static HmiExtraction BuildExtraction(
        string sourceProject,
        IReadOnlyList<ScreenResult> screens,
        IReadOnlyDictionary<string, HmiTagRow> hmiTags,
        Dictionary<string, string>? hmiDevice,
        IReadOnlyList<ExtractionError>? errors = null)
    {
        // -- Build navigation map (only screens with navigations) ---------------
        var navigationMap = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var scr in screens)
        {
            if (scr.ScreenNavigations.Count > 0)
            {
                navigationMap[scr.ScreenName] = scr.ScreenNavigations;
            }
        }

        // -- Build PLC tag index --------------------------------------------------
        var rawTagIndex = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var scr in screens)
        {
            foreach (var tag in scr.PlcTagsReferenced)
            {
                if (!rawTagIndex.TryGetValue(tag, out var usedIn))
                {
                    usedIn = new List<string>();
                    rawTagIndex[tag] = usedIn;
                }

                usedIn.Add(scr.ScreenName);
            }
        }

        var plcTagIndex = new Dictionary<string, HmiTagUsage>(StringComparer.Ordinal);
        foreach (var tag in rawTagIndex.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var tagDetail = hmiTags.GetValueOrDefault(tag);
            plcTagIndex[tag] = new HmiTagUsage
            {
                PlcTag = tagDetail is not null ? tagDetail.PlcTag : "(not in tag table)",
                DataType = tagDetail is not null ? tagDetail.DataType : "?",
                Connection = tagDetail is not null ? tagDetail.Connection : "?",
                UsedInScreens = rawTagIndex[tag],
            };
        }

        // -- Summary ------------------------------------------------------------
        var summary = new HmiSummary
        {
            TotalScreens = screens.Count,
            TotalElements = screens.Sum(s => s.ElementCount),
            TotalElementsWithEvents = screens.Sum(s => s.Elements.Count(e => e.Events.Count > 0)),
            TotalTagBindings = screens.Sum(s => s.Elements.Sum(e => e.TagBindings.Count)),
            TotalJsFunctions = screens.Sum(s => s.JavascriptFunctions.Count),
            TotalUniquePlcTags = plcTagIndex.Count,
            TotalNavigationLinks = navigationMap.Values.Sum(v => v.Count),
        };

        return new HmiExtraction
        {
            SourceProject = sourceProject,
            Summary = summary,
            Screens = screens.ToList(),
            NavigationMap = navigationMap,
            PlcTagIndex = plcTagIndex,
            HmiDevice = hmiDevice,
            Errors = errors?.ToList() ?? new List<ExtractionError>(),
        };
    }

    // ------------------------------------------------------------------ live source (new in the port)

    /// <summary>Map the parsed screen structure of browse_hmi_screens(mode="detail") onto the
    /// HmiExtraction shape. <paramref name="devices"/> is the worker's payload for one HMI device.</summary>
    public static HmiExtraction FromLiveDevices(
        IReadOnlyList<HmiDeviceInfo> devices,
        IReadOnlyDictionary<string, HmiTagRow> hmiTags,
        string sourceProject)
    {
        var screens = new List<ScreenResult>();
        Dictionary<string, string>? hmiDevice = null;
        foreach (var device in devices)
        {
            hmiDevice ??= new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["source"] = "live",
                ["device_name"] = device.DeviceName,
                ["device_type"] = device.TypeIdentifier,
                ["es_device"] = device.DeviceName,
                ["screen_count"] = device.Screens.Count.ToString(),
            };

            foreach (var screen in device.Screens)
            {
                screens.Add(FromLiveScreen(device.DeviceName, screen, hmiTags));
            }
        }

        return BuildExtraction(sourceProject, screens, hmiTags, hmiDevice);
    }

    /// <summary>Worker item type name (Button, IOField, SymbolicIOField, ...) to the Python element type
    /// (button, io_field, symbolic_io_field, ...) so classify_io_role gives the same roles.</summary>
    internal static string MapLiveItemType(string typeName)
    {
        // The worker already strips "Hmi" / "Unified" prefixes; strip them here too so the mapping
        // holds for any payload shape.
        if (typeName.StartsWith("Hmi", StringComparison.Ordinal) && typeName.Length > 3 && char.IsUpper(typeName[3]))
        {
            typeName = typeName.Substring(3);
        }
        else if (typeName.StartsWith("Unified", StringComparison.Ordinal) && typeName.Length > 7 && char.IsUpper(typeName[7]))
        {
            typeName = typeName.Substring(7);
        }

        switch (typeName)
        {
            case "Button": return "button";
            case "TextField":
            case "TextBox":
            case "HmiText":
            case "Text": return "text_display";
            case "ScreenNavigator":
            case "SlideIn": return "screen_window";
            case "IOField":
            case "NumericInput":
            case "SpinWheel": return "io_field";
            case "SymbolicIOField": return "symbolic_io_field";
            case "StatusBar": return "status_display";
            case "SwitchField":
            case "CheckBox":
            case "RadioButtonGroup": return "switch";
            case "Slider": return "slider";
            case "Bar": return "bar_graph";
            case "Rectangle": return "rectangle";
            case "Line": return "line";
            case "Circle":
            case "Ellipse":
            case "Polygon":
            case "Arc": return "circle";
            case "GraphicView":
            case "MediaElement": return "image";
            case "Faceplate": return "faceplate";
            default: return typeName.Length > 0 ? typeName.ToLowerInvariant() : "unknown";
        }
    }

    /// <summary>Event name of the screen XML (Press, Release, Click, Loaded, ...) to the Python event labels.</summary>
    internal static string MapLiveEventType(string eventName)
    {
        switch (eventName)
        {
            case "Press": return "OnDown (press)";
            case "Release": return "OnUp (release)";
            case "Click": return "OnClick";
            case "Loaded": return "OnLoaded (screen init)";
            case "Changed": return "OnChange";
            case "MouseEnter": return "OnMouseEnter";
            case "MouseLeave": return "OnMouseLeave";
            default: return eventName;
        }
    }

    private static ScreenResult FromLiveScreen(string deviceName, HmiScreenInfo screen, IReadOnlyDictionary<string, HmiTagRow> hmiTags)
    {
        var elements = new List<RawElement>();
        var allTags = new SortedSet<string>(StringComparer.Ordinal);
        var navigations = new List<string>();

        foreach (var item in screen.Items)
        {
            var typeName = MapLiveItemType(item.TypeName);
            var name = string.IsNullOrEmpty(item.Name) ? typeName + "_" + elements.Count : item.Name;
            var element = new RawElement { Name = name, Type = typeName };

            // Tag bindings: direct bindings and animation trigger tags
            var boundTags = new List<string>();
            foreach (var binding in item.TagBindings)
            {
                if (string.IsNullOrWhiteSpace(binding.TagName))
                {
                    continue;
                }

                boundTags.Add(binding.TagName);
                var property = string.IsNullOrWhiteSpace(binding.PropertyName) ? "process_value" : binding.PropertyName;
                element.HmiTags.Add(ResolveLiveTag(binding.TagName, property, hmiTags));
            }

            foreach (var animation in item.Animations)
            {
                if (string.IsNullOrWhiteSpace(animation.TagName))
                {
                    continue;
                }

                boundTags.Add(animation.TagName);
                var property = string.IsNullOrWhiteSpace(animation.PropertyName) ? animation.AnimationType.ToLowerInvariant() : animation.PropertyName;
                element.HmiTags.Add(ResolveLiveTag(animation.TagName, property, hmiTags));
            }

            // Events: function + parameters become the Python event shape
            foreach (var evt in item.Events)
            {
                var tags = new List<string>();
                var navs = new List<string>();
                foreach (var p in evt.Parameters)
                {
                    if (string.IsNullOrWhiteSpace(p.Value))
                    {
                        continue;
                    }

                    if (p.Name == "Screen name" && IsScreenChangeFunction(evt.FunctionName))
                    {
                        navs.Add(p.Value!);
                    }
                    else if (p.Name == "Tag")
                    {
                        tags.Add(p.Value!);
                    }
                }

                var code = RenderLiveFunction(evt.FunctionName, evt.Parameters);
                element.Events.Add(new RawEvent
                {
                    Function = name + "_" + (evt.EventName.Length > 0 ? evt.EventName : "event"),
                    EventType = MapLiveEventType(evt.EventName),
                    Code = code,
                    PlcTags = tags,
                    NavigatesTo = navs,
                });
                navigations.AddRange(navs);
                allTags.UnionWith(tags);
            }

            allTags.UnionWith(boundTags);
            element.IoRole = ClassifyIoRole(element);
            elements.Add(element);
        }

        return new ScreenResult
        {
            ScreenName = screen.ScreenName,
            File = screen.ScreenName,
            ElementCount = elements.Count,
            Elements = BuildScreenElements(elements),
            ElementSummary = SummarizeElements(elements),
            JavascriptFunctions = new List<JavaScriptFunction>(),
            ScreenNavigations = navigations,
            OnLoadedEvent = null,
            PlcTagsReferenced = allTags.ToList(),
        };
    }

    private static bool IsScreenChangeFunction(string? functionName)
        => string.Equals(functionName, "ActivateScreen", StringComparison.OrdinalIgnoreCase);

    /// <summary>One line of readable pseudo-code per configured event function, so the io_role
    /// heuristic (Set/Write in the code → input) and the reader both have something to look at.</summary>
    internal static string RenderLiveFunction(string? functionName, IReadOnlyList<HmiEventParamInfo> parameters)
    {
        var sb = new StringBuilder();
        sb.Append(string.IsNullOrEmpty(functionName) ? "function" : functionName).Append('(');
        var first = true;
        foreach (var p in parameters)
        {
            if (string.IsNullOrWhiteSpace(p.Value))
            {
                continue;
            }

            if (!first)
            {
                sb.Append(", ");
            }

            first = false;
            sb.Append('"').Append(p.Value).Append('"');
        }

        return sb.Append(')').ToString();
    }

    private static ResolvedTag ResolveLiveTag(string tagName, string property, IReadOnlyDictionary<string, HmiTagRow> hmiTags)
    {
        if (hmiTags.TryGetValue(tagName, out var row))
        {
            return new ResolvedTag(property, row);
        }

        // With an HMITags.xlsx that lacks the tag: the Python marker. Without any table at all
        // (live extraction, no hmiTagsPath) the HMI tag name is all we know — keep it.
        var unresolved = new HmiTagRow
        {
            HmiTag = tagName,
            PlcTag = hmiTags.Count > 0 ? "(not found in HMITags.xlsx)" : tagName,
        };
        return new ResolvedTag(property, unresolved);
    }

    // ------------------------------------------------------------------ private helpers

    /// <summary>The screen name from the compiled record stream: the record immediately before the
    /// first structural element-name record (the record order mirrors the compiler's emission:
    /// magic, properties, screen name, elements). Null when no element record exists (an
    /// element-less screen falls back to the string heuristic).</summary>
    public static string? DetectScreenNameFromRecords(IReadOnlyList<RdfRecord> records)
    {
        for (var i = 1; i < records.Count; i++)
        {
            var text = records[i].Text;
            if (!ElementPattern.IsMatch(text))
            {
                continue;
            }

            if (EventSuffixes.Any(s => text.EndsWith(s, StringComparison.Ordinal)))
            {
                continue;
            }

            var candidate = records[i - 1].Text;
            // No skip-list here: the record before the first element is structural, so a screen
            // genuinely named TEMPLATE keeps its name (the skip list is for the string heuristic).
            if (ScreenNamePattern.IsMatch(candidate) && candidate.Length < 60)
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>The printable strings of the file with any leading file-magic run (short tokens
    /// like "RDF") stripped, so the fallback heuristic cannot pick the magic as a name.</summary>
    internal static List<string> AllStringsWithoutMagic(byte[] data)
    {
        var allStrings = new List<string>();
        var latin = Encoding.Latin1.GetString(data);
        foreach (Match m in PrintableStrings.Matches(latin))
        {
            var s = m.Value.Trim();
            if (s.Length == 0)
            {
                continue;
            }

            // A leading run of very short uppercase tokens before the first real name is the
            // container magic ("RDF") plus header constants; drop tokens until one has a digit
            // or underscore (real screen names carry structure beyond a 3-letter magic).
            if (allStrings.Count == 0 && s.Length <= 5 && !s.Contains('_') && !s.Any(char.IsDigit))
            {
                continue;
            }

            allStrings.Add(s);
        }

        return allStrings;
    }

    /// <summary>Heuristic fallback: pick the most plausible screen name from RDF strings (Python: _detect_screen_name).</summary>
    public static string? DetectScreenName(IReadOnlyList<string> allStrings)
    {
        foreach (var s in allStrings)
        {
            if (SkipPatterns.Any(skip => s.ToUpperInvariant().Contains(skip)))
            {
                continue;
            }

            if (ScreenNamePattern.IsMatch(s) && s.Length >= 3 && s.Length < 60)
            {
                return s;
            }
        }

        // Broader fallback (mixed-case names, still skipping noise)
        foreach (var s in allStrings)
        {
            if (SkipPatterns.Any(skip => s.ToUpperInvariant().Contains(skip)))
            {
                continue;
            }

            if (ScreenNameFallbackPattern.IsMatch(s))
            {
                return s;
            }
        }

        return null;
    }

    /// <summary>Map a JS function name suffix to a human-readable event type (Python: _event_type_from_suffix).</summary>
    public static string EventTypeFromSuffix(string funcName)
    {
        foreach (var (suffix, label) in EventTypeMap)
        {
            if (funcName.Contains(suffix))
            {
                return label;
            }
        }

        return "unknown";
    }

    /// <summary>Resolve tag names against the HMITags table (Python: _resolve_tags).</summary>
    public static List<HmiTagRow> ResolveTags(IEnumerable<string> tagNames, IReadOnlyDictionary<string, HmiTagRow> hmiTags)
    {
        var resolved = new List<HmiTagRow>();
        foreach (var tagName in tagNames)
        {
            if (hmiTags.TryGetValue(tagName, out var tagDetail))
            {
                resolved.Add(tagDetail);
            }
            else
            {
                resolved.Add(new HmiTagRow { HmiTag = tagName, PlcTag = "(not found in HMITags.xlsx)" });
            }
        }

        return resolved;
    }

    /// <summary>Convert raw element dicts into ScreenElement models (Python: _build_screen_elements).</summary>
    private static List<ScreenElement> BuildScreenElements(IEnumerable<RawElement> elements)
    {
        var result = new List<ScreenElement>();
        foreach (var elem in elements)
        {
            var tagBindings = new List<TagBinding>();
            foreach (var tag in elem.HmiTags)
            {
                tagBindings.Add(new TagBinding
                {
                    Property = tag.Property,
                    HmiTag = tag.Row.HmiTag,
                    PlcTag = tag.Row.PlcTag,
                    PlcName = tag.Row.PlcTag,
                    DataType = tag.Row.DataType,
                    Connection = tag.Row.Connection,
                });
            }

            var events = new List<ElementEvent>();
            foreach (var ev in elem.Events)
            {
                events.Add(new ElementEvent
                {
                    Function = ev.Function,
                    EventType = ev.EventType,
                    PlcTags = ev.PlcTags,
                    NavigatesTo = ev.NavigatesTo,
                    Code = ev.Code,
                });
            }

            result.Add(new ScreenElement
            {
                Name = elem.Name,
                Type = elem.Type,
                IoRole = elem.IoRole,
                TagBindings = tagBindings,
                Events = events,
            });
        }

        return result;
    }
}
