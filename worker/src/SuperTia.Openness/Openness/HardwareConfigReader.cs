using System.Collections;
using System.Reflection;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using SuperTia.Contracts;

namespace SuperTia.Openness.Openness;

public static class HardwareConfigReader
{
    public static HardwareConfigInfo Read(Project project)
        => Read(project, ioState: null);

    /// <summary>
    /// Extended read: with a non-null <paramref name="ioState"/> every device item additionally
    /// reports ioDetails (addresses + channels, plus exact tag matches when a tag index was
    /// resolved). With a null ioState the output is byte-identical to the legacy read.
    /// </summary>
    public static HardwareConfigInfo Read(Project project, IoReadState? ioState)
    {
        var result = new HardwareConfigInfo();

        // All three device sources (root + ungrouped GSD imports + user groups): the root
        // composition alone loses every PROFINET field device (see AllDevices).
        foreach (Device device in AllDevices.Enumerate(project))
        {
            try
            {
                result.Devices.Add(ReadDevice(device, ioState));
            }
            catch (EngineeringException ex)
            {
                Console.Error.WriteLine($"Skipping device while reading hardware configuration: {ex.Message}");
            }
        }

        foreach (Subnet subnet in project.Subnets)
        {
            try
            {
                result.Subnets.Add(ReadSubnet(subnet));
            }
            catch (EngineeringException ex)
            {
                Console.Error.WriteLine($"Skipping subnet while reading hardware configuration: {ex.Message}");
            }
        }

        return result;
    }

    private static DeviceInfo ReadDevice(Device device, IoReadState? ioState)
    {
        var deviceInfo = new DeviceInfo
        {
            Name = ReadString(() => device.Name, "device name"),
            TypeIdentifier = ReadString(() => device.TypeIdentifier, $"device '{device.Name}' type identifier")
        };

        deviceInfo.Items = ReadDeviceItems(device.DeviceItems, $"device '{deviceInfo.Name}'", ioState);

        return deviceInfo;
    }

    private static List<DeviceItemInfo> ReadDeviceItems(DeviceItemComposition items, string ownerDescription, IoReadState? ioState)
    {
        var result = new List<DeviceItemInfo>();

        foreach (DeviceItem item in items)
        {
            try
            {
                result.Add(ReadDeviceItem(item, ioState));
            }
            catch (EngineeringException ex)
            {
                Console.Error.WriteLine($"Skipping a device item while reading {ownerDescription}: {ex.Message}");
            }
        }

        return result;
    }

    private static DeviceItemInfo ReadDeviceItem(DeviceItem item, IoReadState? ioState)
    {
        var itemName = ReadString(() => item.Name, "device item name");
        var itemInfo = new DeviceItemInfo
        {
            Name = itemName,
            TypeIdentifier = ReadString(() => item.TypeIdentifier, $"device item '{itemName}' type identifier"),
            PositionNumber = ReadInt(() => item.PositionNumber, $"device item '{itemName}' position number"),
            Address = ReadAttribute((IEngineeringObject)item, "Address", $"device item '{itemName}' address")
        };

        var networkInterfaces = ReadNetworkInterfaces(item, itemName);
        if (networkInterfaces.Count > 0)
        {
            itemInfo.NetworkInterfaces = networkInterfaces;
        }

        if (ioState is not null && ioState.Budget.CanTake())
        {
            var ioDetails = HardwareIoMapReader.Read(item, itemName, ioState.Notes, ioState.TagIndex);
            itemInfo.IoDetails = ioDetails;
            ioState.Budget.Take(HardwareIoMapReader.EntryCount(ioDetails));
            ioState.NoteTruncationOnce();
        }

        var children = ReadDeviceItems(item.DeviceItems, $"device item '{itemName}'", ioState);
        if (children.Count == 0)
        {
            // GSD field devices keep their submodules (UR20/DANFOSS IO modules and the like)
            // one level below the items whose typed DeviceItem.DeviceItems composition can
            // report empty; probe the object's properties before giving up so submodule-level
            // addresses/channels/tag matches are collected. Each child flows through the same
            // read path (budget-bounded, quiet on the GSD negative addresses).
            foreach (var subItem in SubItemFallback(item, itemName))
            {
                try
                {
                    children.Add(ReadDeviceItem(subItem, ioState));
                }
                catch (EngineeringException ex)
                {
                    Console.Error.WriteLine($"Skipping a subitem while reading device item '{itemName}': {ex.Message}");
                }
            }
        }

        if (children.Count > 0)
        {
            itemInfo.Items = children;
        }

        return itemInfo;
    }

    // Yields the subitems the typed DeviceItem.DeviceItems composition did not offer: GSD
    // submodules can hide behind compositions that report empty, so the object's own
    // properties are probed for an enumerable of device items (first hit wins).
    private static IEnumerable<DeviceItem> SubItemFallback(DeviceItem item, string itemName)
    {
        foreach (var propertyName in new[] { "DeviceItems", "SubItems" })
        {
            var found = false;
            foreach (var entry in ReadEnumerableProperty(item, propertyName, $"device item '{itemName}' {propertyName}"))
            {
                if (entry is DeviceItem subItem)
                {
                    found = true;
                    yield return subItem;
                }
            }

            if (found)
            {
                yield break;
            }
        }
    }

    private static List<NetworkInterfaceInfo> ReadNetworkInterfaces(DeviceItem item, string itemName)
    {
        var result = new List<NetworkInterfaceInfo>();

        try
        {
            var networkInterface = ((IEngineeringServiceProvider)item).GetService<NetworkInterface>();
            if (networkInterface is not null)
            {
                result.Add(ReadNetworkInterface(networkInterface));
            }
        }
        catch (EngineeringException ex)
        {
            Console.Error.WriteLine($"Skipping network interface while reading device item '{itemName}': {ex.Message}");
        }

        return result;
    }

    private static NetworkInterfaceInfo ReadNetworkInterface(NetworkInterface networkInterface)
    {
        var interfaceName = ReadPropertyOrAttribute(networkInterface, "Name", "network interface name") ?? string.Empty;
        var interfaceInfo = new NetworkInterfaceInfo
        {
            Name = interfaceName
        };

        foreach (Node node in networkInterface.Nodes)
        {
            try
            {
                interfaceInfo.Nodes.Add(ReadNode(node, networkInterface));
            }
            catch (EngineeringException ex)
            {
                Console.Error.WriteLine($"Skipping a node while reading network interface '{interfaceName}': {ex.Message}");
            }
        }

        return interfaceInfo;
    }

    private static NodeInfo ReadNode(Node node, NetworkInterface networkInterface)
    {
        var nodeName = ReadString(() => node.Name, "node name");
        return new NodeInfo
        {
            Name = nodeName,
            IpAddress = ReadAttribute((IEngineeringObject)node, "Address", $"node '{nodeName}' IP address"),
            SubnetMask = ReadAttribute((IEngineeringObject)node, "SubnetMask", $"node '{nodeName}' subnet mask"),
            PnDeviceName = ReadAttribute((IEngineeringObject)node, "PnDeviceName", $"node '{nodeName}' PROFINET device name"),
            SubnetName = ReadConnectedSubnetName(node, nodeName),
            IoSystemName = ReadIoSystemName(networkInterface, nodeName)
        };
    }

    private static SubnetInfo ReadSubnet(Subnet subnet)
    {
        var subnetName = ReadString(() => subnet.Name, "subnet name");
        var subnetInfo = new SubnetInfo
        {
            Name = subnetName,
            TypeIdentifier = ReadAttribute((IEngineeringObject)subnet, "TypeIdentifier", $"subnet '{subnetName}' type identifier") ??
                ReadPropertyOrAttribute(subnet, "NetType", $"subnet '{subnetName}' network type")
        };

        foreach (var node in ReadEnumerableProperty(subnet, "Nodes", $"subnet '{subnetName}' nodes"))
        {
            var connectedNodeName = ReadPropertyOrAttribute(node, "Name", $"subnet '{subnetName}' connected node");
            if (!string.IsNullOrWhiteSpace(connectedNodeName))
            {
                subnetInfo.ConnectedNodeNames.Add(connectedNodeName!);
            }
        }

        foreach (var ioSystem in ReadEnumerableProperty(subnet, "IoSystems", $"subnet '{subnetName}' IO systems"))
        {
            try
            {
                subnetInfo.IoSystems.Add(ReadIoSystem(ioSystem));
            }
            catch (EngineeringException ex)
            {
                Console.Error.WriteLine($"Skipping an IO system while reading subnet '{subnetName}': {ex.Message}");
            }
        }

        return subnetInfo;
    }

    private static IoSystemInfo ReadIoSystem(object ioSystem)
    {
        var ioSystemName = ReadPropertyOrAttribute(ioSystem, "Name", "IO system name") ?? string.Empty;
        var ioSystemInfo = new IoSystemInfo
        {
            Name = ioSystemName,
            IoControllerName = FindParentDeviceName(ReadProperty(ioSystem, "IoController"))
        };

        foreach (var connectedDevice in ReadEnumerableProperty(ioSystem, "ConnectedIoDevices", $"IO system '{ioSystemName}' connected IO devices"))
        {
            var connectedDeviceName = FindParentDeviceName(connectedDevice) ??
                ReadPropertyOrAttribute(connectedDevice, "Name", $"IO system '{ioSystemName}' connected IO device");
            if (!string.IsNullOrWhiteSpace(connectedDeviceName))
            {
                ioSystemInfo.ConnectedDeviceNames.Add(connectedDeviceName!);
            }
        }

        return ioSystemInfo;
    }

    private static string? ReadConnectedSubnetName(Node node, string nodeName)
    {
        var connectedSubnet = ReadProperty(node, "ConnectedSubnet");
        return connectedSubnet is null
            ? null
            : ReadPropertyOrAttribute(connectedSubnet, "Name", $"node '{nodeName}' connected subnet");
    }

    private static string? ReadIoSystemName(NetworkInterface networkInterface, string nodeName)
    {
        foreach (var ownerProperty in new[] { "IoControllers", "IoConnectors" })
        {
            foreach (var item in ReadEnumerableProperty(networkInterface, ownerProperty, $"node '{nodeName}' {ownerProperty}"))
            {
                var ioSystem = ReadProperty(item, "IoSystem") ?? item;
                var name = ReadPropertyOrAttribute(ioSystem, "Name", $"node '{nodeName}' IO system");
                if (!string.IsNullOrWhiteSpace(name))
                {
                    return name;
                }
            }
        }

        return null;
    }

    private static string? FindParentDeviceName(object? candidate)
    {
        var current = candidate;
        while (current is not null)
        {
            if (current is Device device)
            {
                return ReadString(() => device.Name, "device name");
            }

            var name = ReadPropertyOrAttribute(current, "DeviceName", "parent device name");
            if (!string.IsNullOrWhiteSpace(name))
            {
                return name;
            }

            current = ReadProperty(current, "Parent");
        }

        return null;
    }

    private static string ReadString(Func<string> read, string description)
    {
        try
        {
            return read();
        }
        catch (EngineeringException ex)
        {
            Console.Error.WriteLine($"Skipping {description}: {ex.Message}");
            return string.Empty;
        }
    }

    private static int ReadInt(Func<int> read, string description)
    {
        try
        {
            return read();
        }
        catch (EngineeringException ex)
        {
            Console.Error.WriteLine($"Skipping {description}: {ex.Message}");
            return 0;
        }
    }

    private static string? ReadAttribute(IEngineeringObject engineeringObject, string attributeName, string description)
    {
        try
        {
            return engineeringObject.GetAttribute(attributeName)?.ToString();
        }
        catch (EngineeringException ex)
        {
            Console.Error.WriteLine($"Skipping {description}: {ex.Message}");
            return null;
        }
    }

    internal static string? ReadPropertyOrAttribute(object instance, string name, string description)
    {
        var value = ReadProperty(instance, name);
        if (value is not null)
        {
            return value.ToString();
        }

        return instance is IEngineeringObject engineeringObject
            ? ReadAttribute(engineeringObject, name, description)
            : null;
    }

    private static object? ReadProperty(object? instance, string propertyName)
    {
        if (instance is null)
        {
            return null;
        }

        try
        {
            return instance.GetType()
                .GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public)
                ?.GetValue(instance);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is EngineeringException engineeringException)
        {
            Console.Error.WriteLine($"Skipping property '{propertyName}': {engineeringException.Message}");
            return null;
        }
    }

    internal static IEnumerable<object> ReadEnumerableProperty(object instance, string propertyName, string description)
    {
        var value = ReadProperty(instance, propertyName);
        if (value is null)
        {
            yield break;
        }

        if (value is not IEnumerable enumerable)
        {
            yield break;
        }

        IEnumerator enumerator;
        try
        {
            enumerator = enumerable.GetEnumerator();
        }
        catch (EngineeringException ex)
        {
            Console.Error.WriteLine($"Skipping {description}: {ex.Message}");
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
                Console.Error.WriteLine($"Skipping an entry while reading {description}: {ex.Message}");
                yield break;
            }

            if (current is not null)
            {
                yield return current;
            }
        }
    }
}
