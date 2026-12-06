using System;
using System.Threading.Tasks;
using SuperTia.Contracts;
using SuperTia.McpServer.Safety;
using SuperTia.McpServer.Tools;
using Xunit;

namespace SuperTia.Tests;

/// <summary>
/// The block/type CREATE path: the not-found classifier (BlockWriteCreationState), the creation
/// XML preflight (BlockXmlPreflight), and the token ceremony of the new/changed tools.
/// </summary>
public class BlockCreationStateTests
{
    // ---- BlockWriteCreationState ----

    [Theory]
    [InlineData("Error: Block 'Main' was not found at 'PLC_1/Blocks/Main'.")]
    [InlineData("Error: Block 'Main' not found.")]
    public void NotFoundShapesAreCreation(string errorText)
    {
        Assert.True(BlockWriteCreationState.IsBlockCreation(errorText, "Main"));
        Assert.Equal(BlockWriteCreationState.Sentinel, BlockWriteCreationState.Normalize(errorText, "PLC_1/Main"));
    }

    [Theory]
    [InlineData("Error: Block folder 'a/b' not found.")]
    [InlineData("Error: Block 'Main' is ambiguous. Use the deterministic Path from browse_project_tree.")]
    [InlineData("Error: PLC 'PLC_9' not found.")]
    [InlineData("Error: cannot export a know-how protected block")]
    [InlineData("Error: block is stale or UDT-inconsistent")]
    [InlineData("Error: The TIA Openness worker failed")]
    public void OtherRefusalsAreNeverCreation(string errorText)
    {
        Assert.False(BlockWriteCreationState.IsBlockCreation(errorText, "Main"));
        Assert.Equal(errorText, BlockWriteCreationState.Normalize(errorText, "PLC_1/Main"));
    }

    [Fact]
    public void NameCandidatesCoverSlashNamedBlocks()
    {
        var candidates = BlockWriteCreationState.NameCandidates("PLC/Blocks/I/O_FLT1");
        Assert.Contains("I/O_FLT1", candidates);
        Assert.Contains("O_FLT1", candidates);
        Assert.Contains("Main", BlockWriteCreationState.NameCandidates("PLC_1/Blocks/Main"));
    }

    [Fact]
    public void SlashNamedNotFoundIsCreation()
    {
        var error = "Error: Block 'I/O_FLT1' was not found at 'PLC/Blocks/I/O_FLT1'.";
        Assert.True(BlockWriteCreationState.IsBlockCreation(error, "PLC/Blocks/I/O_FLT1"));
    }

    // ---- BlockXmlPreflight ----

    private const string ValidGlobalDb =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
        "<Document><SW.Blocks.GlobalDB ID=\"0\"><AttributeList>" +
        "<Name>U045_TestDB</Name><Number>1</Number>" +
        "</AttributeList></SW.Blocks.GlobalDB></Document>";

    [Fact]
    public void ValidCreationXmlPasses()
    {
        Assert.Null(BlockXmlPreflight.ValidateForCreation(ValidGlobalDb, "U045_TestDB"));
    }

    [Theory]
    [InlineData("InstanceDB", "SW.Blocks.InstanceDB")]
    public void NonImportableKindsRefuse(string kind, string element)
    {
        var xml = ValidGlobalDb
            .Replace("SW.Blocks.GlobalDB", element)
            .Replace("U045_TestDB", "U045_TestDB");
        var error = BlockXmlPreflight.ValidateForCreation(xml, "U045_TestDB");
        Assert.Contains("importable block kind", error);
    }

    [Fact]
    public void NameMismatchRefuses()
    {
        var error = BlockXmlPreflight.ValidateForCreation(ValidGlobalDb, "Other_Name");
        Assert.Contains("declares block name 'U045_TestDB'", error);
        Assert.Contains("targets 'Other_Name'", error);
    }

    [Fact]
    public void MissingNumberRefuses()
    {
        var xml = ValidGlobalDb.Replace("<Number>1</Number>", "");
        Assert.Contains("no positive <Number>", BlockXmlPreflight.ValidateForCreation(xml, "U045_TestDB"));
    }

    [Fact]
    public void YamlContentRefusesHonestly()
    {
        var error = BlockXmlPreflight.ValidateForCreation("name: U045_TestDB\nnumber: 1", "U045_TestDB");
        Assert.Contains("not supported yet", error);
        Assert.Contains("V21", error);
    }

    [Fact]
    public void MalformedXmlRefuses()
    {
        Assert.Contains("not well-formed", BlockXmlPreflight.ValidateForCreation("<Document><unclosed", "X"));
    }

    // ---- token ceremony: the new/changed tools refuse without a token ----

    [Fact]
    public async Task TypeContentApplyRejectsMissingSafetyToken()
    {
        var result = await PlcTypeTools.UpdateTypeContent(
            workerClient: null!,
            typeName: "U060_TestUDT",
            xmlContent: "<Document><SW.Types.PlcStruct><AttributeList><Name>U060_TestUDT</Name></AttributeList></SW.Types.PlcStruct></Document>",
            confirm: true);
        Assert.Contains("Safety token required", result);
        Assert.Contains("preview_update_type_content", result);
    }

    [Fact]
    public async Task DuplicateBlockApplyRejectsMissingSafetyToken()
    {
        var result = await DuplicateBlockTool.DuplicateBlock(
            workerClient: null!,
            blockPath: "PLC_1/Main",
            newName: "Main_Copy",
            confirm: true);
        Assert.Contains("Safety token required", result);
        Assert.Contains("preview_duplicate_block", result);
    }

}
