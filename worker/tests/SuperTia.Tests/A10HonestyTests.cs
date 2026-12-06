using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using SuperTia.Contracts;
using SuperTia.McpServer.Analysis;
using SuperTia.McpServer.Worker;
using SuperTia.Openness.Openness;
using Xunit;

namespace SuperTia.Tests;

/// <summary>A10 honesty-sweep pure tests: silent empties fail loudly, truncation is marked,
/// coverage notices lead the payload.</summary>
public class A10HonestyTests
{
    // --- site 2: unknown-PLC guard ---

    [Fact]
    public void Filter_guard_passes_through_null_and_matches()
    {
        var candidates = new List<(string?, string?)> { ("PLF_01A_PLC", "PLF_01A_PLC"), ("PLF_02A_PLC", "PLF_02A_PLC") };
        PlcNameMatcher.EnsureFilterResolves(null, candidates);
        PlcNameMatcher.EnsureFilterResolves("  ", candidates);
        PlcNameMatcher.EnsureFilterResolves("plf_01a_plc", candidates);
    }

    [Fact]
    public void Filter_guard_throws_not_found_listing_available()
    {
        var candidates = new List<(string?, string?)> { ("PLF_01A_PLC", "PLF_01A_PLC") };
        var ex = Assert.Throws<InvalidOperationException>(() =>
            PlcNameMatcher.EnsureFilterResolves("GHOST_PLC", candidates));
        Assert.Contains("GHOST_PLC", ex.Message);
        Assert.Contains("Available PLCs", ex.Message);
    }

    // --- site 3: maxSources validator ---

    [Theory]
    [InlineData(null, true)]
    [InlineData(1, true)]
    [InlineData(30, true)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    public void MaxSources_validator(int? value, bool ok)
    {
        Assert.Equal(ok, CrossReferenceArgs.TryValidateMaxSources(value, out var error));
        if (!ok)
        {
            Assert.Contains("at least 1", error);
        }
    }

    // --- site 1: empty-interface note ---

    [Fact]
    public void Empty_sections_note_names_block_and_checks()
    {
        var note = BlockInterfaceNotes.EmptySectionsNote("OB1", "OB");
        Assert.Contains("OB1", note);
        Assert.Contains("no interface sections", note);
        Assert.Contains("list_blocks", note);
    }

    // --- site 6: screen not-found message ---

    [Fact]
    public void Screen_not_found_caps_the_available_list()
    {
        var names = Enumerable.Range(1, 40).Select(i => "Screen_" + i).ToList();
        var message = HmiScreenGate.BuildScreenNotFoundMessage("GHOST", "PANEL", names);
        Assert.Contains("GHOST", message);
        Assert.Contains("showing 15 of 40", message);
        Assert.DoesNotContain("Screen_40", message);
    }

    [Fact]
    public void Screen_not_found_without_screens_is_clear()
    {
        var message = HmiScreenGate.BuildScreenNotFoundMessage("GHOST", "PANEL", new List<string>());
        Assert.Contains("The device has no screens.", message);
    }

    // --- site 7: search truncation flags round-trip ---

    [Fact]
    public void Search_truncated_flags_round_trip()
    {
        var search = new CodeSearchResultInfo { Truncated = true, MatchCount = 200 };
        var round = JsonSerializer.Deserialize<CodeSearchResultInfo>(JsonSerializer.Serialize(search));
        Assert.True(round!.Truncated);
        Assert.False(new CodeSearchResultInfo().Truncated);

        var usage = new TagUsageResultInfo { Truncated = true, ReferenceCount = 200 };
        var round2 = JsonSerializer.Deserialize<TagUsageResultInfo>(JsonSerializer.Serialize(usage));
        Assert.True(round2!.Truncated);
    }

    // --- site 5: xref notices lead the payload ---

    [Fact]
    public void Xref_notices_serialize_first_and_truncated_round_trips()
    {
        var report = new CrossReferenceReport { Truncated = true };
        report.Notices.Add("PLF_01A_PLC: The answer stops at the source cap.");
        var json = JsonSerializer.Serialize(report);
        var noticesIndex = json.IndexOf("\"Notices\"");
        var plcsIndex = json.IndexOf("\"Plcs\"");
        Assert.True(noticesIndex >= 0 && plcsIndex > noticesIndex, "Notices must serialize before Plcs");

        var round = JsonSerializer.Deserialize<CrossReferenceReport>(json);
        Assert.True(round!.Truncated);
        Assert.Single(round.Notices);

        var plc = new PlcCrossReferenceInfo { Truncated = true };
        var round2 = JsonSerializer.Deserialize<PlcCrossReferenceInfo>(JsonSerializer.Serialize(plc));
        Assert.True(round2!.Truncated);
    }

    // --- site 4: analysis list markers ---

    [Fact]
    public void Screens_list_marks_the_cap()
    {
        var extraction = new HmiExtraction { SourceProject = "proj" };
        for (var i = 1; i <= 55; i++)
        {
            extraction.Screens.Add(new ScreenResult { ScreenName = "S" + i, File = "f" + i + ".rdf", ElementCount = 1 });
        }
        var text = HmiQuery.FormatHmiQuery(extraction, "screens");
        Assert.Contains("## Screens (55)", text);
        Assert.Contains("...and 5 more screens", text);
    }

    [Fact]
    public void Interface_members_mark_the_cap()
    {
        var extraction = new PlcExtraction { SourcePath = "/proj/blocks" };
        var block = new BlockResult { BlockName = "FB55", BlockType = "FB" };
        for (var i = 1; i <= 55; i++)
        {
            block.Interface.Inputs.Add(new InterfaceMember { Name = "In" + i, DataType = "Bool" });
        }
        extraction.Blocks.Add(block);
        var text = PlcQuery.FormatPlcQuery(extraction, "block", "FB55");
        Assert.Contains("more members", text);
    }
}
