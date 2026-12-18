#if !LEGACY_TIA_V16
// TIA Portal V16 has no WinCC Unified: this file is only compiled for V18 and V21 (see TiaHmiEngine.V16.cs).
using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.HmiUnified.HmiConnections;
using Siemens.Engineering.HmiUnified.HmiTags;
using SuperTia.Merge.Hmi;
using SuperTia.Merge.Window;

namespace SuperTia.Openness.Merge;

/// <summary>One WinCC Unified panel of the project.</summary>
public sealed class HmiSoftwareHandle
{
    internal HmiSoftwareHandle(string deviceName, HmiSoftware software)
    {
        DeviceName = deviceName;
        Software = software;
    }

    /// <summary>The device name of the panel: what TiaMerge calls it by.</summary>
    public string DeviceName { get; }

    public HmiSoftware Software { get; }
}

/// <summary>Finds the Unified panels of the open project and reads their connections and tags. It writes nothing.</summary>
public static class HmiInventory
{
    /// <summary>Every WinCC Unified panel of the project, ordered by device name.</summary>
    public static List<HmiSoftwareHandle> Find(TiaSession session) => Find(session.Project, session.Log);

    /// <summary>Every WinCC Unified panel of a project (direct-project overload for the HMI tag tools).</summary>
    public static List<HmiSoftwareHandle> Find(Project project, Action<string>? log = null)
    {
        var result = new List<HmiSoftwareHandle>();
        foreach (var device in project.Devices)
        {
            var stack = new Stack<DeviceItem>();
            foreach (var item in device.DeviceItems) stack.Push(item);
            while (stack.Count > 0)
            {
                var item = stack.Pop();
                foreach (var child in item.DeviceItems) stack.Push(child);
                try
                {
                    var container = item.GetService<SoftwareContainer>();
                    if (container == null) continue;
                    if (container.Software is HmiSoftware software) result.Add(new HmiSoftwareHandle(device.Name, software));
                }
                catch (EngineeringException ex)
                {
                    // One device item that cannot be read must not hide every panel of the project.
                    log?.Invoke("Skipped device item '" + device.Name + " / " + item.Name + "' (not a readable HMI): " + ex.Message);
                }
            }
        }
        return result.OrderBy(h => h.DeviceName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The panel with a device name; a <see cref="WindowException"/> when the project has none.</summary>
    public static HmiSoftwareHandle Find(TiaSession session, string deviceName) =>
        Find(session.Project, deviceName, session.Log);

    /// <summary>
    /// The panels with the given device names, from ONE walk over the project's devices: a walk per panel
    /// re-enumerated the whole device tree per job (measured 2026-12-18: 24 walks per copy). Order follows the
    /// names; a <see cref="WindowException"/> when a name has no panel.
    /// </summary>
    public static List<HmiSoftwareHandle> Find(TiaSession session, IEnumerable<string> deviceNames)
    {
        var byName = Find(session).ToDictionary(h => h.DeviceName, StringComparer.OrdinalIgnoreCase);
        var handles = new List<HmiSoftwareHandle>();
        foreach (var name in deviceNames)
        {
            if (!byName.TryGetValue(name, out var handle))
                throw new WindowException("This project has no HMI named '" + name + "' any more. Read the HMIs again.");
            handles.Add(handle);
        }
        return handles;
    }

    /// <summary>The panel with a device name; a <see cref="WindowException"/> when the project has none.</summary>
    public static HmiSoftwareHandle Find(Project project, string deviceName, Action<string>? log = null)
    {
        var handle = Find(project, log).FirstOrDefault(h => string.Equals(h.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase));
        if (handle == null) throw new WindowException("This project has no HMI named '" + deviceName + "' any more. Read the HMIs again.");
        return handle;
    }
}

public static class HmiReader
{
    /// <summary>
    /// The connections and the tags of one panel. Of a connection only the name, the partner and the station
    /// are read: the driver properties of a connection are never read (that made a headless TIA Portal crash),
    /// and of a tag never its attribute list.
    /// </summary>
    public static HmiInfo Read(HmiSoftwareHandle hmi)
    {
        var info = new HmiInfo { Name = hmi.DeviceName, SoftwareName = hmi.Software.Name };
        foreach (HmiConnection connection in hmi.Software.Connections)
            info.Connections.Add(new HmiConnectionInfo { Name = connection.Name ?? "", Partner = connection.Partner ?? "", Station = connection.Station ?? "" });
        foreach (HmiTag tag in hmi.Software.Tags) info.Tags.Add(ReadTag(tag));
        return info;
    }

    /// <summary>One tag with everything TiaMerge compares.</summary>
    public static HmiTagInfo ReadTag(HmiTag tag)
    {
        var info = new HmiTagInfo
        {
            Name = tag.Name ?? "",
            Table = tag.TagTableName ?? "",
            DataType = tag.DataType ?? "",
            AccessMode = tag.AccessMode.ToString(),
            Connection = tag.Connection ?? "",
            PlcTag = tag.PlcTag ?? "",
            Address = tag.Address ?? "",
            Scope = tag.Scope.ToString(),
            AcquisitionMode = tag.AcquisitionMode.ToString(),
            AcquisitionCycle = tag.AcquisitionCycle ?? "",
            MaxLength = tag.MaxLength.ToString(),
            TagType = tag.TagType.ToString()
        };
        foreach (MultilingualTextItem item in tag.Comment.Items)
        {
            var culture = item.Language.Culture.Name;
            if (culture.Length > 0) info.Comment[culture] = item.Text ?? "";
        }
        return info;
    }

    /// <summary>The tag of a panel by name, in any letter case; null when the panel has none.</summary>
    public static HmiTag? FindTag(HmiSoftware software, string name)
    {
        try { return software.Tags.Find(name); }
        // A TIA Portal that stopped answering is not "the panel has no such tag": that exception goes out, also
        // when a panel is put back (otherwise every made tag would count as removed while it is still there).
        catch (EngineeringException ex) when (!HmiPanel.PortalGone(ex)) { return null; }
    }
}
#endif
