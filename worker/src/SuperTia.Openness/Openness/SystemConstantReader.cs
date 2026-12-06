using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Siemens.Engineering;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Tags;
using Siemens.Engineering.SW.Units;
using SuperTia.Contracts;

namespace SuperTia.Openness.Openness;

/// <summary>Reads a PLC's system-constants tables (the hardware-identifier table that names
/// hard-coded literals such as HW_LADDR values) - bounded, filterable, per the A16 fix.</summary>
internal static class SystemConstantReader
{
    internal sealed class ReadResult
    {
        public ReadResult(int total, IReadOnlyList<SystemConstantEntry> constants, bool truncated, IReadOnlyList<string> tables)
        {
            Total = total; Constants = constants; Truncated = truncated; Tables = tables;
        }

        public int Total { get; }
        public IReadOnlyList<SystemConstantEntry> Constants { get; }
        public bool Truncated { get; }
        public IReadOnlyList<string> Tables { get; }
    }

    public static ReadResult Read(Project project, string? plcName, string? filter, int? top)
    {
        var plcSoftware = PlcSoftwareLocator.Find(project, plcName);

        var tables = new List<(string Name, IReadOnlyList<SystemConstantEntry> Entries)>();
        CollectTables(plcSoftware.TagTableGroup, tables);

        // Software units hold their own tag-table groups (the xref walk covers them; this reader did
        // not, so a unit-organized PLC answered one table of nineteen). Same treatment: recurse units.
        try
        {
            var provider = plcSoftware.GetService<PlcUnitProvider>();
            if (provider is not null)
            {
                foreach (var unit in provider.UnitGroup.Units)
                {
                    CollectTables(unit.TagTableGroup, tables);
                }
            }
        }
        catch (EngineeringException ex)
        {
            Console.Error.WriteLine($"Skipping the system constants of a software unit: {ex.Message}");
        }

        var names = tables.Select(t => t.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var entries = tables.SelectMany(t => t.Entries).ToList();

        var filtered = SystemConstantFilter.FilterAndCap(entries, filter, top);
        return new ReadResult(filtered.Total, filtered.Constants, filtered.Truncated, names);
    }


    private static void CollectTables(
        PlcTagTableGroup group,
        List<(string Name, IReadOnlyList<SystemConstantEntry> Entries)> result)
    {
        foreach (PlcTagTable table in group.TagTables)
        {
            try
            {
                var entries = new List<SystemConstantEntry>();
                foreach (PlcSystemConstant c in table.SystemConstants)
                {
                    try
                    {
                        entries.Add(new SystemConstantEntry(
                            table.Name,
                            c.Name ?? "",
                            c.Value is null ? "" : Convert.ToString(c.Value, CultureInfo.InvariantCulture) ?? "",
                            SafeDataType(c)));
                    }
                    catch (EngineeringException ex)
                    {
                        // One unreadable constant degrades to a skip line, never fails the read.
                        Console.Error.WriteLine($"Skipping a system constant of '{table.Name}': {ex.Message}");
                    }
                }

                if (entries.Count > 0)
                {
                    result.Add((table.Name, entries));
                }
            }
            catch (EngineeringException ex)
            {
                Console.Error.WriteLine($"Skipping the system constants of tag table '{table.Name}': {ex.Message}");
            }
        }

        foreach (PlcTagTableGroup childGroup in group.Groups)
        {
            try
            {
                CollectTables(childGroup, result);
            }
            catch (EngineeringException ex)
            {
                Console.Error.WriteLine($"Skipping a nested tag table group '{childGroup.Name}' while reading system constants: {ex.Message}");
            }
        }
    }

    private static string? SafeDataType(PlcSystemConstant constant)
    {
        try
        {
            return constant.DataTypeName;
        }
        catch (EngineeringException)
        {
            return null; // Not every build exposes the data type name on system constants.
        }
    }
}
