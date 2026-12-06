using System;
using System.Collections.Generic;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using Sharp7;

namespace SuperTia.Openness.Openness;

/// <summary>
/// VALUE PROTECT — the "download only the code changes, DB values survive" solution built
/// around the Openness gap (the API has no keep-values knob; a software download always
/// reinitializes DBs). Around the Openness download, the PLC's global DBs are snapshotted
/// over the S7 protocol (Sharp7, ISO-on-TCP — the same network the download itself uses)
/// and written back byte-exactly afterwards. Invisible to the caller, per PLC, per download.
///
/// Structure safety: every DB's ONLINE byte size is captured at snapshot time and re-read
/// before the restore; a DB whose size changed (the download restructured it) is NOT
/// restored — stale bytes at a new layout would corrupt — it is named in the report and
/// keeps its fresh start values. Know-how protection is engineering-level only: S7 data
/// reads are unaffected.
/// </summary>
public static class PlcValueProtector
{
    public sealed class DbSnapshot
    {
        public string Name = "";
        public int Number;
        public byte[] Bytes = Array.Empty<byte>();
    }

    public sealed class Report
    {
        public string? Ip;
        public int Protected;
        public int Restored;
        public List<string> Skipped = new();
        public string? Error;
    }

    // S7-1200/1500 default: rack 0, slot 1 — works for the standard CPU families.
    private const int Rack = 0;
    private const int Slot = 1;

    // Generous read capacity: DBGet reports the true online size in its ref parameter and
    // we shrink to it. 64 KB covers every DB an S7-1200/1500 carousel program uses.
    private const int MaxDbBuffer = 65536;

    /// <summary>Snapshot every global DB's live bytes. An empty list with Report.Error set
    /// means the CPU could not be reached — the caller decides whether to proceed
    /// unprotected (the download itself still goes through Openness/TIA).</summary>
    public static List<DbSnapshot> Snapshot(Device device, PlcSoftware plcSoftware, Report report)
    {
        var ip = ResolveCpuIp(device);
        report.Ip = ip;
        if (ip is null)
        {
            report.Error = "CPU IP not found in the hardware configuration — value protect unavailable";
            return new List<DbSnapshot>();
        }

        var snapshots = new List<DbSnapshot>();
        var client = new S7Client();
        try
        {
            ApplyTimeouts(client);
            if (client.ConnectTo(ip, Rack, Slot) != 0)
            {
                report.Error = $"S7 connect to {ip} failed: {client.ErrorText(client.LastError())}";
                return snapshots;
            }

            foreach (var (name, number) in GlobalDbNumbers(plcSoftware))
            {
                // DBGet is the S7-1200-friendly route: it resolves the DB's online size
                // internally (GetAgBlockInfo, the code-block route, fails per-DB on many
                // S7-1200 firmwares — which silently produced an empty snapshot once).
                var size = MaxDbBuffer;
                var buffer = new byte[size];
                if (client.DBGet(number, buffer, ref size) != 0)
                {
                    report.Skipped.Add($"{name} (DB{number}: read failed — {client.ErrorText(client.LastError())})");
                    continue;
                }

                if (size <= 0)
                {
                    report.Skipped.Add($"{name} (DB{number}: zero size online)");
                    continue;
                }

                Array.Resize(ref buffer, size);
                snapshots.Add(new DbSnapshot { Name = name, Number = number, Bytes = buffer });
                Console.Error.WriteLine($"[DOWNLOAD] snapshot DB{number} '{name}': {size} bytes");
            }

            report.Protected = snapshots.Count;
            return snapshots;
        }
        finally
        {
            client.Disconnect();
        }
    }

    /// <summary>Write the snapshots back. Structure guard: re-read each DB's online size;
    /// a changed size means the download restructured the DB — skip it (old bytes at a new
    /// layout would corrupt) and name it.</summary>
    public static void Restore(Device device, List<DbSnapshot> snapshots, Report report)
    {
        if (snapshots.Count == 0)
        {
            return;
        }

        var ip = report.Ip ?? ResolveCpuIp(device);
        if (ip is null)
        {
            report.Skipped.Add("restore: CPU IP unavailable — values NOT restored after the download");
            return;
        }

        var client = new S7Client();
        try
        {
            ApplyTimeouts(client);
            if (client.ConnectTo(ip, Rack, Slot) != 0)
            {
                report.Skipped.Add($"restore: S7 connect to {ip} failed — {client.ErrorText(client.LastError())}. Values were NOT restored.");
                return;
            }

            foreach (var snapshot in snapshots)
            {
                // Structure guard via DBGet: its ref size reports the CURRENT online size.
                var currentSize = MaxDbBuffer;
                var probe = new byte[currentSize];
                if (client.DBGet(snapshot.Number, probe, ref currentSize) != 0 || currentSize != snapshot.Bytes.Length)
                {
                    report.Skipped.Add($"{snapshot.Name} (DB{snapshot.Number}: size changed by the download — kept new start values)");
                    continue;
                }

                var buffer = snapshot.Bytes;
                if (client.DBWrite(snapshot.Number, 0, buffer.Length, buffer) != 0)
                {
                    report.Skipped.Add($"{snapshot.Name} (DB{snapshot.Number}: write failed — {client.ErrorText(client.LastError())})");
                    continue;
                }

                report.Restored++;
                Console.Error.WriteLine($"[DOWNLOAD] restored DB{snapshot.Number} '{snapshot.Name}': {buffer.Length} bytes");
            }
        }
        finally
        {
            client.Disconnect();
        }
    }

    private static void ApplyTimeouts(S7Client client)
    {
        // 5 s send/receive patience — a busy CPU during a download window needs more than
        // the library default.
        var timeout = 5000;
        client.SetParam(Sharp7.S7Consts.p_i32_RecvTimeout, ref timeout);
        client.SetParam(Sharp7.S7Consts.p_i32_SendTimeout, ref timeout);
    }

    /// <summary>CPU IP from the hardware configuration: the first PROFINET node's Address
    /// attribute on the owning device.</summary>
    private static string? ResolveCpuIp(Device device)
    {
        try
        {
            var networkInterface = FindNetworkInterface(device);
            if (networkInterface is null)
            {
                return null;
            }

            foreach (Node node in networkInterface.Nodes)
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

    private static IEnumerable<(string Name, int Number)> GlobalDbNumbers(PlcSoftware plcSoftware)
    {
        var list = new List<(string, int)>();
        CollectGlobalDbNumbers(plcSoftware.BlockGroup, list);
        return list;
    }

    private static void CollectGlobalDbNumbers(PlcBlockGroup group, List<(string, int)> into)
    {
        foreach (var block in group.Blocks)
        {
            if (block is GlobalDB db)
            {
                try
                {
                    into.Add((db.Name, db.Number));
                }
                catch (EngineeringException) { /* skip unreadable */ }
            }
        }

        foreach (var child in group.Groups)
        {
            CollectGlobalDbNumbers(child, into);
        }
    }
}
