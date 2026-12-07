using System.Text.Json;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.Tags;
using SuperTia.Openness.Openness;

namespace SuperTia.Openness.Openness;

/// <summary>
/// Lightweight project scan for scan_open_projects: project + device names, the
/// device&#8596;software pairing, and block/tag-table COUNTS — without building a tree node
/// per item and without reading per-item names. The old scan reused the full deep browse
/// (ProjectTreeWalker: one node + one Name attribute read per block/table/type — thousands
/// of cold attribute round-trips), which on a freshly-copied, not-yet-indexed project took
/// ~60 s per DEVICE (57 devices &#8776; an hour) and was killed by the scan timeout every attempt,
/// discarding all progress — so detection never completed. Counting compositions without
/// attribute reads is an order of magnitude lighter and the result warms TIA's indices for
/// later deep walks.
/// </summary>
public static class ProjectScanReader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static string Read(Project project)
    {
        var deviceNames = new List<string>();
        var plcNames = new List<string>();
        var plcDevices = new List<PlcDevicePairDto>();
        var hmiDevices = new List<PlcDevicePairDto>();
        var seenPairs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var blockCount = 0;
        var tagTableCount = 0;

        foreach (Device device in AllDevices.Enumerate(project))
        {
            deviceNames.Add(device.Name);
            foreach (var (software, plc) in ClassifyDeviceSoftware(device))
            {
                if (plc is not null)
                {
                    plcNames.Add(plc.Name);
                    if (seenPairs.Add($"{device.Name}|{plc.Name}"))
                    {
                        plcDevices.Add(new PlcDevicePairDto { DeviceName = device.Name, SoftwareName = plc.Name });
                    }

                    blockCount += CountBlockGroup(plc.BlockGroup);
                    tagTableCount += CountTagTableGroup(plc.TagTableGroup);
                    continue;
                }

                // Not a PLC: the HMI rule mirrors HmiScreenReader.IsHmiSoftware (name-based, so the
                // LEGACY_TIA_V16 build compiles and classic Comfort panels count). The software's
                // display name is read by reflection: IEngineeringObject carries no compile-time Name.
                if (IsHmiSoftware(software.GetType()))
                {
                    var name = software.GetType().GetProperty("Name")?.GetValue(software) as string;
                    if (seenPairs.Add($"{device.Name}|{name}"))
                    {
                        hmiDevices.Add(new PlcDevicePairDto { DeviceName = device.Name, SoftwareName = string.IsNullOrWhiteSpace(name) ? software.GetType().Name : name });
                    }
                }
            }
        }

        var result = new ProjectScanResultDto
        {
            // Matches the historical ScannedProject contract: Name = joined device names.
            Name = deviceNames.Count > 0 ? string.Join(", ", deviceNames) : "TIA Portal Project",
            PlcNames = plcNames,
            DeviceNames = deviceNames,
            PlcDevices = plcDevices,
            HmiDevices = hmiDevices,
            BlockCount = blockCount,
            TagTableCount = tagTableCount,
            // Three property reads of the project, so the caller needs no second attach for the card.
            ProjectName = project.Name,
            ProjectPath = project.Path?.FullName,
            IsModified = project.IsModified
        };

        return JsonSerializer.Serialize(result, JsonOptions);
    }

    /// <summary>Classifies each software container of a device. The PLC rule is the canonical
    /// <see cref="PlcSoftwareFinder.FindInDevice"/> expression (Software as PlcSoftware); a software
    /// that is not a PLC and passes <see cref="IsHmiSoftware"/> yields as (software, null). Yields
    /// nothing for items without software, so IO decks, drives and stray devices classify as neither.</summary>
    private static IEnumerable<(IEngineeringObject Software, PlcSoftware? Plc)> ClassifyDeviceSoftware(Device device)
        => ClassifyDeviceSoftwareItems(device.DeviceItems);

    private static IEnumerable<(IEngineeringObject Software, PlcSoftware? Plc)> ClassifyDeviceSoftwareItems(DeviceItemComposition items)
    {
        foreach (DeviceItem item in items)
        {
            Siemens.Engineering.HW.Features.SoftwareContainer? container = null;
            try
            {
                container = item.GetService<Siemens.Engineering.HW.Features.SoftwareContainer>();
            }
            catch (EngineeringException ex)
            {
                Console.Error.WriteLine($"Skipping a device item while classifying software: {ex.Message}");
            }

            var software = container?.Software;
            if (software is not null)
            {
                var plc = software as PlcSoftware;
                if (plc is not null || IsHmiSoftware(software.GetType()))
                {
                    yield return (software, plc);
                }
            }

            foreach (var child in ClassifyDeviceSoftwareItems(item.DeviceItems))
            {
                yield return child;
            }
        }
    }

    private static bool IsHmiSoftware(Type type)
    {
        var name = type.Name;
        return name.Contains("HmiSoftware") ||
               name.Contains("HmiTarget") ||
               name.Contains("UnifiedHmiSoftware") ||
               name.Contains("ScreenProvider");
    }

    /// <summary>Count blocks including subgroups. Enumeration only — deliberately NO
    /// per-block attribute reads (Name/Number): those cold round-trips were the scan's
    /// old bottleneck. System block folders are not counted (they were only partially
    /// covered by the old tree walk; counts are informational).</summary>
    private static int CountBlockGroup(PlcBlockGroup group)
    {
        var count = 0;
        foreach (var _ in group.Blocks)
        {
            count++;
        }

        foreach (var child in group.Groups)
        {
            count += CountBlockGroup(child);
        }

        return count;
    }

    private static int CountTagTableGroup(PlcTagTableGroup group)
    {
        var count = 0;
        foreach (var _ in group.TagTables)
        {
            count++;
        }

        foreach (var child in group.Groups)
        {
            count += CountTagTableGroup(child);
        }

        return count;
    }

    private sealed class ProjectScanResultDto
    {
        public string Name { get; set; } = "";
        public List<string> PlcNames { get; set; } = new();
        public List<string> DeviceNames { get; set; } = new();
        public List<PlcDevicePairDto> PlcDevices { get; set; } = new();
        public List<PlcDevicePairDto> HmiDevices { get; set; } = new();
        public int BlockCount { get; set; }
        public int TagTableCount { get; set; }

        /// <summary>The open project itself, as the picker shows it; null when TIA Portal gave nothing.</summary>
        public string? ProjectName { get; set; }

        public string? ProjectPath { get; set; }

        /// <summary>Named as the host's ScannedProject, so the JSON binds it directly.</summary>
        public bool? IsModified { get; set; }
    }

    private sealed class PlcDevicePairDto
    {
        public string DeviceName { get; set; } = "";
        public string SoftwareName { get; set; } = "";
    }
}
