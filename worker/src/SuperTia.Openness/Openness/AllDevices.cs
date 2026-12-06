using System;
using System.Collections;
using System.Collections.Generic;
using Siemens.Engineering;
using Siemens.Engineering.HW;

namespace SuperTia.Openness.Openness;

/// <summary>
/// Every device of a project, in one enumeration. project.Devices holds only the devices
/// outside every group and only the non-GSD ones: PROFINET field devices imported from GSD
/// files live ONLY in UngroupedDevicesGroup.Devices, and user-grouped devices ONLY under
/// DeviceGroups (live-measured disjoint sets: V16 98 root vs 376 ungrouped-GSD, V18 44 vs
/// 199). A walk of project.Devices alone silently loses every field device, so readers
/// enumerate all three sources and dedup by (name, type identifier). Every access is
/// guarded: one misbehaving group degrades the enumeration instead of failing the read.
/// </summary>
public static class AllDevices
{
    public static IEnumerable<Device> Enumerate(Project project)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var device in SafeEnumerate(() => project.Devices, "project devices"))
        {
            if (device is Device typed && seen.Add(Key(typed)))
            {
                yield return typed;
            }
        }

        foreach (var device in SafeEnumerate(() => project.UngroupedDevicesGroup?.Devices, "ungrouped (GSD-imported) devices"))
        {
            if (device is Device typed && seen.Add(Key(typed)))
            {
                yield return typed;
            }
        }

        foreach (var group in UserGroups(project.DeviceGroups))
        {
            foreach (var device in SafeEnumerate(() => group.Devices, $"devices of device group '{SafeName(group)}'"))
            {
                if (device is Device typed && seen.Add(Key(typed)))
                {
                    yield return typed;
                }
            }
        }
    }

    // User groups nest: a group's Groups composition holds the child groups (recursive).
    private static IEnumerable<DeviceUserGroup> UserGroups(DeviceUserGroupComposition? composition)
    {
        foreach (var group in SafeEnumerate(() => composition, "device groups"))
        {
            if (group is DeviceUserGroup userGroup)
            {
                yield return userGroup;
                foreach (var nested in UserGroups(userGroup.Groups))
                {
                    yield return nested;
                }
            }
        }
    }

    private static IEnumerable<object?> SafeEnumerate(Func<object?> source, string what)
    {
        object? enumerable;
        try
        {
            enumerable = source();
        }
        catch (EngineeringException ex)
        {
            Warn(what, ex);
            yield break;
        }

        if (enumerable is not IEnumerable items)
        {
            yield break;
        }

        IEnumerator enumerator;
        try
        {
            enumerator = items.GetEnumerator();
        }
        catch (EngineeringException ex)
        {
            Warn(what, ex);
            yield break;
        }

        while (true)
        {
            object? current;
            try
            {
                if (!enumerator.MoveNext())
                {
                    yield break;
                }

                current = enumerator.Current;
            }
            catch (EngineeringException ex)
            {
                Warn(what, ex);
                continue;
            }

            yield return current;
        }
    }

    private static string Key(Device device)
    {
        try
        {
            return (device.Name ?? "") + "|" + (device.TypeIdentifier ?? "");
        }
        catch (EngineeringException)
        {
            // A device whose identity cannot be read is yielded (once) rather than dropped.
            return Guid.NewGuid().ToString("N");
        }
    }

    private static string SafeName(DeviceUserGroup group)
    {
        try
        {
            return group.Name ?? "";
        }
        catch (EngineeringException)
        {
            return "";
        }
    }

    private static void Warn(string what, EngineeringException ex)
    {
        Console.Error.WriteLine($"Skipping {what} while enumerating devices: {ex.Message}");
    }
}
