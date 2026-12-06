using SuperTia.Contracts;
using SuperTia.McpServer.Analysis;
using SuperTia.McpServer.Tools;
using SuperTia.McpServer.Worker;
using Xunit;

namespace SuperTia.Tests.Analysis;

/// <summary>
/// The extract tools on their offline sources (a folder of exported XML; a project folder with
/// compiled HMI screens): validation errors, the summary texts with their cache keys, and the
/// cached result being readable by the query tools. No TIA Portal contact — the live sources
/// (plcName / deviceName) are covered by the BuildLiveExtraction / FromLiveDevices tests.
/// </summary>
[Collection("Analysis extraction cache")]
public class ExtractToolTests
{
    private static OpennessWorkerClient WorkerClient() => new(new ProjectSessionBinding(null));

    [Fact]
    public async Task Extract_Plc_Blocks_From_A_Folder_Summaries_And_Caches()
    {
        using var tmp = new TempDir();
        var blocks = tmp.Dir("DATA_Program blocks");
        System.IO.File.WriteAllText(System.IO.Path.Combine(blocks, "OB1.xml"),
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><Document><SW.Blocks.OB ID=\"0\"><AttributeList><Name>OB1</Name><Number>1</Number><ProgrammingLanguage>STL</ProgrammingLanguage></AttributeList>"
            + "<ObjectList><SW.Blocks.CompileUnit ID=\"0\"><AttributeList><NetworkSource><StatementList xmlns=\"http://www.siemens.com/automation/Openness/SW/NetworkSource/StatementList/v4\">"
            + "<StlStatement><StlToken Text=\"CALL\"/><Access Scope=\"Call\"><CallInfo Name=\"FC100\" BlockType=\"FC\"/></Access></StlStatement>"
            + "</StatementList></NetworkSource></AttributeList></SW.Blocks.CompileUnit></ObjectList></SW.Blocks.OB></Document>");
        System.IO.File.WriteAllText(System.IO.Path.Combine(blocks, "FC100.xml"),
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><Document><SW.Blocks.FC ID=\"0\"><AttributeList><Name>FC100</Name><Number>100</Number><ProgrammingLanguage>SCL</ProgrammingLanguage></AttributeList>"
            + "<ObjectList><SW.Blocks.CompileUnit ID=\"0\"><AttributeList><NetworkSource><StructuredText xmlns=\"http://www.siemens.com/automation/Openness/SW/NetworkSource/StructuredText/v3\">"
            + "<Access Scope=\"GlobalVariable\"><Symbol><Component Name=\"Motor_Speed\"/></Symbol></Access><Token Text=\" := \"/><Token Text=\"1\"/><Token Text=\";\"/>"
            + "</StructuredText></NetworkSource></AttributeList></SW.Blocks.CompileUnit></ObjectList></SW.Blocks.FC></Document>");

        var outText = await PlcAnalysisExtractTool.ExtractPlcBlocks(WorkerClient(), blocksPath: blocks);
        var cacheKey = ExtractionCache.CacheKey(blocks, "plc");
        Assert.StartsWith("plc:", cacheKey);
        Assert.Equal(
            "## PLC Block Extraction: DATA_Program blocks\n" +
            "\n" +
            "**Blocks found:** 2 (0 FB, 1 FC, 1 OB, 0 DB, 0 IDB)\n" +
            "**Languages:** 1 SCL, 1 STL\n" +
            "**PLC tags loaded:** 0\n" +
            "**Tag references:** 1 unique tags across all blocks\n" +
            "**Block calls:** 1 calls between blocks\n" +
            $"**Cache key:** `{cacheKey}` (reference this for follow-up queries)\n" +
            "\n" +
            "| Block | Type | # | Lang | Interface | Calls | Tags |\n" +
            "|-------|------|---|------|-----------|-------|------|\n" +
            // Rows follow the block files' alphabetical order (FC100.xml before OB1.xml), like Python's sorted()
            "| FC100 | FC | 100 | SCL | 0 | 0 | 1 |\n" +
            "| OB1 | OB | 1 | STL | 0 | 1 | 0 |\n" +
            "\n" +
            "Ask follow-up questions about any block, tag, or call relationship. For example: 'Show me the code of FC102', 'Which blocks use tag Motor_Speed?', or 'Draw the call tree starting from OB1'.",
            outText);

        // the cached extraction answers the follow-up queries
        Assert.Equal("## PLC extraction summary\nBlocks: 2 (0 FB, 1 FC, 1 OB, 0 DB, 0 IDB)\nLanguages: 1 SCL, 1 STL\nCalls: 1 | Tag refs: 1 unique (1 total) | PLC tags loaded: 0",
            PlcAnalysisQueryTool.QueryPlcBlocks(cacheKey, "summary"));
        Assert.Equal("## Tag usage: Motor_Speed\n**Used in (1):** FC100\n**Address:** (not in tag table)\n**Data type:** ?",
            PlcAnalysisQueryTool.QueryPlcBlocks(cacheKey, "tag", "Motor_Speed"));
        // The call tree lists every block, sorted by name; a block without calls shows (none)
        Assert.Equal("## Call tree (caller -> callees)\n- FC100 -> (none)\n- OB1 -> FC100", PlcAnalysisQueryTool.QueryPlcBlocks(cacheKey, "call_tree"));
    }

    [Fact]
    public async Task Extract_Plc_Blocks_Validation_Errors()
    {
        var client = WorkerClient();
        Assert.Equal("Error: Directory not found: Z:\\nope\\blocks", await PlcAnalysisExtractTool.ExtractPlcBlocks(client, blocksPath: "Z:\\nope\\blocks"));
        Assert.Equal("Error: extract_plc_blocks needs blocksPath (a folder of exported Openness XML) or plcName (a PLC of the open project).", await PlcAnalysisExtractTool.ExtractPlcBlocks(client));
    }

    [Fact]
    public async Task Extract_Hmi_Screens_From_A_Project_Folder_Summaries_And_Caches()
    {
        using var tmp = new TempDir();
        var project = tmp.Dir("Plant");
        var rdf = new byte[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 }
            .Concat(System.Text.Encoding.ASCII.GetBytes("\0START_SCHERM\0\0Button_Start\0"))
            .Concat(System.Text.Encoding.UTF8.GetBytes("\0export async function Button_Start_OnClick() {\n  SetTagValue(\"Motor_Start\", 1);\n  ChangeScreen(\"OPERATE\");\n}\0"))
            .ToArray();
        var file = System.IO.Path.Combine(project, "IM", "HMI", "I", "7", "Saved", "screens", "screen_1.rdf");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        System.IO.File.WriteAllBytes(file, rdf);
        System.IO.File.WriteAllText(System.IO.Path.Combine(project, "IM", "HMI", "I", "7", "Saved", "DownloadTask.xml"),
            "<DownloadTask RtProjectFolderName=\"HMI_1\" DeviceType=\"TP700\" CreationTime=\"2024-01-01\" />");

        var outText = await PlcAnalysisExtractTool.ExtractHmiScreens(WorkerClient(), projectPath: project);
        var cacheKey = ExtractionCache.CacheKey(project, "hmi");
        Assert.Equal(
            "## HMI Screen Extraction: Plant\n" +
            "\n" +
            "**Device:** HMI_1\n" +
            "**Screens found:** 1\n" +
            "**Total elements:** 1 (1 with JS events)\n" +
            "**Tag bindings:** 1 (1 unique PLC tags)\n" +
            "**JS functions:** 1\n" +
            "**Navigation links:** 1\n" +
            $"**Cache key:** `{cacheKey}` (reference this for follow-up queries)\n" +
            "\n" +
            "| Screen | Elements | Tags | JS | Nav |\n" +
            "|--------|----------|------|----|-----|\n" +
            "| START_SCHERM | 1 | 1 | 1 | 1 |\n" +
            "\n" +
            "**Navigation map:**\n" +
            "- START_SCHERM → OPERATE\n" +
            "\n" +
            "Ask follow-up questions about any screen, element, or tag binding. For example: 'Show me the elements on START_SCHERM', 'Which screens use Motor_Speed tag?', or 'List all navigation buttons on the main screen'.",
            outText);

        Assert.Equal("## Screen navigation (screen -> targets)\n- START_SCHERM -> OPERATE", PlcAnalysisQueryTool.QueryHmiScreens(cacheKey, "navigation"));
        Assert.Equal("## Orphan screens (no inbound navigation): 1\n- START_SCHERM (1 elements)\n\n(These are never the target of a navigation — one may be the start screen, the rest are genuinely unreachable.)", PlcAnalysisQueryTool.QueryHmiScreens(cacheKey, "orphans"));
    }

    [Fact]
    public async Task Extract_Hmi_Screens_Accepts_The_Project_File_And_Keys_The_Given_String()
    {
        using var tmp = new TempDir();
        var project = tmp.Dir("Plant2");
        var projectFile = tmp.File(System.IO.Path.Combine("Plant2", "Plant2.ap18"), "x");
        var file = System.IO.Path.Combine(project, "IM", "HMI", "I", "1", "Saved", "screens", "screen_1.rdf");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        System.IO.File.WriteAllBytes(file, new byte[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 });

        var outText = await PlcAnalysisExtractTool.ExtractHmiScreens(WorkerClient(), projectPath: projectFile, instanceId: 1);
        // The key derives from the normalized project directory, so spelling variants of the same
        // folder share one cache entry instead of colliding as distinct opaque keys.
        var expectedKey = ExtractionCache.CacheKey(System.IO.Path.GetFullPath(System.IO.Path.GetDirectoryName(projectFile)!), "hmi");
        Assert.Contains("**Cache key:** `" + expectedKey + "`", outText);
        Assert.StartsWith("## HMI Screen Extraction: Plant2.ap18\n", outText);
        Assert.Contains("| UNKNOWN | 0 | 0 | 0 | 0 |", outText);
    }

    [Fact]
    public async Task Extract_Hmi_Screens_Validation_Errors()
    {
        var client = WorkerClient();
        Assert.Equal("Error: Directory not found: Z:\\nope", await PlcAnalysisExtractTool.ExtractHmiScreens(client, projectPath: "Z:\\nope"));
        Assert.Equal(
            "Error: extract_hmi_screens needs projectPath (a project folder or file with compiled HMI screens) or deviceName (an HMI device of the open project).",
            await PlcAnalysisExtractTool.ExtractHmiScreens(client));
    }

    [Fact]
    public void Tools_Are_Registered_With_The_Python_Names()
    {
        var expected = new[] { "extract_plc_blocks", "extract_hmi_screens", "query_plc_blocks", "query_hmi_screens", "list_extraction_cache", "trace_tag", "coverage_gap" };
        var names = typeof(PlcAnalysisExtractTool).Assembly.GetTypes()
            .Where(t => t.Namespace == "SuperTia.McpServer.Tools" && t.Name.StartsWith("PlcAnalysis", StringComparison.Ordinal))
            .SelectMany(t => t.GetMethods())
            .Select(m => m.GetCustomAttributes(typeof(ModelContextProtocol.Server.McpServerToolAttribute), false)
                .Cast<ModelContextProtocol.Server.McpServerToolAttribute>().FirstOrDefault()?.Name)
            .Where(n => n is not null)
            .Select(n => n!)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();
        Assert.Equal(expected.OrderBy(n => n, StringComparer.Ordinal).ToList(), names);
    }
}
