using System.Reflection;
using System.ComponentModel;
using ModelContextProtocol.Server;
using SuperTia.Contracts;
using SuperTia.McpServer.Tools;
using SuperTia.Openness.Openness;
using SuperTia.Merge.Hmi;
using Xunit;

namespace SuperTia.Tests;

/// <summary>
/// The HMI tag gate: internal/external validation with the measured setability rules, honest
/// capped messages, bounded grouping, the WriteGate/WorkerCache registration (including the
/// create_hmi_screen gap fix), and the tool metadata of the new HMI tag/screen tools.
/// </summary>
public class HmiTagGateTests
{
    private static HmiTagGate.PanelContext Panel() => new()
    {
        Connections = new List<string> { "HMI_Connection_PLF_01A", "HMI_Connection_PLF_01B" },
        Tables = new List<string> { "Default", "Alarms" },
        TagNames = new List<string> { "Existing_1", "Existing_2" },
    };

    [Fact]
    public void InternalTagsNeedDataType()
    {
        var error = HmiTagGate.ValidateCreate("<Internal tag>", null, null, null, null, null, null, Panel());
        Assert.Contains("needs a dataType", error);
    }

    [Fact]
    public void InternalTagsRefusePlcAttributes()
    {
        var error = HmiTagGate.ValidateCreate("<Internal tag>", "PLC_Tag", "Int", null, null, null, null, Panel());
        Assert.Contains("cannot have a plcTag", error);
    }

    [Fact]
    public void InternalTagsAcceptScope()
    {
        var error = HmiTagGate.ValidateCreate("<Internal tag>", null, "Int", null, "Session", null, null, Panel());
        Assert.Null(error);
    }

    [Fact]
    public void InternalTagsRefuseUnknownScope()
    {
        var error = HmiTagGate.ValidateCreate("<Internal tag>", null, "Int", null, "Machine", null, null, Panel());
        Assert.Contains("Unknown scope", error);
    }

    [Fact]
    public void ExternalTagsNeedPlcTagAndAccessMode()
    {
        Assert.Contains("needs a plcTag", HmiTagGate.ValidateCreate("HMI_Connection_PLF_01A", null, null, null, null, null, null, Panel()));
        Assert.Contains("needs an accessMode", HmiTagGate.ValidateCreate("HMI_Connection_PLF_01A", "PLC_Tag", null, null, null, null, null, Panel()));
    }

    [Fact]
    public void ExternalTagsRefuseUnknownConnection()
    {
        var error = HmiTagGate.ValidateCreate("Nope", "PLC_Tag", null, "Read", null, null, null, Panel());
        Assert.Contains("Unknown connection 'Nope'", error);
        Assert.Contains("HMI_Connection_PLF_01A", error);
    }

    [Fact]
    public void UpdateCannotSwitchInternalExternal()
    {
        var error = HmiTagGate.ValidateUpdate("<Internal tag>", null, null, null, null, null, null, Panel(), currentInternal: false);
        Assert.Contains("cannot switch between internal and external", error);
    }

    [Fact]
    public void UpdateExternalRefusesDataTypeAndScope()
    {
        Assert.Contains("follows from its PLC tag", HmiTagGate.ValidateUpdate(null, null, "Int", null, null, null, null, Panel(), currentInternal: false));
        Assert.Contains("scope of an external tag cannot be set", HmiTagGate.ValidateUpdate(null, null, null, null, "Session", null, null, Panel(), currentInternal: false));
    }

    [Fact]
    public void UpdateInternalRefusesPlcAttributes()
    {
        Assert.Contains("has no PLC link", HmiTagGate.ValidateUpdate(null, "PLC_Tag", null, null, null, null, null, Panel(), currentInternal: true));
        Assert.Contains("no accessMode", HmiTagGate.ValidateUpdate(null, null, null, "Read", null, null, null, Panel(), currentInternal: true));
    }

    [Fact]
    public void UpdateRefusesUnknownEnums()
    {
        Assert.Contains("Unknown accessMode", HmiTagGate.ValidateUpdate(null, null, null, "Sometimes", null, null, null, Panel(), currentInternal: false));
        Assert.Contains("Unknown acquisitionMode", HmiTagGate.ValidateUpdate(null, null, null, null, null, "Nightly", null, Panel(), currentInternal: false));
    }

    [Fact]
    public void UpdateAcceptsExternalChanges()
    {
        Assert.Null(HmiTagGate.ValidateUpdate(null, "Other_PLC_Tag", null, "Write", null, "Cyclic", "1 s", Panel(), currentInternal: false));
    }

    [Fact]
    public void BuildWantedKeepsUnmentionedAttributes()
    {
        var current = new HmiTagInfo
        {
            Name = "T1", Table = "Default", DataType = "Real", AccessMode = "Read",
            Connection = "HMI_Connection_PLF_01A", PlcTag = "PLC_Tag_A", Address = "%I0.0",
            Scope = "", AcquisitionMode = "Cyclic", AcquisitionCycle = "1 s",
        };
        var wanted = HmiTagGate.BuildWanted(current, null, "PLC_Tag_B", null, null, null, null, null, null);
        Assert.Equal("PLC_Tag_B", wanted.PlcTag);
        Assert.Equal("%I0.0", wanted.Address);
        Assert.Equal("HMI_Connection_PLF_01A", wanted.Connection);
        Assert.Equal("Read", wanted.AccessMode);
    }

    [Fact]
    public void BoundedGroupingCapsAndFlags()
    {
        var tags = Enumerable.Range(1, 10).Select(i => new HmiTagEntryInfo
        {
            Name = "T" + i,
            Table = i <= 3 ? "Default" : "Alarms",
        }).ToList();
        var connections = new List<HmiConnectionEntryInfo>();
        var result = HmiTagGate.BoundedTagTables("DEV", "SW", connections, tags, null, null, 5);
        Assert.True(result.Truncated);
        Assert.Equal(10, result.TotalCount);
        Assert.Equal(5, result.TagTables.Sum(t => t.Tags.Count));
    }

    [Fact]
    public void NameFilterProbesExistence()
    {
        var tags = new List<HmiTagEntryInfo> { new() { Name = "Real", Table = "Default" } };
        var hit = HmiTagGate.BoundedTagTables("D", "S", new List<HmiConnectionEntryInfo>(), tags, null, "REAL", null);
        Assert.Null(hit.NotFound);
        Assert.Single(hit.TagTables);
        var miss = HmiTagGate.BoundedTagTables("D", "S", new List<HmiConnectionEntryInfo>(), tags, null, "Ghost", null);
        Assert.NotNull(miss.NotFound);
        Assert.Contains("not found", miss.NotFound);
    }

    [Fact]
    public void NewWritesAreExclusive()
    {
        foreach (var method in new[] { "create_hmi_tag", "update_hmi_tag", "delete_hmi_tag", "delete_hmi_screen", "create_hmi_screen" })
        {
            Assert.True(WriteGate.Exclusive(method), method + " must hold the machine write lock");
        }
    }

    [Fact]
    public void ListHmiTagsIsNeverExclusive()
    {
        Assert.False(WriteGate.Exclusive("list_hmi_tags"));
    }

    [Theory]
    [InlineData(typeof(HmiTagTools), "CreateHmiTag", "create_hmi_tag")]
    [InlineData(typeof(HmiTagTools), "UpdateHmiTag", "update_hmi_tag")]
    [InlineData(typeof(HmiTagTools), "DeleteHmiTag", "delete_hmi_tag")]
    [InlineData(typeof(HmiTagTools), "DeleteHmiScreen", "delete_hmi_screen")]
    [InlineData(typeof(HmiTagTools), "PreviewCreateHmiTag", "preview_create_hmi_tag")]
    [InlineData(typeof(HmiTagTools), "PreviewUpdateHmiTag", "preview_update_hmi_tag")]
    [InlineData(typeof(HmiTagTools), "PreviewDeleteHmiTag", "preview_delete_hmi_tag")]
    [InlineData(typeof(HmiTagTools), "PreviewDeleteHmiScreen", "preview_delete_hmi_screen")]
    [InlineData(typeof(HmiTagTools), "ListHmiTags", "list_hmi_tags")]
    public void HmiTagToolsHaveMcpMetadata(Type toolType, string methodName, string expectedToolName)
    {
        Assert.NotNull(toolType.GetCustomAttribute<McpServerToolTypeAttribute>());
        var method = toolType.GetMethod(methodName);
        Assert.NotNull(method);
        var attribute = method!.GetCustomAttribute<McpServerToolAttribute>();
        Assert.NotNull(attribute);
        Assert.Equal(expectedToolName, attribute!.Name);
    }

    [Fact]
    public void ApplyToolsRequireConfirm()
    {
        foreach (var name in new[] { "CreateHmiTag", "UpdateHmiTag", "DeleteHmiTag", "DeleteHmiScreen" })
        {
            var method = typeof(HmiTagTools).GetMethod(name)!;
            var description = method.GetCustomAttribute<DescriptionAttribute>()!.Description;
            Assert.Contains("confirm=true", description);
        }
    }
}
