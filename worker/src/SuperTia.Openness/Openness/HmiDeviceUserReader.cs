using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using SuperTia.Contracts;

namespace SuperTia.Openness.Openness;

/// <summary>
/// Read-only security reader: the webserver / simple-webserver / OPC UA users of the project's
/// devices, via the device-item features that exist from V16 through V21. Names and permission
/// structure only - passwords are never read, set, or echoed. Per-item failures degrade to an
/// honest per-item error (the HardwareConfigReader convention).
/// </summary>
public static class HmiDeviceUserReader
{
    public static HmiUsersResultInfo Read(Project project, string? deviceName)
    {
        var result = new HmiUsersResultInfo
        {
            Device = deviceName ?? "",
        };
        foreach (var device in AllDevices.Enumerate(project))
        {
            if (!string.IsNullOrWhiteSpace(deviceName) &&
                !string.Equals(device.Name, deviceName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (DeviceItem item in device.DeviceItems)
            {
                result.Items.Add(ReadItem(item, device.Name));
            }
        }

        return result;
    }

    private static HmiDeviceItemUsersInfo ReadItem(DeviceItem item, string deviceName)
    {
        var entry = new HmiDeviceItemUsersInfo
        {
            Device = deviceName,
            ItemName = item.Name,
        };

        try
        {
            var webserver = item.GetService<WebserverUserManagement>();
            if (webserver is not null)
            {
                Fill(entry, "webserver", webserver.WebserverUsers.Cast<WebserverUser>()
                    .Select(user => (user.UserName ?? "", user.Permissions.ToString(), null as string)));
                return entry;
            }

#if !LEGACY_TIA_V16
            var simple = item.GetService<SimpleWebserverUserManagement>();
            if (simple is not null)
            {
                Fill(entry, "simple-webserver", simple.WebserverUsers.Cast<SimpleWebserverUser>()
                    .Select(user => (user.UserName ?? "", user.Permissions.ToString(), user.Active.ToString() as string)));
                return entry;
            }
#endif

            var opcua = item.GetService<OpcUaUserManagement>();
            if (opcua is not null)
            {
                Fill(entry, "opcua", opcua.OpcUaUsers.Cast<OpcUaUser>()
                    .Select(user => (user.UserName ?? "", "", null as string)));
                return entry;
            }

            entry.Error = "no user-management feature on this device item";
        }
        catch (EngineeringException ex)
        {
            entry.Error = $"unavailable: {ex.Message}";
        }

        return entry;
    }

    private static void Fill(HmiDeviceItemUsersInfo entry, string kind, IEnumerable<(string Name, string Permissions, string? Active)> users)
    {
        entry.Kind = kind;
        foreach (var (name, permissions, active) in users)
        {
            entry.Users.Add(new HmiUserEntryInfo
            {
                Name = name,
                Permissions = permissions,
                Active = active,
            });
        }

        if (entry.Users.Count == 0)
        {
            entry.Error = "the user management holds no users";
        }
    }
}
