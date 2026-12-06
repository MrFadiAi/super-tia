using SuperTia.McpServer.Analysis;
using SuperTia.McpServer.Tools;
using Xunit;

namespace SuperTia.Tests.Analysis;

/// <summary>
/// Port of the Python host's tests/test_trace_tag.py (MIT): the combined PLC↔HMI tag trace, with
/// fabricated extractions in the real parser shapes, plus the exact text of trace_tag.
/// </summary>
[Collection("Analysis extraction cache")]
public class TraceTagTests
{
    [Fact]
    public void Trace_Tag_Reports_Both_Plc_And_Hmi_Usage()
    {
        var outText = Trace.FormatTagTrace(AnalysisSamples.TracePlc(), AnalysisSamples.TraceHmi(), "Motor_Start");
        // PLC side
        Assert.Contains("PLC usage", outText);
        Assert.Contains("OB1", outText);
        Assert.Contains("FC100", outText);
        Assert.Contains("%I0.0", outText);
        // HMI side
        Assert.Contains("HMI usage", outText);
        Assert.Contains("Main", outText);
        Assert.Contains("Operate", outText);
        Assert.Contains("PLC_1", outText);
    }

    [Fact]
    public void Trace_Tag_Case_Insensitive()
    {
        var outText = Trace.FormatTagTrace(AnalysisSamples.TracePlc(), AnalysisSamples.TraceHmi(), "motor_start");
        Assert.Contains("OB1", outText);
        Assert.Contains("Main", outText);
    }

    [Fact]
    public void Trace_Tag_Missing_On_Hmi_Side()
    {
        var outText = Trace.FormatTagTrace(AnalysisSamples.TracePlc(), new HmiExtraction(), "Motor_Start");
        Assert.Contains("PLC usage", outText);
        Assert.Contains("OB1", outText); // PLC side still shown
        Assert.Contains("not found", outText.ToLowerInvariant()); // HMI side reports not found
    }

    [Fact]
    public void Trace_Tag_Missing_On_Both_Sides()
    {
        var outText = Trace.FormatTagTrace(new PlcExtraction(), new HmiExtraction(), "Ghost");
        Assert.Contains("not found", outText.ToLowerInvariant());
    }

    // --- tool e2e ---

    [Fact]
    public void Tool_Reads_Both_Caches()
    {
        var plcKey = ExtractionCache.CacheResult("/tmp/plc-t", AnalysisSamples.TracePlc(), "plc");
        var hmiKey = ExtractionCache.CacheResult("/tmp/hmi-t", AnalysisSamples.TraceHmi(), "hmi");
        var outText = PlcAnalysisTraceTool.TraceTag(plcKey, hmiKey, "Motor_Start");
        Assert.Contains("OB1", outText);
        Assert.Contains("Main", outText);
    }

    [Fact]
    public void Tool_Missing_Plc_Key_Is_Clean_Error()
    {
        var hmiKey = ExtractionCache.CacheResult("/tmp/hmi-t2", AnalysisSamples.TraceHmi(), "hmi");
        var outText = PlcAnalysisTraceTool.TraceTag("plc:nope", hmiKey, "Motor_Start");
        Assert.Contains("Error", outText);
    }

    [Fact]
    public void Tool_Is_Registered()
    {
        var attribute = typeof(PlcAnalysisTraceTool).GetMethod(nameof(PlcAnalysisTraceTool.TraceTag))!
            .GetCustomAttributes(typeof(ModelContextProtocol.Server.McpServerToolAttribute), false)
            .Cast<ModelContextProtocol.Server.McpServerToolAttribute>().Single();
        Assert.Equal("trace_tag", attribute.Name);
    }

    // ------------------------------------------------------------ text pins

    [Fact]
    public void Pins_Trace_Text()
    {
        Assert.Equal(
            "## Tag trace: Motor_Start\n" +
            "**PLC usage:**\n" +
            "  Used in blocks (2): OB1, FC100\n" +
            "  Address: %I0.0\n" +
            "  Data type: Bool\n" +
            "**HMI usage:**\n" +
            "  Used in screens (2): Main, Operate\n" +
            "  PLC tag: \"Motor_Start\"\n" +
            "  Data type: Bool\n" +
            "  Connection: PLC_1",
            Trace.FormatTagTrace(AnalysisSamples.TracePlc(), AnalysisSamples.TraceHmi(), " Motor_Start "));
        Assert.Equal(
            "## Tag trace: Ghost\n" +
            "**PLC usage:**\n" +
            "  Tag 'Ghost' not found in PLC tag_xref.\n" +
            "**HMI usage:**\n" +
            "  Tag 'Ghost' not found in HMI plc_tag_index.",
            Trace.FormatTagTrace(AnalysisSamples.TracePlc(), AnalysisSamples.TraceHmi(), "Ghost"));
        Assert.Equal(
            "## Tag trace: Motor_Start\n" +
            "**PLC usage:**\n" +
            "  Used in blocks (2): OB1, FC100\n" +
            "  Address: %I0.0\n" +
            "  Data type: Bool\n" +
            "**HMI usage:**\n" +
            "  Tag 'Motor_Start' not found in HMI plc_tag_index.",
            Trace.FormatTagTrace(AnalysisSamples.TracePlc(), new HmiExtraction(), "Motor_Start"));
    }

    [Fact]
    public void Pins_Tool_Errors()
    {
        var hmiKey = ExtractionCache.CacheResult("/tmp/hmi-t3", AnalysisSamples.TraceHmi(), "hmi");
        var plcKey = ExtractionCache.CacheResult("/tmp/plc-t3", AnalysisSamples.TracePlc(), "plc");
        Assert.Equal("Error: No cached PLC extraction for key 'plc:nope' (idle over 30 min - cache hits refresh them; re-run extract_plc_blocks).", PlcAnalysisTraceTool.TraceTag("plc:nope", hmiKey, "T"));
        Assert.Equal("Error: No cached HMI extraction for key 'hmi:nope' (idle over 30 min - cache hits refresh them; re-run extract_hmi_screens).", PlcAnalysisTraceTool.TraceTag(plcKey, "hmi:nope", "T"));
        Assert.Equal($"Error: '{hmiKey}' is not a PLC extraction.", PlcAnalysisTraceTool.TraceTag(hmiKey, hmiKey, "T"));
        Assert.Equal($"Error: '{plcKey}' is not an HMI extraction.", PlcAnalysisTraceTool.TraceTag(plcKey, plcKey, "T"));
        Assert.Equal($"Error: '{hmiKey}' is not a PLC extraction.", PlcAnalysisTraceTool.CoverageGap(hmiKey, hmiKey));
    }
}

/// <summary>
/// Port of the Python host's tests/test_coverage_gap.py (MIT): commissioning gap analysis between
/// a PLC and an HMI extraction, plus the exact text of coverage_gap.
/// </summary>
[Collection("Analysis extraction cache")]
public class CoverageGapTests
{
    [Fact]
    public void Coverage_Gap_Classifies_Bound_Plc_Only_Hmi_Only()
    {
        var plc = AnalysisSamples.CoveragePlc("A", "B", "C"); // PLC has A,B,C
        var hmi = AnalysisSamples.CoverageHmi("B", "C", "D"); // HMI binds B,C (and references D)

        var outText = Trace.FormatCoverageGap(plc, hmi);
        // bound (in both)
        Assert.Contains("Bound (in both): 2", outText);
        // PLC-only = A (no HMI binding -> not surfaced to operator)
        Assert.Contains("PLC-only", outText);
        Assert.Contains("1", outText);
        Assert.Contains("A", outText);
        // HMI-only = D (no PLC usage -> stale reference)
        Assert.Contains("HMI-only", outText);
        Assert.Contains("D", outText);
    }

    [Fact]
    public void Coverage_Gap_All_Bound()
    {
        var outText = Trace.FormatCoverageGap(AnalysisSamples.CoveragePlc("X", "Y"), AnalysisSamples.CoverageHmi("X", "Y"));
        Assert.Contains("Bound (in both): 2", outText);
        Assert.Contains("PLC-only", outText);
        Assert.Contains("0", outText);
        Assert.Contains("HMI-only", outText);
    }

    [Fact]
    public void Coverage_Gap_Empty_Extractions()
    {
        var outText = Trace.FormatCoverageGap(new PlcExtraction(), new HmiExtraction());
        Assert.Contains("Bound (in both): 0", outText);
    }

    // --- tool e2e ---

    [Fact]
    public void Tool_Reads_Both_Caches()
    {
        var plcKey = ExtractionCache.CacheResult("/tmp/plc-c", AnalysisSamples.CoveragePlc("A", "B"), "plc");
        var hmiKey = ExtractionCache.CacheResult("/tmp/hmi-c", AnalysisSamples.CoverageHmi("B", "C"), "hmi");
        var outText = PlcAnalysisTraceTool.CoverageGap(plcKey, hmiKey);
        Assert.Contains("A", outText); // PLC-only
        Assert.Contains("C", outText); // HMI-only
        Assert.Contains("B", outText); // bound
    }

    [Fact]
    public void Tool_Missing_Cache_Key_Is_Clean_Error()
    {
        var hmiKey = ExtractionCache.CacheResult("/tmp/hmi-c2", AnalysisSamples.CoverageHmi("B"), "hmi");
        var outText = PlcAnalysisTraceTool.CoverageGap("plc:nope", hmiKey);
        Assert.Contains("Error", outText);
    }

    [Fact]
    public void Tool_Is_Registered()
    {
        var attribute = typeof(PlcAnalysisTraceTool).GetMethod(nameof(PlcAnalysisTraceTool.CoverageGap))!
            .GetCustomAttributes(typeof(ModelContextProtocol.Server.McpServerToolAttribute), false)
            .Cast<ModelContextProtocol.Server.McpServerToolAttribute>().Single();
        Assert.Equal("coverage_gap", attribute.Name);
    }

    // ------------------------------------------------------------ text pins

    [Fact]
    public void Pins_Coverage_Text()
    {
        var outText = Trace.FormatCoverageGap(AnalysisSamples.CoveragePlc("A", "B", "C"), AnalysisSamples.CoverageHmi("B", "C", "D"));
        Assert.Equal(
            "## PLC↔HMI tag coverage\n" +
            "Bound (in both): 2\n" +
            "  B, C\n" +
            "PLC-only — no HMI binding (not surfaced to operator): 1\n" +
            "  A\n" +
            "HMI-only — no PLC usage (possible stale HMI reference): 1\n" +
            "  D",
            outText);

        Assert.Equal(
            "## PLC↔HMI tag coverage\n" +
            "Bound (in both): 0\n" +
            "PLC-only — no HMI binding (not surfaced to operator): 0\n" +
            "HMI-only — no PLC usage (possible stale HMI reference): 0",
            Trace.FormatCoverageGap(new PlcExtraction(), new HmiExtraction()));
    }

    [Fact]
    public void Pins_Coverage_Ellipsis_After_Fifty_Names()
    {
        var plc = AnalysisSamples.CoveragePlc(Enumerable.Range(0, 53).Select(i => "T" + i).ToArray());
        var outText = Trace.FormatCoverageGap(plc, new HmiExtraction());
        var lines = outText.Split('\n');
        Assert.Equal(5, lines.Length); // title, bound, PLC-only count + names, HMI-only count
        Assert.Equal("Bound (in both): 0", lines[1]);
        Assert.Equal("PLC-only — no HMI binding (not surfaced to operator): 53", lines[2]);
        Assert.EndsWith("  … (+3 more)", lines[3]);
        Assert.Contains("T52", lines[3]); // 53 names sorted by code point: T0, T1, T10, ... — the first 50 reach T52
        Assert.Equal("HMI-only — no PLC usage (possible stale HMI reference): 0", lines[4]);
    }
}
