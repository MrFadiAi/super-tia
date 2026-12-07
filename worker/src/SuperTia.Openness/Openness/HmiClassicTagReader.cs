using System;
using System.Collections.Generic;
using System.Linq;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using SuperTia.Contracts;

namespace SuperTia.Openness.Openness;

/// <summary>

/// <summary>
/// Reads the tag tables of a CLASSIC HMI panel (WinCC Comfort on V16) via reflection over the
/// HmiTarget software object: TagFolder → TagTables → Tags, per-tag attributes probed by name
/// (GetAttributes). The classic compositions differ between API generations and the V21 build
/// ships no classic assemblies at all, so nothing here touches a Siemens type directly.
/// Bounds the read: at most MaxTags rows per panel; a failing tag degrades to a skip line.
/// Unified panels (HmiSoftware) refuse honestly — use list_hmi_tags for those.
/// </summary>
public static class HmiClassicTagReader
{
    internal const int MaxTags = 500;

    public static object Read(Project project, string? deviceName)
    {
        var software = FindClassicSoftware(project, deviceName, out var deviceOut, out var reason);
        if (software is null)
        {
            return new { success = false, error = reason ?? "no classic HMI software found." };
        }

        var rows = new List<HmiClassicTagRowInfo>();
        var skipped = 0;
        var truncated = false;
        foreach (var tagAttributes in EnumerateTagAttributeSets(software))
        {
            var row = HmiTagSearchForms.RowFromAttributes(tagAttributes);
            if (row is null)
            {
                skipped++;
                continue;
            }
            if (rows.Count >= MaxTags)
            {
                truncated = true;
                break;
            }
            rows.Add(row);
        }

        return new
        {
            success = true,
            device = deviceOut,
            count = rows.Count,
            skipped = skipped,
            truncated = truncated,
            rows = rows,
        };
    }

    /// <summary>Finds the classic HMI software object (type name contains "HmiTarget" and not
    /// "HmiSoftware") under the named device — or the first classic HMI device when none named.
    /// `reason` explains an honest null.</summary>
    internal static object? FindClassicSoftware(Project project, string? deviceName, out string? deviceOut, out string? reason)
    {
        deviceOut = null;
        reason = null;
        foreach (Device device in project.Devices)
        {
            if (!string.IsNullOrEmpty(deviceName) &&
                !string.Equals(device.Name, deviceName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            object? software;
            try
            {
                // The device's DeviceItems hold the item whose service is the SoftwareContainer
                // (the same walk HmiScreenReader uses); classic = the software is an HmiTarget.
                software = ReadSoftware(device);
            }
            catch (Exception ex)
            {
                reason = $"the software container of device '{device.Name}' could not be read: {ex.Message}";
                continue;
            }
            if (software is null)
            {
                continue;
            }

            var typeName = software.GetType().Name;
            if (typeName.Contains("HmiSoftware", StringComparison.OrdinalIgnoreCase))
            {
                // Unified panel: the caller wants classic; name the alternative and keep looking
                // only when no device was named (a named Unified device is a definite refusal).
                reason = $"device '{device.Name}' is a WinCC Unified panel (use list_hmi_tags for it).";
                if (!string.IsNullOrEmpty(deviceName))
                {
                    deviceOut = device.Name;
                    return null;
                }
                continue;
            }
            if (typeName.Contains("Hmi", StringComparison.OrdinalIgnoreCase) ||
                typeName.Contains("Target", StringComparison.OrdinalIgnoreCase))
            {
                deviceOut = device.Name;
                return software;
            }
        }

        reason ??= string.IsNullOrEmpty(deviceName)
            ? "no classic HMI panel (HmiTarget) found in the project."
            : $"device '{deviceName}' was not found or is not a classic HMI panel.";
        return null;
    }

    /// <summary>Enumerates per-tag attribute dictionaries of the classic software's tag tables.
    /// Probes TagFolder/TagTables/Tags composition names by reflection; one broken table or tag
    /// degrades to a skip, never a failure.</summary>
    internal static IEnumerable<Dictionary<string, string>> EnumerateTagAttributeSets(object software)
    {
        object? folder = null;
        foreach (var propertyName in new[] { "TagFolder", "TagTables", "TagTableFolder" })
        {
            folder = TryGetProperty(software, propertyName);
            if (folder is not null) break;
        }
        if (folder is null)
        {
            yield break;
        }

        IEnumerable<object>? tables = null;
        foreach (var propertyName in new[] { "TagTables", "Tables" })
        {
            tables = TryGetEnumerable(TryGetProperty(folder, propertyName));
            if (tables is not null) break;
        }
        if (tables is null)
        {
            yield break;
        }

        foreach (var table in tables)
        {
            var tags = TryGetEnumerable(TryGetProperty(table, "Tags"));
            if (tags is null) continue;
            foreach (var tag in tags)
            {
                var attributes = ReadAttributes(tag);
                if (attributes is not null)
                {
                    yield return attributes;
                }
            }
        }
    }

    /// <summary>Reads a classic tag's attributes into a name→value dictionary via GetAttributes();
    /// null when the tag cannot be read at all.</summary>
    internal static Dictionary<string, string>? ReadAttributes(object tag)
    {
        var name = TryGetStringProperty(tag, "Name");
        var getAttributes = tag.GetType().GetMethod("GetAttributes", Type.EmptyTypes);
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Name"] = name ?? "",
        };
        if (getAttributes is not null)
        {
            try
            {
                if (getAttributes.Invoke(tag, null) is System.Collections.IEnumerable enumerable)
                {
                    foreach (var attribute in enumerable)
                    {
                        var attrName = TryGetStringProperty(attribute, "Name");
                        if (attrName is null) continue;
                        var value = TryGetStringProperty(attribute, "Value");
                        if (value is not null && !map.ContainsKey(attrName))
                        {
                            map[attrName] = value;
                        }
                    }
                }
            }
            catch (Exception)
            {
                // A tag whose attributes cannot be read still yields its name row.
            }
        }
        return map.ContainsKey("Name") && map["Name"].Length > 0 ? map : null;
    }


    /// <summary>The software object of a device, found through its DeviceItems' services
    /// (the same walk HmiScreenReader uses; a device without software yields null).</summary>
    private static object? ReadSoftware(Device device)
    {
        foreach (DeviceItem item in device.DeviceItems)
        {
            try
            {
                var container = item.GetService<SoftwareContainer>();
                if (container?.Software is not null)
                {
                    return container.Software;
                }
            }
            catch (Exception)
            {
                // A device item without a software container is normal.
            }
        }
        return null;
    }

    private static object? TryGetProperty(object item, string name)
    {
        var property = item.GetType().GetProperty(name);
        if (property is null) return null;
        try
        {
            return property.GetValue(item);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string? TryGetStringProperty(object item, string name)
    {
        var value = TryGetProperty(item, name);
        return value?.ToString();
    }

    private static IEnumerable<object>? TryGetEnumerable(object? value)
    {
        if (value is System.Collections.IEnumerable enumerable && value is not string)
        {
            return enumerable.Cast<object>();
        }
        return null;
    }
}
