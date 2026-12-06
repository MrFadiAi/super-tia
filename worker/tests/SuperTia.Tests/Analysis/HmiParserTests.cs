using System.Text;
using SuperTia.Contracts;
using SuperTia.McpServer.Analysis;
using Xunit;

namespace SuperTia.Tests.Analysis;

/// <summary>Tests of the offline compiled-file HMI reader (Python port parity + the offline
/// honesty fixes: real screen names from 0x0e records, deltas exclusion, navigation/target split,
/// dpIdentification name fallback, Compile.dirty staleness, file-name addressing).</summary>
public class HmiParserTests
{
    // ------------------------------------------------------------ synthetic RDF

    /// <summary>A 0x0e-tagged length-prefixed string record, as real compiled screens carry them.</summary>
    private static byte[] Rec(string text)
    {
        var payload = Encoding.ASCII.GetBytes(text);
        var record = new byte[payload.Length + 2];
        record[0] = 0x0e;
        record[1] = (byte)payload.Length;
        payload.CopyTo(record, 2);
        return record;
    }

    private static byte[] ScreenRdf(string screenName = "START_SCHERM", string target = "OPERATE_SCHERM")
    {
        var chunks = new List<byte[]>
        {
            Encoding.ASCII.GetBytes("RDF\0\x15\x00\x02\x01"),
            Encoding.ASCII.GetBytes("\0LAYER_1\0\0\0"),
            Rec(screenName),
            new byte[] { 0x7F, 0x03 },
            Rec("Button_Start"),
            Rec("Text box_1"),
            Rec("IO field_Speed"),
            Encoding.ASCII.GetBytes("\0Motor_Speed_Actual\0"),
            Rec("Symbolic IO field_2"),
            Rec("Switch_3"),
            Rec("Rectangle_5"),
            Encoding.ASCII.GetBytes("\0Button_9_OnUp\0"),
            Encoding.UTF8.GetBytes("\0export async function Button_Start_OnClick() {\n  SetTagValue(\"Motor_Start\", 1);\n  ChangeScreen(\"" + target + "\");\n}\0"),
            Encoding.UTF8.GetBytes("\0export async function IO_field_Speed_OnChange() {\n  ui.showToast(\"Speed\");\n}\0"),
            Encoding.UTF8.GetBytes("\0export async function Screen_OnLoaded() {\n  SetTagValue(\"DB_Data.Init\", 1);\n}\0"),
        };
        return chunks.SelectMany(c => c).ToArray();
    }

    [Fact]
    public void Screen_Bytes_Yield_Name_Elements_Events_Navigation_And_Roles()
    {
        var hmiTags = new Dictionary<string, HmiTagRow>(StringComparer.Ordinal)
        {
            ["Motor_Start"] = new HmiTagRow { HmiTag = "Motor_Start", PlcTag = "Motor_Start", DataType = "Bool", Connection = "PLC_1" },
        };

        var screen = HmiParser.ParseScreenBytes(ScreenRdf(), "screen_1.rdf", hmiTags);
        Assert.NotNull(screen);
        Assert.Equal("START_SCHERM", screen!.ScreenName);
        Assert.Equal("screen_1.rdf", screen.File);
        Assert.Equal(6, screen.ElementCount);
        Assert.Null(HmiParser.ParseScreenBytes(new byte[] { 1, 2, 3 }, "tiny.rdf", hmiTags)); // < 10 bytes

        Assert.Equal(new[] { "Button_Start", "Text box_1", "IO field_Speed", "Symbolic IO field_2", "Switch_3", "Rectangle_5" }, screen.Elements.Select(e => e.Name));
        Assert.Equal(new[] { "button", "text_display", "io_field", "symbolic_io_field", "switch", "rectangle" }, screen.Elements.Select(e => e.Type));
        Assert.Equal(new[] { "navigation_button", "display/static", "output (reads from PLC)", "selection_input", "input (writes to PLC)", "display/static" }, screen.Elements.Select(e => e.IoRole));

        // events: the function name prefix links a function to its element
        var button = screen.Elements[0];
        var click = Assert.Single(button.Events);
        Assert.Equal("Button_Start_OnClick", click.Function);
        Assert.Equal("OnClick", click.EventType);
        Assert.Equal(new[] { "OPERATE_SCHERM" }, click.NavigatesTo);
        // Navigation targets are not PLC tags: the generic quoted-uppercase pattern would catch the
        // screen name (the old Python quirk); the subtraction keeps event tags honest.
        Assert.Equal(new[] { "Motor_Start" }, click.PlcTags);
        Assert.StartsWith("export async function Button_Start_OnClick() {", click.Code);
        var change = Assert.Single(screen.Elements[2].Events);
        Assert.Equal("IO_field_Speed_OnChange", change.Function);
        Assert.Equal("OnChange", change.EventType);
        Assert.Empty(change.PlcTags);
        Assert.Empty(change.NavigatesTo);
        Assert.Empty(screen.Elements[1].Events);

        // tag bindings: event tags + the 200-byte region after the element name, resolved through the xlsx rows
        var binding = Assert.Single(button.TagBindings);
        Assert.Equal("process_value", binding.Property);
        Assert.Equal(new TagBinding { Property = "process_value", HmiTag = "Motor_Start", PlcTag = "Motor_Start", PlcName = "Motor_Start", DataType = "Bool", Connection = "PLC_1" }, binding);
        var ioField = screen.Elements[2];
        // The region pattern wants UPPER_CASE names, so "Motor_Speed_Actual" right after the IO field
        // is no reference, and its Change handler names no tag: the IO field has no binding.
        Assert.Empty(ioField.TagBindings);
        Assert.Empty(screen.Elements[1].TagBindings);
        // The JS text inside the later elements' 200-byte regions reaches the quoted screen name,
        // but navigation targets are subtracted: the elements keep no false binding.
        Assert.Empty(screen.Elements[3].TagBindings);
        Assert.Empty(screen.Elements[4].TagBindings);
        Assert.Empty(screen.Elements[5].TagBindings);

        // screen level
        Assert.Equal(new[] { "OPERATE_SCHERM" }, screen.ScreenNavigations);
        Assert.Equal(new[] { "DB_Data.Init", "Motor_Start" }, screen.PlcTagsReferenced);
        Assert.Equal(3, screen.JavascriptFunctions.Count);
        Assert.Equal("Screen_OnLoaded", screen.JavascriptFunctions[2].Name);
        Assert.Contains("DB_Data.Init", screen.OnLoadedEvent);
        Assert.Equal(
            new Dictionary<string, int> { ["button"] = 1, ["text_display"] = 1, ["io_field"] = 1, ["symbolic_io_field"] = 1, ["switch"] = 1, ["rectangle"] = 1, ["with_events"] = 2, ["with_tag_bindings"] = 1, ["inputs"] = 2, ["outputs"] = 3, ["controls"] = 1 },
            screen.ElementSummary);
    }

    [Fact]
    public void Screen_Name_Comes_From_The_Record_Before_The_First_Element()
    {
        // the "RDF" container magic must never become the screen name
        var screen = HmiParser.ParseScreenBytes(ScreenRdf("TEMPLATE", "X"), "screen_7.rdf", new Dictionary<string, HmiTagRow>());
        Assert.NotNull(screen);
        Assert.Equal("TEMPLATE", screen!.ScreenName); // a screen genuinely named TEMPLATE keeps it
        Assert.NotEqual("RDF", screen.ScreenName);

        // a screen whose JS text sits before the elements still resolves: the record before the
        // first element record is the name regardless of where the JS bytes are
        var withJsFirst = ScreenRdf("LATE_NAME", "Y");
        var parsed = HmiParser.ParseScreenBytes(withJsFirst, "screen_8.rdf", new Dictionary<string, HmiTagRow>());
        Assert.Equal("LATE_NAME", parsed!.ScreenName);

        // an element-less screen falls back to the string heuristic (no records to anchor on)
        var elementless = ScreenRdf("NO_ELEMENTS", "Z");
        var bytes = elementless.TakeWhile((b, i) => !(b == (byte)'R' && i > 2)).ToArray();
        Assert.Equal("UNKNOWN", HmiParser.ParseScreenBytes(new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, "t.rdf", new Dictionary<string, HmiTagRow>())!.ScreenName);
        Assert.Equal("UNKNOWN", HmiParser.ParseScreenBytes(Encoding.ASCII.GetBytes("\0\0\0\0\0\0\0\0\0\0\0\0ab\0has-dash\0"), "s.rdf", new Dictionary<string, HmiTagRow>())!.ScreenName);
    }

    [Fact]
    public void Screen_Name_Detection_Skips_Noise_And_Falls_Back()
    {
        Assert.Equal("START_SCHERM", HmiParser.DetectScreenName(new[] { "LAYER_1", "TOOLBAR_X", "START_SCHERM" }));
        Assert.Equal("Mixed Case_2", HmiParser.DetectScreenName(new[] { "SIEMENS AG", "Mixed Case_2" }));
        Assert.Null(HmiParser.DetectScreenName(new[] { "ab", "has-dash", "BUTTON_1" }));
        Assert.Equal("OnUp (release)", HmiParser.EventTypeFromSuffix("Button_9_OnUp"));
        Assert.Equal("OnLoaded (screen init)", HmiParser.EventTypeFromSuffix("Screen_OnLoaded"));
        Assert.Equal("unknown", HmiParser.EventTypeFromSuffix("Screen_OnHover"));
    }

    [Fact]
    public void Js_Functions_And_Tags_Are_Extracted_Like_Python()
    {
        var js = "x\nexport async function A_OnClick() {\n  if (1) { } else { }\n}\ny\nexport async function B() {}";
        var functions = HmiParser.ExtractJsFunctions(Encoding.UTF8.GetBytes(js));
        Assert.Equal(2, functions.Count);
        Assert.Equal("A_OnClick", functions[0].Name);
        Assert.Equal("export async function A_OnClick() {\n  if (1) { } else { }\n}", functions[0].Body);
        Assert.Equal("B", functions[1].Name);

        Assert.Equal(new[] { "DB_X.Y", "Motor_On", "Speed_Set" }, HmiParser.ExtractPlcTags("GetTagValue(\"Motor_On\") SetTagValue(\"DB_X.Y\", 1) ResetBitInTag(\"Speed_Set\") \"lower_case\" \"JUST UPPER\""));
        Assert.Equal(new[] { "SCR_1", "SCR_2" }, HmiParser.ExtractScreenNavigation("ChangeScreen(\"SCR_1\"); ChangeScreen(\"SCR_2\"); ChangeScreen('no')"));
        // popups navigate too
        Assert.Equal(new[] { "POP_UP" }, HmiParser.ExtractScreenNavigation("OpenScreenInPopup(\"POP_UP\");"));
        Assert.Empty(HmiParser.ExtractPlcTags("nothing here"));

        // UTF-8 inside the body survives; invalid bytes are dropped (errors="ignore")
        var body = HmiParser.ExtractJsFunctions(Encoding.UTF8.GetBytes("export async function F() {\n  // é é\n}￿"))[0].Body;
        Assert.Contains("é", body);
        Assert.DoesNotContain("�", body);
    }

    [Fact]
    public void Records_Enumerate_Tagged_Printable_Runs()
    {
        var data = ScreenRdf("NAME_TEST", "T");
        var records = RdfRecords.ReadTagged(data);
        Assert.Contains("NAME_TEST", records.Select(r => r.Text));
        Assert.Contains("Button_Start", records.Select(r => r.Text));
        Assert.DoesNotContain(records, r => r.Text == "RDF"); // the magic is 4 raw bytes, not a record
        Assert.Empty(RdfRecords.ReadTagged(new byte[] { 1, 2, 3 }));
    }

    // ------------------------------------------------------------ project tree

    private const string DownloadTask = "<DownloadTask ESDeviceName=\"HMI_1\" RtProjectFolderName=\"HMI_1\" DeviceType=\"TP700\" DeviceVersion=\"17.0.0.0\" CreationTime=\"{0}\" />";

    private static void MakeProject(TempDir tmp, string? hmiTagsPath)
    {
        tmp.File(Path.Combine("IM", "HMI", "I", "1", "Saved", "DownloadTask.xml"), string.Format(DownloadTask, "2024-01-01T10:00:00"));
        tmp.Bytes(Path.Combine("IM", "HMI", "I", "1", "Saved", "screens", "screen_1.rdf"), ScreenRdf("OLD_SCHERM", "X"));
        tmp.File(Path.Combine("IM", "HMI", "I", "2", "Saved", "DownloadTask.xml"), string.Format(DownloadTask, "2024-05-01T10:00:00"));
        tmp.Bytes(Path.Combine("IM", "HMI", "I", "2", "Saved", "screens", "screen_1.rdf"), ScreenRdf("START_SCHERM", "OPERATE_SCHERM"));
        tmp.Bytes(Path.Combine("IM", "HMI", "I", "2", "Saved", "screens", "screen_2.rdf"), ScreenRdf("OPERATE_SCHERM", "START_SCHERM"));
        tmp.File(Path.Combine("IM", "HMI", "I", "2", "Context", "DownloadTask.xml"), string.Format(DownloadTask, "2024-06-01T10:00:00"));
        // Byte-identical change-set copies under deltas: the enumeration must never count them
        // (the real V18 project showed 94 rows for 72 real screens because of these).
        foreach (var (name, content) in new[] { ("screen_1.rdf", "START_SCHERM"), ("screen_2.rdf", "OPERATE_SCHERM") })
        {
            tmp.Bytes(Path.Combine("IM", "HMI", "I", "2", "Saved", "deltas", "714", "screens", name), ScreenRdf(content));
        }
        // Older than instance 2 on purpose: the newest instance is the one extracted, and only its
        // own tree counts.
        tmp.File(Path.Combine("IM", "HMI", "I", "3", "Context", "DownloadTask.xml"), string.Format(DownloadTask, "2024-03-01T10:00:00"));
        tmp.Bytes(Path.Combine("IM", "HMI", "I", "3", "Context", "screens", "screen_9.rdf"), ScreenRdf("CONTEXT_ONLY", "X"));
        if (hmiTagsPath is not null)
        {
            tmp.Dir(Path.GetDirectoryName(hmiTagsPath)!);
            new XlsxBuilder()
                .Sheet("Tags", new string?[][]
                {
                    new[] { "Name", "Connection", "PLC tag", "DataType" },
                    new[] { "Motor_Start", "PLC_1", "Motor_Start", "Bool" },
                    new[] { "Motor_Speed_Actual", "PLC_1", "DB_Data.Speed", "Int" },
                })
                .WriteTo(Path.Combine(tmp.Path, hmiTagsPath));
        }
    }

    [Fact]
    public void Instances_Are_Listed_Saved_First()
    {
        using var tmp = new TempDir();
        MakeProject(tmp, null);
        var instances = HmiParser.ListHmiInstances(tmp.Path);
        Assert.Equal(new[] { "1", "2", "3" }, instances.Keys);
        Assert.Equal("Saved", instances["1"]["source"]);
        Assert.Equal("HMI_1", instances["2"]["device_name"]);
        Assert.Equal("TP700", instances["2"]["device_type"]);
        Assert.Equal("17.0.0.0", instances["2"]["device_version"]);
        Assert.Equal("2", instances["2"]["screen_count"]);
        Assert.Equal("2024-05-01T10:00:00", instances["2"]["creation_time"]); // Saved preferred over Context
        Assert.Equal("Context", instances["3"]["source"]);
        Assert.Equal("1", instances["3"]["screen_count"]);
        Assert.Empty(HmiParser.ListHmiInstances(Path.Combine(tmp.Path, "nope")));
    }

    [Fact]
    public void Screen_Files_Come_From_The_Newest_Instance_Or_The_Given_One()
    {
        using var tmp = new TempDir();
        MakeProject(tmp, null);
        var newest = HmiParser.FindScreenFiles(tmp.Path);
        Assert.Equal(2, newest.Count); // deltas copies are excluded: 2 real screens, not 4
        Assert.EndsWith(Path.Combine("2", "Saved", "screens", "screen_1.rdf"), newest[0]);
        Assert.EndsWith(Path.Combine("2", "Saved", "screens", "screen_2.rdf"), newest[1]);
        Assert.Single(HmiParser.FindScreenFiles(tmp.Path, 1));
        Assert.Empty(HmiParser.FindScreenFiles(tmp.Path, 99)); // instance without any tree
        Assert.Empty(HmiParser.FindScreenFiles(Path.Combine(tmp.Path, "elsewhere")));

        // A newest instance whose screens live only under Context now yields them (newer runtimes
        // store compiled screens there); the old walk only accepted Saved-segment paths.
        tmp.File(Path.Combine("IM", "HMI", "I", "3", "Context", "DownloadTask.xml"), string.Format(DownloadTask, "2025-01-01T10:00:00"));
        var contextOnly = HmiParser.FindScreenFiles(tmp.Path);
        Assert.Single(contextOnly);
        Assert.EndsWith(Path.Combine("3", "Context", "screens", "screen_9.rdf"), contextOnly[0]);
        Assert.Single(HmiParser.FindScreenFiles(tmp.Path, 1)); // an explicit instance is unaffected
        Assert.Null(HmiParser.ParseHmiProject(Path.Combine(tmp.Path, "elsewhere")).HmiDevice);
    }

    [Fact]
    public void Compile_Dirty_Marker_Becomes_A_Staleness_Warning()
    {
        using var tmp = new TempDir();
        MakeProject(tmp, null);
        // make the newest screen older than the marker
        var screen = Path.Combine(tmp.Path, "IM", "HMI", "I", "2", "Saved", "screens", "screen_1.rdf");
        File.SetLastWriteTimeUtc(screen, DateTime.UtcNow - TimeSpan.FromHours(2));
        var dirty = Path.Combine(tmp.Path, "IM", "HMI", "I", "2", "Compile.dirty");
        File.WriteAllText(dirty, "");
        File.SetLastWriteTimeUtc(dirty, DateTime.UtcNow);
        var result = HmiParser.ParseHmiProject(tmp.Path);
        var warning = Assert.Single(result.Warnings);
        Assert.Contains("Compile.dirty", warning);
        Assert.Contains("stale", warning);

        // no marker: no warning
        File.Delete(dirty);
        Assert.Empty(HmiParser.ParseHmiProject(tmp.Path).Warnings);

        // marker older than the newest screen: no warning
        File.WriteAllText(dirty, "");
        File.SetLastWriteTimeUtc(dirty, DateTime.UtcNow - TimeSpan.FromDays(3));
        Assert.Empty(HmiParser.ParseHmiProject(tmp.Path).Warnings);
    }

    [Fact]
    public void Dp_Identification_Fallback_Resolves_Present_Tags_Without_Xlsx()
    {
        using var tmp = new TempDir();
        MakeProject(tmp, null);
        // a compiled tag catalog naming only Motor_Start (0x70 + len + ascii, as the real file carries)
        var bytes = new List<byte> { 0x70, (byte)"Motor_Start".Length };
        bytes.AddRange(Encoding.ASCII.GetBytes("Motor_Start"));
        bytes.AddRange(new byte[] { 0x70, (byte)"CYCL%T1s".Length });
        bytes.AddRange(Encoding.ASCII.GetBytes("CYCL%T1s"));
        tmp.Bytes(Path.Combine("IM", "HMI", "I", "2", "Saved", "general", "dpIdentification.rdf"), bytes.ToArray());

        var bare = HmiParser.ParseHmiProject(tmp.Path);
        var binding = bare.Screens[0].Elements[0].TagBindings[0];
        Assert.Equal("Motor_Start", binding.HmiTag);
        Assert.StartsWith("(offline: name found in the compiled HMI data", binding.PlcTag);
        // a name in neither source keeps the honest not-found marker
        Assert.Equal("(not in tag table)", bare.PlcTagIndex["DB_Data.Init"].PlcTag);
    }

    [Fact]
    public void Find_Screen_Matches_File_Names_Too()
    {
        using var tmp = new TempDir();
        MakeProject(tmp, null);
        var result = HmiParser.ParseHmiProject(tmp.Path);
        Assert.Equal("OPERATE_SCHERM", HmiQuery.FindScreen(result, "screen_2.rdf")!.ScreenName);
        Assert.Equal("OPERATE_SCHERM", HmiQuery.FindScreen(result, "SCREEN_2.RDF")!.ScreenName);
        Assert.Equal("START_SCHERM", HmiQuery.FindScreen(result, "START_SCHERM")!.ScreenName);
        Assert.Null(HmiQuery.FindScreen(result, "nope.rdf"));
    }

    [Fact]
    public void Parse_Hmi_Project_Assembles_Navigation_Tag_Index_Device_And_Summary()
    {
        using var tmp = new TempDir();
        MakeProject(tmp, Path.Combine("DATA_HMI", "HMITags.xlsx"));
        var result = HmiParser.ParseHmiProject(tmp.Path, Path.Combine(tmp.Path, "DATA_HMI", "HMITags.xlsx"));

        Assert.Equal(Path.GetFileName(tmp.Path), result.SourceProject);
        Assert.Equal(new[] { "START_SCHERM", "OPERATE_SCHERM" }, result.Screens.Select(s => s.ScreenName));
        Assert.Equal("2", result.HmiDevice!["instance_id"]);
        Assert.Equal("HMI_1", result.HmiDevice["device_name"]);
        Assert.Equal("Saved", result.HmiDevice["source"]);
        Assert.Empty(result.Errors);

        Assert.Equal(new[] { "START_SCHERM", "OPERATE_SCHERM" }, result.NavigationMap.Keys);
        Assert.Equal(new[] { "OPERATE_SCHERM" }, result.NavigationMap["START_SCHERM"]);
        Assert.Equal(new[] { "START_SCHERM" }, result.NavigationMap["OPERATE_SCHERM"]);

        // tag index: keyed by the JS-quoted names, resolved through the xlsx, sorted; navigation
        // targets are not tags any more, so only the two genuine tags remain.
        Assert.Equal(new[] { "DB_Data.Init", "Motor_Start" }, result.PlcTagIndex.Keys);
        Assert.Equal("Motor_Start", result.PlcTagIndex["Motor_Start"].PlcTag);
        Assert.Equal("Bool", result.PlcTagIndex["Motor_Start"].DataType);
        Assert.Equal("PLC_1", result.PlcTagIndex["Motor_Start"].Connection);
        Assert.Equal(new[] { "START_SCHERM", "OPERATE_SCHERM" }, result.PlcTagIndex["Motor_Start"].UsedInScreens);

        Assert.Equal(2, result.Summary.TotalScreens);
        Assert.Equal(12, result.Summary.TotalElements);
        Assert.Equal(4, result.Summary.TotalElementsWithEvents);
        Assert.Equal(2, result.Summary.TotalTagBindings); // per screen: only the button's genuine tag
        Assert.Equal(6, result.Summary.TotalJsFunctions);
        Assert.Equal(2, result.Summary.TotalUniquePlcTags);
        Assert.Equal(2, result.Summary.TotalNavigationLinks);

        // without the xlsx every tag stays unresolved (no dpIdentification catalog in this tree)
        var bare = HmiParser.ParseHmiProject(tmp.Path);
        Assert.Equal("(not in tag table)", bare.PlcTagIndex["Motor_Start"].PlcTag);
        Assert.Equal("(not found in HMITags.xlsx)", bare.Screens[0].Elements[0].TagBindings[0].PlcTag);
    }

    [Fact]
    public void Hmi_Summary_Text_Is_Formatted()
    {
        var result = AnalysisSamples.HmiSample();
        result.HmiDevice!["device_name"] = "TP700";
        var cacheKey = ExtractionCache.CacheResult("/p/proj", result, "hmi");
        Assert.Equal("hmi:" + Md5("/p/proj")[..12], cacheKey);
        var text = LiveExtraction.FormatExtractHmiSummary(result, cacheKey, "My Project");
        Assert.Contains("## HMI Screen Extraction: My Project", text);
        Assert.Contains("**Device:** TP700", text);
        Assert.Contains("**Screens found:**", text);
        Assert.Contains("**Navigation links:**", text);
        Assert.Contains("| Screen | Elements | Tags | JS | Nav |", text);
        // warnings render as alert lines near the summary
        result.Warnings.Add("compiled screens may be stale: Compile.dirty is newer");
        var warned = LiveExtraction.FormatExtractHmiSummary(result, cacheKey, "My Project");
        Assert.Contains("⚠️ compiled screens may be stale", warned);
        // an empty extraction says honestly that no compiled screens exist
        var empty = new HmiExtraction { SourceProject = "p" };
        var emptyText = LiveExtraction.FormatExtractHmiSummary(empty, "hmi:x", "P");
        Assert.Contains("No compiled Unified screens were found", emptyText);
    }

    [Fact]
    public void Load_Hmi_Tags_Keys_Rows_By_Name_And_Lets_Later_Sheets_Win()
    {
        using var tmp = new TempDir();
        var path = Path.Combine(tmp.Path, "HMITags.xlsx");
        new XlsxBuilder()
            .Sheet("Tags", new string?[][]
            {
                new[] { "Name", "Connection", "PLC tag", "DataType" },
                new[] { "Motor_Start", "PLC_1", "Motor_Start", "Bool" },
            })
            .Sheet("More", new string?[][]
            {
                new[] { "Name", "Connection", "PLC tag", "DataType" },
                new[] { "Motor_Start", "PLC_2", "DB_Other.Start", "Int" },
            })
            .WriteTo(path);
        var tags = HmiParser.LoadHmiTags(path);
        Assert.Equal("DB_Other.Start", tags["Motor_Start"].PlcTag); // the later sheet wins
        Assert.Equal("PLC_2", tags["Motor_Start"].Connection);
    }

    [Fact]
    public void Load_Hmi_Tags_Is_Empty_For_Missing_Or_Unreadable_Workbooks()
    {
        Assert.Empty(HmiParser.LoadHmiTags(null));
        Assert.Empty(HmiParser.LoadHmiTags("/nope/HMITags.xlsx"));
        using var tmp = new TempDir();
        var path = Path.Combine(tmp.Path, "broken.xlsx");
        File.WriteAllText(path, "not an xlsx");
        Assert.Empty(HmiParser.LoadHmiTags(path));
    }

    private static string Md5(string text)
    {
        using var md5 = System.Security.Cryptography.MD5.Create();
        var bytes = md5.ComputeHash(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
