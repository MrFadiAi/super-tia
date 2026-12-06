using SuperTia.Contracts;
using Xunit;

namespace SuperTia.Tests;

public class BlockAddressTests
{
    [Fact]
    public void ParseSupportsLegacyBlockOnly()
    {
        var address = BlockAddress.Parse("Main");

        Assert.Null(address.PlcName);
        Assert.Null(address.UnitName);
        Assert.Equal("Main", address.BlockName);
        Assert.Empty(address.FolderPath);
        Assert.False(address.IsDeterministic);
        Assert.False(address.UsesSoftwareUnit);
    }

    [Fact]
    public void ParseSupportsLegacyPlcQualifiedBlock()
    {
        var address = BlockAddress.Parse("PLC_1/Main");

        Assert.Equal("PLC_1", address.PlcName);
        Assert.Null(address.UnitName);
        Assert.Equal("Main", address.BlockName);
        Assert.Empty(address.FolderPath);
        Assert.False(address.IsDeterministic);
    }

    [Fact]
    public void ParseSupportsNestedBlockFolderPath()
    {
        var address = BlockAddress.Parse("PLC_1/Blocks/Motion/Axis/Main");

        Assert.Equal("PLC_1", address.PlcName);
        Assert.Null(address.UnitName);
        Assert.Equal(new[] { "Motion", "Axis" }, address.FolderPath);
        Assert.Equal("Main", address.BlockName);
        Assert.True(address.IsDeterministic);
        Assert.False(address.UsesSoftwareUnit);
    }

    [Fact]
    public void ParseSupportsSoftwareUnitBlockPath()
    {
        var address = BlockAddress.Parse("PLC_1/Units/Line1/Blocks/Motion/Main");

        Assert.Equal("PLC_1", address.PlcName);
        Assert.Equal("Line1", address.UnitName);
        Assert.Equal(new[] { "Motion" }, address.FolderPath);
        Assert.Equal("Main", address.BlockName);
        Assert.True(address.IsDeterministic);
        Assert.True(address.UsesSoftwareUnit);
    }

    [Fact]
    public void ParseStripsBlockSuffixFromFinalSegment()
    {
        var address = BlockAddress.Parse("PLC_1/Blocks/Main [FB1]");

        Assert.Equal("Main", address.BlockName);
    }

    [Fact]
    public void ParseKeepsSlashBlockNamesUnderFoldersIntact()
    {
        // The deterministic parse splits raw names at '/', so a block NAME containing '/'
        // ("I/O_FLT1", standard OB82) parses as an extra folder + truncated name. The parse
        // keeps that shape; the resolver's slash-tolerant fallback recovers the real block.
        var address = BlockAddress.Parse("PLC_1/Blocks/Folder/I/O_FLT1");

        Assert.Equal("PLC_1", address.PlcName);
        Assert.Equal(new[] { "Folder", "I" }, address.FolderPath);
        Assert.Equal("O_FLT1", address.BlockName);
        Assert.True(address.IsDeterministic);
    }

    [Fact]
    public void ParseAcceptsSlashDeviceNamesViaJoinedPrefix()
    {
        var address = BlockAddress.Parse("S7-1500/ET200MP station_1/Blocks/Main");

        Assert.Equal("S7-1500/ET200MP station_1", address.PlcName);
        Assert.Null(address.UnitName);
        Assert.Empty(address.FolderPath);
        Assert.Equal("Main", address.BlockName);
        Assert.True(address.IsDeterministic);
    }

    [Fact]
    public void ParseAcceptsSlashDeviceNamesInSoftwareUnitPaths()
    {
        var address = BlockAddress.Parse("S7-1500/ET200MP station_1/Units/Line1/Blocks/Motion/Main");

        Assert.Equal("S7-1500/ET200MP station_1", address.PlcName);
        Assert.Equal("Line1", address.UnitName);
        Assert.Equal(new[] { "Motion" }, address.FolderPath);
        Assert.Equal("Main", address.BlockName);
        Assert.True(address.UsesSoftwareUnit);
    }

    [Theory]
    [InlineData("")]
    [InlineData("PLC_1//Main")]
    [InlineData("PLC_1/Blocks")]
    [InlineData("PLC_1/Units/Unit1/Blocks")]
    [InlineData("PLC_1/Units//Blocks/Main")]
    [InlineData("PLC_1/Units/Unit1/Types/Main")]
    public void ParseRejectsInvalidPaths(string blockPath)
    {
        Assert.Throws<ArgumentException>(() => BlockAddress.Parse(blockPath));
    }
}
