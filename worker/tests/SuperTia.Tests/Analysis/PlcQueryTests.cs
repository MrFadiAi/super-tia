using SuperTia.McpServer.Analysis;
using SuperTia.McpServer.Tools;
using Xunit;

namespace SuperTia.Tests.Analysis;

/// <summary>
/// Port of the Python host's tests/test_query_plc.py (MIT): the pure formatter behind
/// query_plc_blocks. The containment cases are the Python ones; the *_Pins_* cases pin the
/// exact output texts of every detail (worker/docs/plc-analysis.md lists them).
/// </summary>
[Collection("Analysis extraction cache")]
public class PlcQueryTests
{
    private static string Q(PlcExtraction e, string detail, string? name = null) => PlcQuery.FormatPlcQuery(e, detail, name);

    // ------------------------------------------------------------ Python cases

    [Fact]
    public void Summary_Detail()
    {
        var outText = Q(AnalysisSamples.PlcSample(), "summary");
        Assert.Contains("Blocks: 2", outText);
        Assert.Contains("FC", outText);
        Assert.Contains("STL", outText);
    }

    [Fact]
    public void Call_Tree_Detail()
    {
        var outText = Q(AnalysisSamples.PlcSample(), "call_tree");
        Assert.Contains("OB1", outText);
        Assert.Contains("FC100", outText);
        Assert.Contains("->", outText);
    }

    [Fact]
    public void Block_Detail_Includes_Code_And_Interface()
    {
        var outText = Q(AnalysisSamples.PlcSample(), "block", "FC100");
        Assert.Contains("FC100", outText);
        Assert.Contains("A #Start", outText); // reconstructed code surfaced
        Assert.Contains("= #Run", outText);
    }

    [Fact]
    public void Block_Detail_Reconstructs_Code_From_Networks_When_Code_Empty()
    {
        // OB1 has no top-level code but a network with code -> must surface it.
        var outText = Q(AnalysisSamples.PlcSample(), "block", "OB1");
        Assert.Contains("CALL FC100", outText);
        Assert.Contains("IN:", outText); // interface section rendered
        Assert.Contains("Start", outText);
    }

    [Fact]
    public void Block_Detail_Case_Insensitive_Lookup()
    {
        var outText = Q(AnalysisSamples.PlcSample(), "block", "fc100");
        Assert.Contains("FC100", outText);
    }

    [Fact]
    public void Block_Detail_Unknown_Block_Lists_Available()
    {
        var outText = Q(AnalysisSamples.PlcSample(), "block", "FB999");
        Assert.Contains("not found", outText.ToLowerInvariant());
        Assert.Contains("OB1", outText); // suggestions
        Assert.Contains("FC100", outText);
    }

    [Fact]
    public void Calls_Detail()
    {
        var outText = Q(AnalysisSamples.PlcSample(), "calls", "OB1");
        Assert.Contains("FC100", outText);
    }

    [Fact]
    public void Callers_Detail()
    {
        var outText = Q(AnalysisSamples.PlcSample(), "callers", "FC100");
        Assert.Contains("OB1", outText);
    }

    [Fact]
    public void Callers_Detail_For_Top_Level_Block()
    {
        var outText = Q(AnalysisSamples.PlcSample(), "callers", "OB1");
        // OB1 is called by nobody (entry point)
        var lower = outText.ToLowerInvariant();
        Assert.Contains("nobody", lower);
        Assert.Contains("top-level", lower);
    }

    [Fact]
    public void Tag_Detail_Lists_Usage()
    {
        var outText = Q(AnalysisSamples.PlcSample(), "tag", "Motor_Start");
        Assert.Contains("OB1", outText);
        Assert.Contains("FC100", outText);
    }

    [Fact]
    public void Tag_Detail_Case_Insensitive()
    {
        var outText = Q(AnalysisSamples.PlcSample(), "tag", "motor_run");
        Assert.Contains("FC100", outText);
    }

    [Fact]
    public void Tag_Detail_Unknown_Lists_Available()
    {
        var outText = Q(AnalysisSamples.PlcSample(), "tag", "Nonexistent");
        Assert.Contains("not found", outText.ToLowerInvariant());
    }

    [Fact]
    public void Tag_Detail_Renders_Real_Parser_Shape()
    {
        // Regression: tag_xref[tag] = {plc_tag_address, data_type, used_in} must surface the
        // used_in block list + address + data type — not the metadata keys as blocks.
        var outText = Q(AnalysisSamples.PlcSample(), "tag", "Motor_Start");
        Assert.Contains("OB1", outText);
        Assert.Contains("FC100", outText);
        Assert.Contains("%I0.0", outText);
        Assert.Contains("Bool", outText);
        Assert.DoesNotContain("['OB1'", outText);
        Assert.DoesNotContain("used_in:", outText.ToLowerInvariant());
    }

    [Fact]
    public void Missing_Name_For_Name_Required_Detail()
    {
        var outText = Q(AnalysisSamples.PlcSample(), "block", null);
        Assert.Contains("Error", outText);
        Assert.Contains("name", outText.ToLowerInvariant());
    }

    [Fact]
    public void Invalid_Detail_Returns_Error()
    {
        var outText = Q(AnalysisSamples.PlcSample(), "bogus");
        Assert.Contains("Error", outText);
        Assert.Contains("block", outText); // lists valid options
    }

    [Fact]
    public void Never_Raises_On_Empty_Extraction()
    {
        var empty = new PlcExtraction();
        Assert.Contains("Blocks: 0", Q(empty, "summary"));
        Assert.Contains("No call tree", Q(empty, "call_tree"));
        Assert.Contains("not found", Q(empty, "block", "X").ToLowerInvariant());
    }

    // --- dead_code: unused FB/FC detection ---

    [Fact]
    public void Dead_Code_Lists_Unused_Fb_Fc_Only()
    {
        var outText = Q(AnalysisSamples.DeadCodeExtraction(), "dead_code");
        Assert.Contains("FC200", outText); // uncalled FC -> dead
        Assert.DoesNotContain("FC100", outText); // FC100 is called by OB1
        Assert.DoesNotContain("OB1", outText); // OB = entry point, excluded
        Assert.DoesNotContain("DB10", outText); // DB = data block, excluded
    }

    [Fact]
    public void Dead_Code_Reports_None_When_All_Used()
    {
        var extraction = new PlcExtraction
        {
            Blocks =
            {
                new BlockResult { BlockName = "OB1", BlockType = "OB", BlockNumber = "1" },
                new BlockResult { BlockName = "FC100", BlockType = "FC", BlockNumber = "100" },
            },
            CalledBy = { ["FC100"] = new List<string> { "OB1" } },
            CallTree = { ["OB1"] = new List<string> { "FC100" } },
        };
        Assert.Contains("No unused", Q(extraction, "dead_code"));
    }

    // --- search: free-text grep over cached PLC code ---

    [Fact]
    public void Search_Finds_Blocks_Containing_Pattern()
    {
        var outText = Q(AnalysisSamples.SearchExtraction(), "search", "= #Run");
        Assert.Contains("FC100", outText);
        Assert.Contains("= #Run", outText);
        Assert.DoesNotContain("FC200", outText);
    }

    [Fact]
    public void Search_Is_Case_Insensitive()
    {
        var outText = Q(AnalysisSamples.SearchExtraction(), "search", "speed");
        Assert.Contains("FC100", outText);
        Assert.Contains("FC200", outText);
    }

    [Fact]
    public void Search_No_Match_Message()
    {
        Assert.Contains("No blocks match", Q(AnalysisSamples.SearchExtraction(), "search", "ZZZNOMATCHZZZ"));
    }

    [Fact]
    public void Search_Requires_A_Term()
    {
        Assert.Contains("Error", Q(AnalysisSamples.SearchExtraction(), "search", null));
    }

    // --- path: call-chain tracing from an entry OB to a target ---

    [Fact]
    public void Path_Traces_Chain_From_Entry_To_Target()
    {
        var outText = Q(AnalysisSamples.PathExtraction(), "path", "FC30");
        Assert.Contains("OB1", outText);
        Assert.Contains("FC10", outText);
        Assert.Contains("FC20", outText);
        Assert.Contains("FC30", outText);
        Assert.Contains("->", outText);
        Assert.Contains("OB1 -> FC10 -> FC20 -> FC30", outText);
    }

    [Fact]
    public void Path_For_Entry_Block_Is_Just_Itself()
    {
        Assert.Contains("OB1", Q(AnalysisSamples.PathExtraction(), "path", "OB1"));
    }

    [Fact]
    public void Path_Unknown_Block_Lists_Available()
    {
        Assert.Contains("not found", Q(AnalysisSamples.PathExtraction(), "path", "FB999").ToLowerInvariant());
    }

    [Fact]
    public void Path_Cycle_Without_Entry_Terminates_Cleanly()
    {
        // A<->B call cycle with no OB entry must not hang; it returns a clean
        // 'no entry-point path' message (BFS visited-set bounds the walk).
        var extraction = new PlcExtraction
        {
            Blocks =
            {
                new BlockResult { BlockName = "A", BlockType = "FC", BlockNumber = "1" },
                new BlockResult { BlockName = "B", BlockType = "FC", BlockNumber = "2" },
            },
            CalledBy = { ["A"] = new List<string> { "B" }, ["B"] = new List<string> { "A" } },
            CallTree = { ["A"] = new List<string> { "B" }, ["B"] = new List<string> { "A" } },
        };
        Assert.Contains("No entry-point path", Q(extraction, "path", "A"));
    }

    [Fact]
    public void Path_Requires_A_Target()
    {
        Assert.Contains("Error", Q(AnalysisSamples.PathExtraction(), "path", null));
    }

    // --- mermaid: call-graph visualization ---

    [Fact]
    public void Mermaid_Renders_Full_Call_Graph()
    {
        var outText = Q(AnalysisSamples.PathExtraction(), "mermaid");
        Assert.Contains("```mermaid", outText);
        Assert.Contains("graph TD", outText);
        Assert.Contains("OB1", outText);
        Assert.Contains("FC30", outText);
        Assert.Contains("-->", outText);
    }

    [Fact]
    public void Mermaid_Focused_Subtree_From_Root()
    {
        var outText = Q(AnalysisSamples.PathExtraction(), "mermaid", "FC20");
        Assert.Contains("FC20", outText);
        Assert.Contains("FC30", outText);
        Assert.DoesNotContain("OB1", outText); // upstream blocks excluded
    }

    [Fact]
    public void Mermaid_Empty_Call_Tree_Is_Valid()
    {
        var extraction = new PlcExtraction { Blocks = { new BlockResult { BlockName = "OB1", BlockType = "OB", BlockNumber = "1" } } };
        Assert.Contains("```mermaid", Q(extraction, "mermaid"));
    }

    [Fact]
    public void Mermaid_Unknown_Root_Lists_Available()
    {
        Assert.Contains("not found", Q(AnalysisSamples.PathExtraction(), "mermaid", "FB999").ToLowerInvariant());
    }

    // --- End-to-end: the query_plc_blocks tool reading the real cache ---

    [Fact]
    public void Tool_Reads_Cached_Extraction()
    {
        var key = ExtractionCache.CacheResult("/tmp/blocks", AnalysisSamples.PlcSample(), "plc");
        var outText = PlcAnalysisQueryTool.QueryPlcBlocks(key, "summary");
        Assert.Contains("Blocks: 2", outText);
    }

    [Fact]
    public void Tool_Block_Detail_From_Cache()
    {
        var key = ExtractionCache.CacheResult("/tmp/blocks2", AnalysisSamples.PlcSample(), "plc");
        var outText = PlcAnalysisQueryTool.QueryPlcBlocks(key, "block", "FC100");
        Assert.Contains("FC100", outText);
        Assert.Contains("A #Start", outText);
    }

    [Fact]
    public void Tool_Missing_Cache_Key_Is_A_Clean_Error()
    {
        var outText = PlcAnalysisQueryTool.QueryPlcBlocks("plc:does-not-exist", "summary");
        Assert.Contains("Error", outText);
        Assert.Contains("No cached", outText);
    }

    [Fact]
    public void Tool_Rejects_Hmi_Extraction_In_Cache()
    {
        var key = ExtractionCache.CacheResult("/tmp/hmi", new HmiExtraction(), "hmi");
        var outText = PlcAnalysisQueryTool.QueryPlcBlocks(key, "summary");
        Assert.Contains("Error", outText);
        Assert.Contains("HMI", outText);
    }

    [Fact]
    public void Tool_Is_Registered()
    {
        // The follow-up tool must reach the agent: an MCP tool named query_plc_blocks.
        var attribute = typeof(PlcAnalysisQueryTool).GetMethod(nameof(PlcAnalysisQueryTool.QueryPlcBlocks))!
            .GetCustomAttributes(typeof(ModelContextProtocol.Server.McpServerToolAttribute), false)
            .Cast<ModelContextProtocol.Server.McpServerToolAttribute>().Single();
        Assert.Equal("query_plc_blocks", attribute.Name);
    }

    // --- cycles: call-graph cycle detection ---

    [Fact]
    public void Cycles_Detects_Mutual_Recursion()
    {
        // A<->B (A calls B, B calls A) is one mutually-recursive group.
        var outText = Q(AnalysisSamples.CyclicExtraction(new Dictionary<string, List<string>> { ["A"] = new() { "B" }, ["B"] = new() { "A" } }), "cycles");
        Assert.Contains("Call cycles", outText);
        Assert.Contains("A", outText);
        Assert.Contains("B", outText);
    }

    [Fact]
    public void Cycles_Detects_Three_Node_Cycle()
    {
        // A->B->C->A is one group of three.
        var outText = Q(AnalysisSamples.CyclicExtraction(new Dictionary<string, List<string>> { ["A"] = new() { "B" }, ["B"] = new() { "C" }, ["C"] = new() { "A" } }), "cycles");
        Assert.Contains("A", outText);
        Assert.Contains("B", outText);
        Assert.Contains("C", outText);
    }

    [Fact]
    public void Cycles_Detects_Self_Loop()
    {
        // A block that calls itself is self-recursive (not a multi-node group).
        var outText = Q(AnalysisSamples.CyclicExtraction(new Dictionary<string, List<string>> { ["A"] = new() { "A" } }), "cycles");
        Assert.Contains("Self-recursive", outText);
        Assert.Contains("A", outText);
    }

    [Fact]
    public void Cycles_Acyclic_Graph_Reports_None()
    {
        var outText = Q(AnalysisSamples.CyclicExtraction(new Dictionary<string, List<string>> { ["A"] = new() { "B" }, ["B"] = new() { "C" }, ["C"] = new() }), "cycles");
        Assert.Contains("No call cycles", outText);
    }

    [Fact]
    public void Cycles_Separates_Disjoint_Groups()
    {
        // Two disconnected cycles (A<->B and C<->D) yield two groups.
        var outText = Q(AnalysisSamples.CyclicExtraction(new Dictionary<string, List<string>>
        {
            ["A"] = new() { "B" }, ["B"] = new() { "A" }, ["C"] = new() { "D" }, ["D"] = new() { "C" },
        }), "cycles");
        Assert.Contains("2", outText);
    }

    [Fact]
    public void Cycles_Nested_Leaves_Acyclic_Blocks_Out()
    {
        // A->B, B<->C, B->D: only {B,C} is a cycle; A and D are NOT flagged.
        var acyclic = Q(AnalysisSamples.CyclicExtraction(new Dictionary<string, List<string>>
        {
            ["A"] = new() { "B" }, ["B"] = new() { "C", "D" }, ["C"] = new() { "B" }, ["D"] = new(),
        }), "cycles");
        Assert.Contains("B", acyclic);
        Assert.Contains("C", acyclic);
        Assert.DoesNotContain("A <->", acyclic);
        Assert.DoesNotContain("<-> A", acyclic);
        Assert.DoesNotContain("D <->", acyclic);
        Assert.DoesNotContain("<-> D", acyclic);
    }

    [Fact]
    public void Cycles_Empty_Extraction_Is_Acyclic()
    {
        Assert.Contains("No call cycles", Q(new PlcExtraction(), "cycles"));
    }

    // ------------------------------------------------------------ text pins

    [Fact]
    public void Pins_Summary()
    {
        Assert.Equal(
            "## PLC extraction summary\n" +
            "Blocks: 2 (0 FB, 1 FC, 1 OB, 0 DB, 0 IDB)\n" +
            "Languages: 0 SCL, 2 STL\n" +
            "Calls: 1 | Tag refs: 2 unique (3 total) | PLC tags loaded: 2",
            Q(AnalysisSamples.PlcSample(), "summary"));
    }

    [Fact]
    public void Pins_Call_Tree()
    {
        Assert.Equal("## Call tree (caller -> callees)\n- OB1 -> FC100", Q(AnalysisSamples.PlcSample(), "call_tree"));
    }

    [Fact]
    public void Pins_Call_Tree_With_Empty_Callee_List()
    {
        var e = new PlcExtraction { CallTree = { ["OB1"] = new List<string> { "FC1" }, ["FC1"] = new List<string>() } };
        Assert.Equal("## Call tree (caller -> callees)\n- FC1 -> (none)\n- OB1 -> FC1", Q(e, "call_tree"));
    }

    [Fact]
    public void Pins_Dead_Code()
    {
        Assert.Equal(
            "## Unused blocks (dead-code candidates): 1\n" +
            "- FC200 (FC 200, STL)\n" +
            "\n" +
            "(OBs are entry points and DBs/IDBs are data — both excluded.)",
            Q(AnalysisSamples.DeadCodeExtraction(), "dead_code"));
    }

    [Fact]
    public void Pins_Search()
    {
        Assert.Equal(
            "## Code search '= #Run': 1 block(s)\n" +
            "- **FC100** (FC 100)\n" +
            "    = #Run",
            Q(AnalysisSamples.SearchExtraction(), "search", "= #Run"));
        Assert.Equal("No blocks match 'ZZZNOMATCHZZZ'.", Q(AnalysisSamples.SearchExtraction(), "search", "ZZZNOMATCHZZZ"));
        Assert.Equal("Error: detail 'search' requires a search term (pass 'name').", Q(AnalysisSamples.SearchExtraction(), "search", "  "));
    }

    [Fact]
    public void Pins_Search_Shows_At_Most_Ten_Lines()
    {
        var code = string.Join("\n", Enumerable.Range(1, 12).Select(i => $"      L #Speed{i}"));
        var e = new PlcExtraction { Blocks = { new BlockResult { BlockName = "FC1", BlockType = "FC", BlockNumber = "1", Code = code } } };
        var outText = Q(e, "search", "speed");
        var lines = outText.Split('\n');
        Assert.Equal("## Code search 'speed': 1 block(s)", lines[0]);
        Assert.Equal("- **FC1** (FC 1)", lines[1]);
        Assert.Equal(12, lines.Length); // header + block line + 10 matching lines
        Assert.Equal("    L #Speed10", lines[^1]);
    }

    [Fact]
    public void Pins_Block_Detail()
    {
        // Python strips the block's code at both ends only, before the code fence (query.py _block_code)
        Assert.Equal(
            "## FC100 (FC 100, STL)\n" +
            "**Code:**\n" +
            "```\n" +
            "A #Start\n" +
            "      = #Run\n" +
            "```",
            Q(AnalysisSamples.PlcSample(), "block", "FC100"));

        Assert.Equal(
            "## OB1 (OB 1, STL)\n" +
            "**Interface:**\n" +
            "  IN:\n" +
            "    Start : Bool\n" +
            "**Code:**\n" +
            "```\n" +
            "CALL FC100\n" +
            "```\n" +
            "**Calls:** FC100",
            Q(AnalysisSamples.PlcSample(), "block", "OB1"));
    }

    [Fact]
    public void Pins_Block_Detail_With_Title_Comment_And_Network_Comments()
    {
        var e = new PlcExtraction
        {
            Blocks =
            {
                new BlockResult
                {
                    BlockName = "FB10",
                    BlockNumber = "10",
                    BlockType = "FB",
                    ProgrammingLanguage = "SCL",
                    BlockTitle = "Motor control",
                    Comment = "Drives one motor",
                    Networks =
                    {
                        new Network { Language = "SCL", Code = "#Run := #Start;", Title = "Init", Comment = "first network" },
                        new Network { Language = "SCL", Code = "", Title = "Empty" },
                    },
                    Interface = new BlockInterface
                    {
                        Inputs = { new InterfaceMember { Name = "Start", DataType = "Bool", Comment = "start push button" }, new InterfaceMember { Name = "Stop" } },
                        Statics = { new InterfaceMember { Name = "State", DataType = "Int" } },
                        Temps = { new InterfaceMember { Name = "tmp", DataType = "Int" } },
                    },
                },
            },
        };
        Assert.Equal(
            "## FB10 (FB 10, SCL)\n" +
            "**Title:** Motor control\n" +
            "**Comment:** Drives one motor\n" +
            "**Interface:**\n" +
            "  IN:\n" +
            "    Start : Bool  // start push button\n" +
            "    Stop\n" +
            "  STAT:\n" +
            "    State : Int\n" +
            "  TEMP:\n" +
            "    tmp : Int\n" +
            "**Code:**\n" +
            "```\n" +
            "// Network 1: Init\n" +
            "#Run := #Start;\n" +
            "\n" +
            "// Network 2: Empty\n" +
            "```",
            Q(e, "block", "FB10"));
    }

    [Fact]
    public void Pins_Block_Detail_Truncates_Code_At_8000_Chars()
    {
        var code = new string('x', 9000);
        var e = new PlcExtraction { Blocks = { new BlockResult { BlockName = "FC1", BlockType = "FC", BlockNumber = "1", ProgrammingLanguage = "STL", Code = code } } };
        var outText = Q(e, "block", "FC1");
        Assert.EndsWith("```\n" + new string('x', 8000) + "\n... (truncated)\n```", outText);
    }

    [Fact]
    public void Pins_Block_Detail_Without_Code_And_Not_Found()
    {
        var e = new PlcExtraction { Blocks = { new BlockResult { BlockName = "DB1", BlockType = "DB", BlockNumber = "1", ProgrammingLanguage = "DB" } } };
        Assert.Equal("## DB1 (DB 1, DB)\n**Code:** (none reconstructed)", Q(e, "block", "DB1"));
        Assert.Equal("Block 'FB999' not found. Available blocks (first 50): DB1", Q(e, "block", "FB999"));
        Assert.Equal("Block 'FB999' not found. Available blocks (first 50): none", Q(new PlcExtraction(), "block", "FB999"));
    }

    [Fact]
    public void Pins_Calls_And_Callers()
    {
        Assert.Equal("OB1 calls: FC100", Q(AnalysisSamples.PlcSample(), "calls", "OB1"));
        Assert.Equal("FC100 calls: (none)", Q(AnalysisSamples.PlcSample(), "calls", "FC100"));
        Assert.Equal("FC100 is called by: OB1", Q(AnalysisSamples.PlcSample(), "callers", "FC100"));
        Assert.Equal("OB1 is called by: (nobody / top-level)", Q(AnalysisSamples.PlcSample(), "callers", "OB1"));
    }

    [Fact]
    public void Pins_Tag()
    {
        Assert.Equal(
            "## Tag usage: Motor_Start\n" +
            "**Used in (2):** OB1, FC100\n" +
            "**Address:** %I0.0\n" +
            "**Data type:** Bool",
            Q(AnalysisSamples.PlcSample(), "tag", "Motor_Start"));
        // A case-insensitive hit is reported under the tag's own spelling (Python replaces target with the key)
        Assert.Equal(
            "## Tag usage: Motor_Run\n" +
            "**Used in (1):** FC100\n" +
            "**Address:** %Q0.0\n" +
            "**Data type:** Bool",
            Q(AnalysisSamples.PlcSample(), "tag", "motor_run"));
        Assert.Equal(
            "Tag 'Nonexistent' not found in tag_xref. Available (first 50): Motor_Run, Motor_Start - if you are after a hard-coded hardware identifier (an HW_LADDR-style literal), try list_system_constants to name it and search_code to find its uses.",
            Q(AnalysisSamples.PlcSample(), "tag", "Nonexistent"));
    }

    [Fact]
    public void Pins_Tag_Without_Address_And_With_Extras()
    {
        var e = new PlcExtraction
        {
            TagXref =
            {
                ["T"] = new TagUsage { DataType = "Bool", UsedIn = new List<string>(), Connection = "PLC_1", Extra = { ["note"] = "extra key" } },
            },
        };
        Assert.Equal(
            "## Tag usage: T\n" +
            "**Used in (0):** (none)\n" +
            "**Data type:** Bool\n" +
            "**Connection:** PLC_1\n" +
            "- note: extra key",
            Q(e, "tag", "T"));
    }

    [Fact]
    public void Pins_Path()
    {
        Assert.Equal("## Call path to FC30 (4 block(s))\nOB1 -> FC10 -> FC20 -> FC30", Q(AnalysisSamples.PathExtraction(), "path", "FC30"));
        Assert.Equal("## Call path to OB1 (1 block(s))\nOB1", Q(AnalysisSamples.PathExtraction(), "path", "OB1"));
        Assert.Equal("Block 'FB999' not found. Available blocks (first 50): OB1, FC10, FC20, FC30", Q(AnalysisSamples.PathExtraction(), "path", "FB999"));
        Assert.Equal("Error: detail 'path' requires a block or tag name (pass the 'name' argument).", Q(AnalysisSamples.PathExtraction(), "path", null));
    }

    [Fact]
    public void Pins_Path_Cycle()
    {
        var e = new PlcExtraction
        {
            Blocks = { new BlockResult { BlockName = "A", BlockType = "FC", BlockNumber = "1" }, new BlockResult { BlockName = "B", BlockType = "FC", BlockNumber = "2" } },
            CalledBy = { ["A"] = new List<string> { "B" }, ["B"] = new List<string> { "A" } },
        };
        Assert.Equal("No entry-point path to A found (cycle or no OB root).", Q(e, "path", "A"));
    }

    [Fact]
    public void Pins_Mermaid()
    {
        Assert.Equal(
            "```mermaid\n" +
            "graph TD\n" +
            "    n0[\"FC10\"]\n" +
            "    n1[\"FC20\"]\n" +
            "    n2[\"FC30\"]\n" +
            "    n3[\"OB1\"]\n" +
            "    n3 --> n0\n" +
            "    n0 --> n1\n" +
            "    n1 --> n2\n" +
            "```",
            Q(AnalysisSamples.PathExtraction(), "mermaid"));
        Assert.Equal(
            "```mermaid\n" +
            "graph TD\n" +
            "    n0[\"FC20\"]\n" +
            "    n1[\"FC30\"]\n" +
            "    n0 --> n1\n" +
            "```",
            Q(AnalysisSamples.PathExtraction(), "mermaid", "FC20"));
        Assert.Equal("```mermaid\ngraph TD\n    n0[\"OB1\"]\n```", Q(new PlcExtraction { Blocks = { new BlockResult { BlockName = "OB1", BlockType = "OB", BlockNumber = "1" } } }, "mermaid"));
        Assert.Equal("Block 'FB999' not found. Available blocks (first 50): OB1, FC10, FC20, FC30", Q(AnalysisSamples.PathExtraction(), "mermaid", "FB999"));
    }

    [Fact]
    public void Pins_Mermaid_Falls_Back_To_First_Five_Blocks_Without_OBs()
    {
        var e = new PlcExtraction
        {
            Blocks = Enumerable.Range(1, 7).Select(i => new BlockResult { BlockName = "FC" + i, BlockType = "FC", BlockNumber = i.ToString() }).ToList(),
            CallTree = { ["FC1"] = new List<string> { "FC7" } },
        };
        // starts = FC1..FC5 (n0..n4); FC7 is reached through FC1 (n5); FC6 is never reached
        Assert.Equal(
            "```mermaid\n" +
            "graph TD\n" +
            "    n0[\"FC1\"]\n" +
            "    n1[\"FC2\"]\n" +
            "    n2[\"FC3\"]\n" +
            "    n3[\"FC4\"]\n" +
            "    n4[\"FC5\"]\n" +
            "    n5[\"FC7\"]\n" +
            "    n0 --> n5\n" +
            "```",
            Q(e, "mermaid"));
    }

    [Fact]
    public void Pins_Cycles()
    {
        var e = AnalysisSamples.CyclicExtraction(new Dictionary<string, List<string>>
        {
            ["A"] = new() { "B" }, ["B"] = new() { "A" }, ["C"] = new() { "C" }, ["D"] = new() { "E" }, ["E"] = new() { "F" }, ["F"] = new() { "D" },
        });
        Assert.Equal(
            "## Call cycles (mutually-recursive block groups): 2\n" +
            "- A <-> B\n" +
            "- D <-> E <-> F\n" +
            "## Self-recursive blocks (call themselves): 1\n" +
            "C\n" +
            "\n" +
            "(Cyclic FB/FC calls are a PLC anti-pattern — they can cause scan-time issues or are rejected by the compiler. Review these.)",
            Q(e, "cycles"));
        Assert.Equal("No call cycles found — the call graph is acyclic (no mutual recursion).", Q(new PlcExtraction(), "cycles"));
    }

    [Fact]
    public void Pins_Cycles_Ignores_Unknown_Callees()
    {
        // A calls a library block that is not in the extraction: no phantom cycle / self loop
        var e = new PlcExtraction
        {
            Blocks = { new BlockResult { BlockName = "A", BlockType = "FC", BlockNumber = "1", Calls = { "A_COPY", "TAK" } } },
            CallTree = { ["A"] = new List<string> { "A_COPY", "TAK" } },
        };
        Assert.Equal("No call cycles found — the call graph is acyclic (no mutual recursion).", Q(e, "cycles"));
    }

    [Fact]
    public void Pins_Errors()
    {
        Assert.Equal(
            "Error: Unknown detail 'bogus'. Valid: block, calls, callers, tag, call_tree, summary, dead_code, search, path, mermaid, cycles.",
            Q(AnalysisSamples.PlcSample(), "bogus"));
        Assert.Equal("Error: detail 'block' requires a block or tag name (pass the 'name' argument).", Q(AnalysisSamples.PlcSample(), "BLOCK", " "));
        Assert.Equal(
            "Error: No cached extraction for key 'plc:none'. The cache expires after 30 minutes of inactivity — re-run extract_plc_blocks to refresh it.",
            PlcAnalysisQueryTool.QueryPlcBlocks("plc:none", "summary"));
        var hmiKey = ExtractionCache.CacheResult("/tmp/hmi-x", new HmiExtraction(), "hmi");
        Assert.Equal(
            $"Error: cache_key '{hmiKey}' holds an HMI extraction, not PLC. Use the HMI extraction tool for screen queries.",
            PlcAnalysisQueryTool.QueryPlcBlocks(hmiKey, "summary"));
    }

    [Fact]
    public void Tarjan_Deep_Graph_Does_Not_Overflow_The_Stack()
    {
        // Iterative Tarjan: a 50 000-node chain is fine.
        const int n = 50_000;
        var graph = new Dictionary<string, List<string>>(n);
        for (var i = 0; i < n; i++)
        {
            graph["N" + i] = i + 1 < n ? new List<string> { "N" + (i + 1) } : new List<string>();
        }

        var sccs = PlcQuery.TarjanScc(graph);
        Assert.Equal(n, sccs.Count);
        Assert.All(sccs, s => Assert.Single(s));
    }
}
