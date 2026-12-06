using SuperTia.McpServer.Analysis;
using SuperTia.McpServer.Tools;
using Xunit;

namespace SuperTia.Tests.Analysis;

/// <summary>
/// Port of the Python host's tests/test_query_hmi.py (MIT): the pure formatter behind
/// query_hmi_screens. The containment cases are the Python ones; the *_Pins_* cases pin the
/// exact output texts of every detail.
/// </summary>
[Collection("Analysis extraction cache")]
public class HmiQueryTests
{
    private static string Q(HmiExtraction e, string detail, string? name = null) => HmiQuery.FormatHmiQuery(e, detail, name);

    // ------------------------------------------------------------ Python cases

    [Fact]
    public void Summary_Detail()
    {
        var outText = Q(AnalysisSamples.HmiSample(), "summary");
        Assert.Contains("Screens: 2", outText);
        Assert.Contains("elements", outText.ToLowerInvariant());
    }

    [Fact]
    public void Navigation_Detail()
    {
        var outText = Q(AnalysisSamples.HmiSample(), "navigation");
        Assert.Contains("Main", outText);
        Assert.Contains("Operate", outText);
        Assert.Contains("->", outText);
    }

    [Fact]
    public void Screens_List_Detail()
    {
        var outText = Q(AnalysisSamples.HmiSample(), "screens");
        Assert.Contains("Main", outText);
        Assert.Contains("Operate", outText);
    }

    [Fact]
    public void Screen_Detail_Includes_Elements_And_Bindings()
    {
        var outText = Q(AnalysisSamples.HmiSample(), "screen", "Main");
        Assert.Contains("Button_Start", outText);
        Assert.Contains("Motor_Start", outText); // tag binding surfaced
        Assert.Contains("Operate", outText); // navigation
    }

    [Fact]
    public void Screen_Detail_Case_Insensitive()
    {
        var outText = Q(AnalysisSamples.HmiSample(), "screen", "operate");
        Assert.Contains("Operate", outText);
        Assert.Contains("Button_Back", outText);
    }

    [Fact]
    public void Screen_Detail_Unknown_Lists_Available()
    {
        var outText = Q(AnalysisSamples.HmiSample(), "screen", "Nope");
        Assert.Contains("not found", outText.ToLowerInvariant());
        Assert.Contains("Main", outText);
        Assert.Contains("Operate", outText);
    }

    [Fact]
    public void Tag_Detail_Renders_Real_Parser_Shape()
    {
        // plc_tag_index[tag] = {plc_tag, data_type, connection, used_in_screens} — render cleanly.
        var outText = Q(AnalysisSamples.HmiSample(), "tag", "Motor_Start");
        Assert.Contains("Main", outText); // used_in_screens surfaced
        Assert.Contains("PLC_1", outText); // connection surfaced
        Assert.Contains("Bool", outText); // data type surfaced
        Assert.DoesNotContain("['Main'", outText); // no python list repr
    }

    [Fact]
    public void Tag_Detail_Case_Insensitive()
    {
        var outText = Q(AnalysisSamples.HmiSample(), "tag", "motor_speed");
        Assert.Contains("Main", outText);
    }

    [Fact]
    public void Tag_Detail_Unknown_Lists_Available()
    {
        var outText = Q(AnalysisSamples.HmiSample(), "tag", "Ghost");
        Assert.Contains("not found", outText.ToLowerInvariant());
    }

    [Fact]
    public void Missing_Name_For_Name_Required_Detail()
    {
        var outText = Q(AnalysisSamples.HmiSample(), "screen", null);
        Assert.Contains("Error", outText);
    }

    [Fact]
    public void Invalid_Detail_Returns_Error()
    {
        var outText = Q(AnalysisSamples.HmiSample(), "bogus");
        Assert.Contains("Error", outText);
    }

    [Fact]
    public void Never_Raises_On_Empty_Extraction()
    {
        var empty = new HmiExtraction();
        Assert.Contains("Screens: 0", Q(empty, "summary"));
        Assert.Contains("No navigation", Q(empty, "navigation"));
        Assert.Contains("No screens", Q(empty, "screens"));
        Assert.Contains("not found", Q(empty, "screen", "X").ToLowerInvariant());
    }

    // --- orphans: screens with no inbound navigation ---

    [Fact]
    public void Orphans_Lists_Screens_With_No_Inbound_Links()
    {
        // Parallel to PLC dead_code.
        var extraction = new HmiExtraction
        {
            Summary = new HmiSummary { TotalScreens = 3 },
            Screens =
            {
                new ScreenResult { ScreenName = "Main", File = "s1.rdf", ElementCount = 1 },
                new ScreenResult { ScreenName = "Operate", File = "s2.rdf", ElementCount = 1 },
                new ScreenResult { ScreenName = "Ghost", File = "s3.rdf", ElementCount = 1 },
            },
            // Main -> Operate; nobody navigates to Main (entry) or Ghost (orphan)
            NavigationMap = { ["Main"] = new List<string> { "Operate" }, ["Operate"] = new List<string> { "Main" } },
        };
        var outText = Q(extraction, "orphans");
        Assert.Contains("Ghost", outText); // never a navigation target -> orphan
        Assert.DoesNotContain("Operate", outText); // Main navigates to it
    }

    [Fact]
    public void Orphans_None_When_All_Reachable()
    {
        var extraction = new HmiExtraction
        {
            Summary = new HmiSummary { TotalScreens = 2 },
            Screens =
            {
                new ScreenResult { ScreenName = "A", File = "a.rdf", ElementCount = 1 },
                new ScreenResult { ScreenName = "B", File = "b.rdf", ElementCount = 1 },
            },
            NavigationMap = { ["A"] = new List<string> { "B" }, ["B"] = new List<string> { "A" } },
        };
        Assert.Contains("No orphan", Q(extraction, "orphans"));
    }

    // --- End-to-end: the query_hmi_screens tool reading the real cache ---

    [Fact]
    public void Tool_Reads_Cached_Extraction()
    {
        var key = ExtractionCache.CacheResult("/tmp/hmi", AnalysisSamples.HmiSample(), "hmi");
        var outText = PlcAnalysisQueryTool.QueryHmiScreens(key, "summary");
        Assert.Contains("Screens: 2", outText);
    }

    [Fact]
    public void Tool_Missing_Cache_Key_Is_A_Clean_Error()
    {
        var outText = PlcAnalysisQueryTool.QueryHmiScreens("hmi:does-not-exist", "summary");
        Assert.Contains("Error", outText);
        Assert.Contains("No cached", outText);
    }

    [Fact]
    public void Tool_Rejects_Plc_Extraction_In_Cache()
    {
        var key = ExtractionCache.CacheResult("/tmp/plc", new PlcExtraction(), "plc");
        var outText = PlcAnalysisQueryTool.QueryHmiScreens(key, "summary");
        Assert.Contains("Error", outText);
        Assert.Contains("PLC", outText);
    }

    [Fact]
    public void Tool_Is_Registered()
    {
        var attribute = typeof(PlcAnalysisQueryTool).GetMethod(nameof(PlcAnalysisQueryTool.QueryHmiScreens))!
            .GetCustomAttributes(typeof(ModelContextProtocol.Server.McpServerToolAttribute), false)
            .Cast<ModelContextProtocol.Server.McpServerToolAttribute>().Single();
        Assert.Equal("query_hmi_screens", attribute.Name);
    }

    // --- mermaid: navigation graph visualization ---

    [Fact]
    public void Mermaid_Renders_Full_Navigation_Graph()
    {
        // Every source screen and every reachable target is a node.
        var outText = Q(AnalysisSamples.HmiSample(), "mermaid");
        Assert.Contains("```mermaid", outText);
        Assert.Contains("graph TD", outText);
        Assert.Contains("Main", outText);
        Assert.Contains("Operate", outText);
        Assert.Contains("-->", outText);
    }

    [Fact]
    public void Mermaid_Focused_Subtree_From_Root()
    {
        // BFS from the root — upstream screens are excluded.
        var outText = Q(new HmiExtraction
        {
            Summary = new HmiSummary { TotalScreens = 4 },
            Screens =
            {
                new ScreenResult { ScreenName = "Home", File = "h.rdf", ElementCount = 1 },
                new ScreenResult { ScreenName = "Setup", File = "s.rdf", ElementCount = 1 },
                new ScreenResult { ScreenName = "Tune", File = "t.rdf", ElementCount = 1 },
                new ScreenResult { ScreenName = "Diag", File = "d.rdf", ElementCount = 1 },
            },
            // Home -> Setup -> Tune; Diag is a sibling of Home (not reachable from Setup)
            NavigationMap = { ["Home"] = new List<string> { "Setup", "Diag" }, ["Setup"] = new List<string> { "Tune" }, ["Tune"] = new List<string>(), ["Diag"] = new List<string>() },
        }, "mermaid", "Setup");
        Assert.Contains("Setup", outText);
        Assert.Contains("Tune", outText);
        Assert.DoesNotContain("Home", outText);
        Assert.DoesNotContain("Diag", outText);
    }

    [Fact]
    public void Mermaid_Empty_Navigation_Is_Valid()
    {
        var extraction = new HmiExtraction
        {
            Summary = new HmiSummary { TotalScreens = 1 },
            Screens = { new ScreenResult { ScreenName = "Only", File = "o.rdf", ElementCount = 1 } },
        };
        var outText = Q(extraction, "mermaid");
        Assert.Contains("```mermaid", outText);
        Assert.Contains("Only", outText);
    }

    [Fact]
    public void Mermaid_Unknown_Root_Lists_Available()
    {
        var outText = Q(AnalysisSamples.HmiSample(), "mermaid", "Nope");
        Assert.Contains("not found", outText.ToLowerInvariant());
        Assert.Contains("Main", outText);
        Assert.Contains("Operate", outText);
    }

    // ------------------------------------------------------------ text pins

    [Fact]
    public void Pins_Summary()
    {
        Assert.Equal(
            "## HMI extraction summary\n" +
            "Screens: 2\n" +
            "Elements: 3 (1 with events, 2 tag bindings)\n" +
            "JS functions: 1\n" +
            "Unique PLC tags: 2\n" +
            "Navigation links: 2",
            Q(AnalysisSamples.HmiSample(), "summary"));
    }

    [Fact]
    public void Pins_Navigation()
    {
        Assert.Equal("## Screen navigation (screen -> targets)\n- Main -> Operate\n- Operate -> Main", Q(AnalysisSamples.HmiSample(), "navigation"));
        Assert.Equal("No navigation links recorded in this extraction.", Q(new HmiExtraction(), "navigation"));
    }

    [Fact]
    public void Pins_Screens()
    {
        Assert.Equal(
            "## Screens (2)\n" +
            "- Main: 2 elements, nav: Operate\n" +
            "- Operate: 1 elements, nav: Main",
            Q(AnalysisSamples.HmiSample(), "screens"));
        Assert.Equal("No screens in this extraction.", Q(new HmiExtraction(), "screens"));
    }

    [Fact]
    public void Pins_Screens_Lists_At_Most_Fifty()
    {
        var e = new HmiExtraction();
        for (var i = 1; i <= 60; i++)
        {
            e.Screens.Add(new ScreenResult { ScreenName = "S" + i, ElementCount = 1 });
        }

        var outText = Q(e, "screens");
        Assert.Equal(52, outText.Split('\n').Length);
        Assert.Contains("- S50: 1 elements", outText);
        Assert.DoesNotContain("- S51:", outText);
        Assert.Contains("...and 10 more screens", outText);
    }

    [Fact]
    public void Pins_Orphans()
    {
        var e = new HmiExtraction
        {
            Screens =
            {
                new ScreenResult { ScreenName = "Main", File = "s1.rdf", ElementCount = 1 },
                new ScreenResult { ScreenName = "Operate", File = "s2.rdf", ElementCount = 1 },
                new ScreenResult { ScreenName = "Ghost", File = "s3.rdf", ElementCount = 4 },
            },
            NavigationMap = { ["Main"] = new List<string> { "Operate" }, ["Operate"] = new List<string> { "Main" } },
        };
        // Main and Operate navigate to each other, so only Ghost has no inbound link.
        Assert.Equal(
            "## Orphan screens (no inbound navigation): 1\n" +
            "- Ghost (4 elements)\n" +
            "\n" +
            "(These are never the target of a navigation — one may be the start screen, the rest are genuinely unreachable.)",
            Q(e, "orphans"));
        // A screen that links out but is never linked to is an orphan too: Main here.
        var two = new HmiExtraction
        {
            Screens =
            {
                new ScreenResult { ScreenName = "Main", File = "s1.rdf", ElementCount = 2 },
                new ScreenResult { ScreenName = "Operate", File = "s2.rdf", ElementCount = 1 },
            },
            NavigationMap = { ["Main"] = new List<string> { "Operate" } },
        };
        Assert.Equal(
            "## Orphan screens (no inbound navigation): 1\n" +
            "- Main (2 elements)\n" +
            "\n" +
            "(These are never the target of a navigation — one may be the start screen, the rest are genuinely unreachable.)",
            Q(two, "orphans"));
        Assert.Equal("No orphan screens — every screen is reachable from another.", Q(AnalysisSamples.HmiSample(), "orphans"));
    }

    [Fact]
    public void Pins_Screen_Detail()
    {
        Assert.Equal(
            "## Screen: Main (screen_1.rdf)\n" +
            "**Elements:** 2\n" +
            "**Navigates to:** Operate\n" +
            "- **Button_Start** (button) — control_button (writes to PLC)\n" +
            "    - tag: Start_HMI -> Motor_Start (Bool)\n" +
            "    - event: OnClick -> Operate\n" +
            "- **IOField_Speed** (io_field) — output (reads from PLC)\n" +
            "    - tag: Speed_HMI -> Motor_Speed (Int)\n" +
            "**PLC tags referenced:** Motor_Start",
            Q(AnalysisSamples.HmiSample(), "screen", "Main"));

        Assert.Equal(
            "## Screen: Operate (screen_2.rdf)\n" +
            "**Elements:** 1\n" +
            "**Navigates to:** Main\n" +
            "- **Button_Back** (button) — navigation_button\n" +
            "    - event: OnClick -> Main",
            Q(AnalysisSamples.HmiSample(), "screen", "operate"));
    }

    [Fact]
    public void Pins_Screen_Detail_OnLoaded_Tags_And_Truncation()
    {
        var elements = Enumerable.Range(1, 52).Select(i => new ScreenElement
        {
            Name = "IO field_" + i,
            Type = "io_field",
            IoRole = "output (reads from PLC)",
            TagBindings = { new TagBinding { HmiTag = "T_" + i, PlcTag = "PLC_" + i, DataType = "Int" } },
            Events = { new ElementEvent { EventType = "OnChange", PlcTags = { "T_" + i } } },
        }).ToList();
        var e = new HmiExtraction
        {
            Screens =
            {
                new ScreenResult
                {
                    ScreenName = "Big",
                    File = "screen_9.rdf",
                    ElementCount = 52,
                    Elements = elements,
                    OnLoadedEvent = "  export async function Screen_OnLoaded() {\n  SetTagValue(\"X\", 1);\n}\n",
                },
            },
        };
        var outText = Q(e, "screen", "Big");
        var lines = outText.Split('\n');
        Assert.Equal("## Screen: Big (screen_9.rdf)", lines[0]);
        Assert.Equal("**Elements:** 52", lines[1]);
        Assert.Equal("**OnLoaded:**", lines[2]);
        Assert.Equal("```", lines[3]);
        Assert.Equal("export async function Screen_OnLoaded() {", lines[4]);
        Assert.Equal("```", lines[7]);
        Assert.Equal("- **IO field_1** (io_field) — output (reads from PLC)", lines[8]);
        Assert.Equal("    - tag: T_1 -> PLC_1 (Int)", lines[9]);
        Assert.Equal("    - event: OnChange tags: T_1", lines[10]);
        Assert.Equal("_...and 2 more elements_", lines[^1]);

        // An event without a type falls back to the function name; a binding without PLC tag to "?"
        var odd = new HmiExtraction
        {
            Screens =
            {
                new ScreenResult
                {
                    ScreenName = "Odd",
                    Elements = { new ScreenElement { Name = "Button_1", Type = "button", TagBindings = { new TagBinding { HmiTag = "H" } }, Events = { new ElementEvent { Function = "Button_1_OnUp" } } } },
                },
            },
        };
        Assert.Equal(
            "## Screen: Odd ()\n" +
            "**Elements:** 0\n" +
            "- **Button_1** (button)\n" +
            "    - tag: H -> ? ()\n" +
            "    - event: Button_1_OnUp",
            Q(odd, "screen", "Odd"));
    }

    [Fact]
    public void Pins_Screen_Detail_OnLoaded_Truncates_At_4000_Chars()
    {
        var e = new HmiExtraction
        {
            Screens = { new ScreenResult { ScreenName = "S", OnLoadedEvent = new string('y', 5000) } },
        };
        var outText = Q(e, "screen", "S");
        Assert.Contains(new string('y', 4000) + "\n... (truncated)\n```", outText);
    }

    [Fact]
    public void Pins_Tag()
    {
        Assert.Equal(
            "## HMI tag: Motor_Start\n" +
            "**Used in screens (1):** Main\n" +
            "**PLC tag:** \"Motor_Start\"\n" +
            "**Data type:** Bool\n" +
            "**Connection:** PLC_1",
            Q(AnalysisSamples.HmiSample(), "tag", "Motor_Start"));
        Assert.Equal("Tag 'Ghost' not found in plc_tag_index. Available (first 50): Motor_Speed, Motor_Start", Q(AnalysisSamples.HmiSample(), "tag", "Ghost"));
        Assert.Equal(
            "## HMI tag: T\n" +
            "**PLC tag:** P\n" +
            "- note: x",
            Q(new HmiExtraction { PlcTagIndex = { ["T"] = new HmiTagUsage { PlcTag = "P", Extra = { ["note"] = "x" } } } }, "tag", "T"));
    }

    [Fact]
    public void Pins_Mermaid()
    {
        Assert.Equal(
            "```mermaid\n" +
            "graph TD\n" +
            "    n0[\"Main\"]\n" +
            "    n1[\"Operate\"]\n" +
            "    n0 --> n1\n" +
            "    n1 --> n0\n" +
            "```",
            Q(AnalysisSamples.HmiSample(), "mermaid"));
        Assert.Equal("```mermaid\ngraph TD\n    n0[\"Only\"]\n```", Q(new HmiExtraction { Screens = { new ScreenResult { ScreenName = "Only" } } }, "mermaid"));
        Assert.Equal("Screen 'Nope' not found. Available screens (first 50): Main, Operate", Q(AnalysisSamples.HmiSample(), "mermaid", "Nope"));
    }

    [Fact]
    public void Pins_Errors()
    {
        Assert.Equal("Error: Unknown detail 'bogus'. Valid: summary, navigation, screens, screen, tag, orphans, mermaid.", Q(AnalysisSamples.HmiSample(), "bogus"));
        Assert.Equal("Error: detail 'screen' requires a screen or tag name (pass the 'name' argument).", Q(AnalysisSamples.HmiSample(), "screen", null));
        Assert.Equal("Screen 'Nope' not found. Available screens (first 50): Main, Operate", Q(AnalysisSamples.HmiSample(), "screen", "Nope"));
        Assert.Equal(
            "Error: No cached extraction for key 'hmi:none'. The cache expires after 30 minutes of inactivity — re-run extract_hmi_screens to refresh it.",
            PlcAnalysisQueryTool.QueryHmiScreens("hmi:none", "summary"));
        var plcKey = ExtractionCache.CacheResult("/tmp/plc-y", new PlcExtraction(), "plc");
        Assert.Equal(
            $"Error: cache_key '{plcKey}' holds a PLC extraction, not HMI. Use query_plc_blocks for block queries.",
            PlcAnalysisQueryTool.QueryHmiScreens(plcKey, "summary"));
    }
}
