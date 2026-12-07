using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SuperTia.Contracts;
using SuperTia.Openness.Openness;
using Xunit;

namespace SuperTia.Tests;

/// <summary>Live values: the pure parser, decode helpers, and the read-only wrapper surface.</summary>
public class LiveValuesTests
{
    [Theory]
    [InlineData("%M10.0", S7Area.Mk, 80, S7WordLen.Bit)]
    [InlineData("%M0.7", S7Area.Mk, 7, S7WordLen.Bit)]
    [InlineData("%MW10", S7Area.Mk, 10, S7WordLen.Word)]
    [InlineData("%MD4", S7Area.Mk, 4, S7WordLen.DWord)]
    [InlineData("%MB3", S7Area.Mk, 3, S7WordLen.Byte)]
    [InlineData("%I4.0", S7Area.Pe, 32, S7WordLen.Bit)]
    [InlineData("%Q4.1", S7Area.Pa, 33, S7WordLen.Bit)]
    [InlineData("%IW64", S7Area.Pe, 64, S7WordLen.Word)]
    [InlineData("%QD8", S7Area.Pa, 8, S7WordLen.DWord)]
    [InlineData("DB5.DBD0", S7Area.Db, 0, S7WordLen.DWord)]
    [InlineData("%DB5.DBW2", S7Area.Db, 2, S7WordLen.Word)]
    [InlineData("%DB7.DBX0.1", S7Area.Db, 1, S7WordLen.Bit)]
    [InlineData("%db3.dbb4", S7Area.Db, 4, S7WordLen.Byte)]
    public void Parses_Supported_Addresses(string text, S7Area area, int start, S7WordLen wordLen)
    {
        var parsed = S7ValueAddressParser.Parse(text);
        Assert.NotNull(parsed);
        Assert.Equal(area, parsed!.Area);
        Assert.Equal(start, parsed.Start);
        Assert.Equal(wordLen, parsed.WordLen);
    }

    [Fact]
    public void Parses_DB_Number()
    {
        var parsed = S7ValueAddressParser.Parse("DB5.DBD0");
        Assert.NotNull(parsed);
        Assert.Equal(5, parsed!.DbNumber);
    }

    [Fact]
    public void Implies_Decode_Types()
    {
        Assert.Equal("Bool", S7ValueAddressParser.Parse("%M10.0")!.Type);
        Assert.Equal("Int", S7ValueAddressParser.Parse("%MW10")!.Type);
        Assert.Equal("DInt", S7ValueAddressParser.Parse("%MD4")!.Type);
        Assert.Null(S7ValueAddressParser.Parse("%MB10")!.Type);
        Assert.Equal("Real", S7ValueAddressParser.Parse("%MD4", "Real")!.Type);
    }

    [Theory]
    [InlineData("%MW10.0")]
    [InlineData("%MD4.1")]
    [InlineData("%M")]
    [InlineData("MW10")]
    [InlineData("%X10")]
    [InlineData("DBX0.1")]
    [InlineData("TAG_NAME")]
    [InlineData("")]
    public void Rejects_Unsupported_Addresses(string? text)
    {
        Assert.Null(S7ValueAddressParser.Parse(text));
    }

    [Fact]
    public void String_Types_Read_The_Header_Buffer()
    {
        var parsed = S7ValueAddressParser.Parse("%DB5.DBB0", "String");
        Assert.NotNull(parsed);
        Assert.Equal(256, S7ValueAddressParser.ReadBytes(parsed!));
        Assert.True(S7ValueAddressParser.IsStringType("string"));
    }

    [Fact]
    public void Decodes_Int()
    {
        var address = S7ValueAddressParser.Parse("%MW10")!;
        var error = S7ReadonlyClient.DecodeValue(new byte[] { 0x30, 0x39 }, address, out var value);
        Assert.Null(error);
        Assert.Equal("12345", value);
    }

    [Fact]
    public void Decodes_DInt_And_Real()
    {
        var dint = S7ValueAddressParser.Parse("%MD4")!;
        var e1 = S7ReadonlyClient.DecodeValue(new byte[] { 0xFF, 0xFF, 0xFC, 0x18 }, dint, out var v1);
        Assert.Null(e1);
        Assert.Equal("-1000", v1);

        var real = S7ValueAddressParser.Parse("%MD4", "Real")!;
        var e2 = S7ReadonlyClient.DecodeValue(new byte[] { 0x3F, 0x80, 0x00, 0x00 }, real, out var v2);
        Assert.Null(e2);
        Assert.Equal("1", v2);
    }

    [Fact]
    public void Decodes_String_Header()
    {
        var address = S7ValueAddressParser.Parse("%DB5.DBB0", "String")!;
        var buffer = new byte[] { 254, 5, (byte)'H', (byte)'E', (byte)'L', (byte)'L', (byte)'O' };
        var error = S7ReadonlyClient.DecodeValue(buffer, address, out var value);
        Assert.Null(error);
        Assert.Equal("HELLO", value);
    }

    [Fact]
    public void Short_Buffer_Is_An_Honest_Error()
    {
        var address = S7ValueAddressParser.Parse("%MD4")!;
        var error = S7ReadonlyClient.DecodeValue(new byte[] { 0xFF, 0x00 }, address, out var value);
        Assert.NotNull(error);
        Assert.Equal("", value);
    }

    private static readonly HashSet<string> ForbiddenMembers = new(StringComparer.Ordinal)
    {
        "WriteArea", "WriteMultiVars", "DBWrite", "MBWrite", "EBWrite", "ABWrite", "TMWrite", "CTWrite",
        "DBFill", "Delete", "Download", "ASDownload", "Upload", "FullUpload",
        "SetPlcDateTime", "SetPlcSystemDateTime", "PlcHotStart", "PlcColdStart", "PlcStop",
        "PlcCopyRamToRom", "PlcCompress", "SetParam",
    };

    [Fact]
    public void Wrapper_Exposes_No_Write_Surface()
    {
        var members = typeof(S7ReadonlyClient).GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
            .Select(m => m.Name)
            .ToHashSet();
        foreach (var forbidden in ForbiddenMembers)
        {
            Assert.False(members.Contains(forbidden), $"the read-only wrapper exposes '{forbidden}'");
        }
    }

    [Fact]
    public void Error_Map_Covers_The_Known_Codes()
    {
        Assert.Contains("PUT/GET", S7ReadonlyClient.MapError(unchecked((int)0x01D00000)));
        Assert.Contains("refused", S7ReadonlyClient.MapError(unchecked((int)0x02300000)));
        Assert.Contains("offline", S7ReadonlyClient.MapError(3));
        Assert.Contains("Host unreachable", S7ReadonlyClient.MapError(unchecked((int)0x00002751)));
    }
}
