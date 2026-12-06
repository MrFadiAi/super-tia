using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.Tags;
using Siemens.Engineering.SW.Types;
using SuperTia.Merge.Model;

namespace SuperTia.Openness.Merge;

/// <summary>One PLC software container of the project.</summary>
public sealed class PlcSoftwareHandle
{
    internal PlcSoftwareHandle(string deviceName, string plcName, PlcSoftware software)
    {
        DeviceName = deviceName;
        PlcName = plcName;
        Software = software;
    }

    /// <summary>Name of the device; often differs from the PLC software name when PLCs were copied.</summary>
    public string DeviceName { get; }

    /// <summary>PLC software name, for example PLF-02A-PLC. This is the name TiaMerge works with.</summary>
    public string PlcName { get; }

    /// <summary>Family from tiamerge.json; empty until the caller sets it.</summary>
    public string Family { get; set; } = "";

    public PlcSoftware Software { get; }
}

/// <summary>One exportable object of a PLC, with the action that exports it.</summary>
public sealed class ObjectHandle
{
    internal ObjectHandle(ObjectKind kind, string blockType, string language, int number, string groupPath, string name,
        string modified, bool exportable, ExportStatus status, string reason, Action<FileInfo> export)
    {
        Kind = kind;
        BlockType = blockType;
        Language = language;
        Number = number;
        GroupPath = groupPath;
        Name = name;
        Modified = modified;
        IsExportable = exportable;
        NotExportableStatus = status;
        NotExportableReason = reason;
        Export = export;
    }

    public ObjectKind Kind { get; }
    public string BlockType { get; }
    public string Language { get; }
    public int Number { get; }
    public string GroupPath { get; }
    public string Name { get; }

    /// <summary>ModifiedDate of a block, the same date for a data type, ModifiedTimeStamp of a tag table, as "yyyy-MM-dd HH:mm:ss"; empty when TIA Portal does not give one.</summary>
    public string Modified { get; }

    /// <summary>False when Openness refuses to export the object (inconsistent or know-how protected).</summary>
    public bool IsExportable { get; }
    public ExportStatus NotExportableStatus { get; }
    public string NotExportableReason { get; }

    /// <summary>Exports the object as XML with ExportOptions.None and DocumentInfoOptions.None.</summary>
    public Action<FileInfo> Export { get; }
}

public static class Inventory
{

    /// <summary>Every PLC software of the project, ordered by PLC software name.</summary>
    public static List<PlcSoftwareHandle> FindPlcSoftware(TiaSession session)
    {
        var result = new List<PlcSoftwareHandle>();
        foreach (var device in session.Project.Devices)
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
                    if (container != null && container.Software is PlcSoftware software)
                        result.Add(new PlcSoftwareHandle(device.Name, software.Name, software));
                }
                catch (EngineeringException ex)
                {
                    // One device item that cannot be read (for example a partly configured device) must not
                    // hide every PLC of the project.
                    session.Log("Skipped device item '" + device.Name + " / " + item.Name + "' (not a readable PLC): " + ex.Message);
                }
            }
        }
        return result.OrderBy(p => p.PlcName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>All blocks, PLC data types and tag tables of one PLC, including those in nested groups.</summary>
    public static List<ObjectHandle> ListObjects(PlcSoftwareHandle plc)
    {
        var result = new List<ObjectHandle>();

        var blockGroups = new Stack<KeyValuePair<string, PlcBlockGroup>>();
        blockGroups.Push(new KeyValuePair<string, PlcBlockGroup>("", plc.Software.BlockGroup));
        while (blockGroups.Count > 0)
        {
            var group = blockGroups.Pop();
            foreach (var child in group.Value.Groups)
                blockGroups.Push(new KeyValuePair<string, PlcBlockGroup>(Join(group.Key, child.Name), child));
            foreach (var block in group.Value.Blocks)
            {
                var knowHow = block.IsKnowHowProtected;
                var modified = "";
                try { modified = block.ModifiedDate.ToString("yyyy-MM-dd HH:mm:ss"); }
                catch (EngineeringException) { }
                result.Add(new ObjectHandle(ObjectKind.Block, BlockTypeName(block), block.ProgrammingLanguage.ToString(),
                    block.Number, group.Key, block.Name, modified,
                    exportable: block.IsConsistent && !knowHow,
                    status: knowHow ? ExportStatus.Unsupported : ExportStatus.Inconsistent,
                    reason: knowHow ? "know-how protected" : "inconsistent (not compiled)",
                    export: file => TiaExport.Export(block, file)));
            }
        }

        var typeGroups = new Stack<KeyValuePair<string, PlcTypeGroup>>();
        typeGroups.Push(new KeyValuePair<string, PlcTypeGroup>("", plc.Software.TypeGroup));
        while (typeGroups.Count > 0)
        {
            var group = typeGroups.Pop();
            foreach (var child in group.Value.Groups)
                typeGroups.Push(new KeyValuePair<string, PlcTypeGroup>(Join(group.Key, child.Name), child));
            foreach (var plcType in group.Value.Types)
            {
                var knowHow = plcType.IsKnowHowProtected;
                result.Add(new ObjectHandle(ObjectKind.Type, "", "", 0, group.Key, plcType.Name, AttributeDate(plcType, "ModifiedDate"),
                    exportable: plcType.IsConsistent && !knowHow,
                    status: knowHow ? ExportStatus.Unsupported : ExportStatus.Inconsistent,
                    reason: knowHow ? "know-how protected" : "inconsistent (not compiled)",
                    export: file => TiaExport.Export(plcType, file)));
            }
        }

        var tableGroups = new Stack<KeyValuePair<string, PlcTagTableGroup>>();
        tableGroups.Push(new KeyValuePair<string, PlcTagTableGroup>("", plc.Software.TagTableGroup));
        while (tableGroups.Count > 0)
        {
            var group = tableGroups.Pop();
            foreach (var child in group.Value.Groups)
                tableGroups.Push(new KeyValuePair<string, PlcTagTableGroup>(Join(group.Key, child.Name), child));
            foreach (var table in group.Value.TagTables)
                result.Add(new ObjectHandle(ObjectKind.TagTable, "", "", 0, group.Key, table.Name, AttributeDate(table, "ModifiedTimeStamp"),
                    exportable: true, status: ExportStatus.Failed, reason: "",
                    export: file => TiaExport.Export(table, file)));
        }
        return result;
    }

    /// <summary>
    /// A date attribute of an object ("yyyy-MM-dd HH:mm:ss"), read through GetAttribute: blocks carry
    /// "ModifiedDate", tag tables "ModifiedTimeStamp". Empty when TIA Portal refuses the attribute or gives
    /// nothing readable, which makes the object always export (the incremental reading never reuses it).
    /// </summary>
    private static string AttributeDate(IEngineeringObject obj, string attribute)
    {
        try
        {
            var value = obj.GetAttribute(attribute);
            return value == null ? "" : Convert.ToDateTime(value).ToString("yyyy-MM-dd HH:mm:ss");
        }
        catch (EngineeringException) { return ""; }
        catch (Exception ex) when (ex is InvalidCastException || ex is FormatException) { return ""; }
    }

    private static string Join(string parent, string name) => parent.Length == 0 ? name : parent + "/" + name;

    private static string BlockTypeName(PlcBlock block) =>
        block is OB ? "OB" : block is FB ? "FB" : block is FC ? "FC"
        : block is GlobalDB ? "GlobalDB" : block is InstanceDB ? "InstanceDB" : block.GetType().Name;
}
