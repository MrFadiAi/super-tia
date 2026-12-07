using System.Text.Json;
using SuperTia.McpServer.Trust;
using SuperTia.McpServer.Worker;
using Xunit;

namespace SuperTia.Tests;

/// <summary>
/// The light-scan payload → ScannedProject mapping. Pins the output contract the FE and
/// the compare picker consume (plcNames/deviceNames/plcDevices pairing, counts) — the
/// worker's ProjectScanReader must emit exactly this camelCase shape, and the mapper must
/// stamp Version/DisplayName (the worker does not know them).
/// </summary>
public class ScanResultMapperTests
{
    [Fact]
    public void Maps_Payload_And_Stamps_Version_And_DisplayName()
    {
        var json = """
        {
          "name": "PLF-01A-PLC, PLF_01A_PLC_CARROUSEL",
          "plcNames": ["PLF-01A-PLC", "PLF_01A_PLC_CARROUSEL"],
          "deviceNames": ["PLF-01A-PLC", "PLF_01A_PLC_CARROUSEL"],
          "plcDevices": [
            { "deviceName": "PLF-01A-PLC", "softwareName": "PLF-01A-PLC" },
            { "deviceName": "PLF_01A_PLC_CARROUSEL", "softwareName": "PLF_01A_PLC_CARROUSEL" }
          ],
          "blockCount": 3584,
          "tagTableCount": 42
        }
        """;

        var project = ScanResultMapper.Map(json, version: 18, displayName: "TIA Portal V18");

        Assert.Equal(18, project.Version);
        Assert.Equal("TIA Portal V18", project.DisplayName);
        Assert.Equal(2, project.DeviceCount);
        Assert.Equal(3584, project.BlockCount);
        Assert.Equal(42, project.TagTableCount);
        Assert.Equal(2, project.PlcDevices.Count);
        Assert.Equal("PLF-01A-PLC", project.PlcDevices[0].DeviceName);
        Assert.Equal("PLF_01A_PLC_CARROUSEL", project.PlcDevices[1].SoftwareName);
        Assert.Null(project.Error);
    }

    [Fact]
    public void Garbage_Payload_Yields_Unknown_Project_Not_A_Crash()
    {
        var project = ScanResultMapper.Map("not json", version: 21, displayName: "TIA Portal V21");

        Assert.Equal("Unknown Project", project.Name);
        Assert.Equal(21, project.Version);
    }

    [Fact]
    public void An_Entry_That_Needs_The_Approval_Says_So_In_The_Answer()
    {
        // The picker of the app reads the flag to offer approving Super Tia or letting TIA Portal ask.
        var json = JsonSerializer.Serialize(
            new ScannedProject { Error = "Error: TIA Portal V21 does not trust Super Tia yet", NeedsApproval = true, Version = 21 },
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

        Assert.Contains("\"needsApproval\":true", json);
        Assert.Contains("\"version\":21", json);
    }

    [Fact]
    public void HmiDevices_Payload_Maps_Through_With_Pairs_And_CamelCase_Name()
    {
        const string json = """
        {
          "name": "PLATFORMEN",
          "deviceNames": ["PLF-01A-PLC", "PLF-07A-HMI_MTP700"],
          "plcDevices": [{ "deviceName": "PLF-01A-PLC", "softwareName": "PLF-01A-PLC" }],
          "hmiDevices": [{ "deviceName": "PLF-07A-HMI_MTP700", "softwareName": "PLF-07A-HMI_MTP700" }],
          "blockCount": 5,
          "tagTableCount": 2
        }
        """;

        var project = ScanResultMapper.Map(json, version: 18, displayName: "TIA Portal V18");

        Assert.Single(project.HmiDevices);
        Assert.Equal("PLF-07A-HMI_MTP700", project.HmiDevices[0].DeviceName);
        Assert.Equal("PLF-07A-HMI_MTP700", project.HmiDevices[0].SoftwareName);
        Assert.Equal(2, project.DeviceCount);
    }

    [Fact]
    public void An_Old_Payload_Without_HmiDevices_Maps_To_An_Empty_List()
    {
        const string json = """
        {
          "name": "PLATFORMEN",
          "deviceNames": ["PLF-01A-PLC", "PLF_03A_IO_DECK_2"],
          "plcDevices": [{ "deviceName": "PLF-01A-PLC", "softwareName": "PLF-01A-PLC" }],
          "blockCount": 5,
          "tagTableCount": 2
        }
        """;

        var project = ScanResultMapper.Map(json, version: 18, displayName: "TIA Portal V18");

        Assert.Empty(project.HmiDevices);
        Assert.Equal(2, project.DeviceCount);
    }
}
