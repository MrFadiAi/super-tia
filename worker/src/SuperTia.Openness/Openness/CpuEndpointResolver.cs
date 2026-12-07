using System;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.SW;
using SuperTia.Contracts;

namespace SuperTia.Openness.Openness;

/// <summary>
/// Resolves a live-read CPU endpoint (IP, rack, slot) for a device of the open project, or
/// passes an explicit override through. The TIA session is needed only when the cpu name must
/// be resolved against the project; an explicit ip skips the session entirely.
/// </summary>
public static class CpuEndpointResolver
{
    public const int DefaultRack = 0;
    public const int DefaultSlot = 1;

    public static (string? Error, string Ip, int Rack, int Slot) Resolve(
        string cpu,
        string? explicitIp,
        int? rack,
        int? slot,
        Func<string, PlcSoftware?> resolvePlcSoftware)
    {
        if (!string.IsNullOrWhiteSpace(explicitIp))
        {
            return (null, explicitIp.Trim(), rack ?? DefaultRack, slot ?? DefaultSlot);
        }

        var plcSoftware = resolvePlcSoftware(cpu);
        if (plcSoftware is null)
        {
            return ($"CPU '{cpu}' was not found in the project (neither device nor software name matched).", "", 0, 0);
        }

        var device = OwningDevice(plcSoftware);
        if (device is null)
        {
            return ($"CPU '{cpu}' has no owning device in the hardware configuration.", "", 0, 0);
        }

        var ip = FirstNodeAddress(device);
        if (string.IsNullOrWhiteSpace(ip))
        {
            return ($"CPU '{cpu}' has no PROFINET address in the hardware configuration.", "", 0, 0);
        }

        return (null, ip, rack ?? DefaultRack, slot ?? DefaultSlot);
    }

    private static Device? OwningDevice(PlcSoftware plcSoftware)
    {
        // The engineering ancestors walk up to the owning device (SoftwareContainerFeature is not
        // on the installed API surface; the ancestor chain is the version-safe route).
        Siemens.Engineering.IEngineeringObject? node = plcSoftware;
        while (node is not null)
        {
            try
            {
                node = node.Parent;
            }
            catch (EngineeringException)
            {
                return null;
            }
            if (node is Device device)
            {
                return device;
            }
        }
        return null;
    }

    private static string? FirstNodeAddress(Device device)
    {
        try
        {
            var ni = FindNetworkInterface(device);
            if (ni is null)
            {
                return null;
            }

            foreach (Node node in ni.Nodes)
            {
                var address = ((IEngineeringObject)node).GetAttribute("Address") as string;
                if (!string.IsNullOrWhiteSpace(address))
                {
                    return address;
                }
            }
        }
        catch (EngineeringException)
        {
            return null;
        }

        return null;
    }

    private static NetworkInterface? FindNetworkInterface(Device device)
    {
        foreach (DeviceItem item in device.DeviceItems)
        {
            var ni = item.GetService<NetworkInterface>();
            if (ni is not null)
            {
                return ni;
            }

            var child = FindNetworkInterfaceInItems(item.DeviceItems);
            if (child is not null)
            {
                return child;
            }
        }

        return null;
    }

    private static NetworkInterface? FindNetworkInterfaceInItems(DeviceItemComposition items)
    {
        foreach (DeviceItem item in items)
        {
            var ni = item.GetService<NetworkInterface>();
            if (ni is not null)
            {
                return ni;
            }

            var child = FindNetworkInterfaceInItems(item.DeviceItems);
            if (child is not null)
            {
                return child;
            }
        }

        return null;
    }
}
