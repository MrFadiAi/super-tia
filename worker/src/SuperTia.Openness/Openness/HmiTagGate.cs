using System;
using System.Collections.Generic;
using System.Linq;
using SuperTia.Contracts;
using SuperTia.Merge.Hmi;

namespace SuperTia.Openness.Openness;

/// <summary>
/// Siemens-free gate logic for the HMI tag tools: internal/external classification, request
/// validation with honest capped messages, and bounded grouping. Link-compiled into the unit
/// tests (no Siemens references). Attribute-setability rules are the measured ones from
/// Merge/HmiWriter.cs MakeLike (the data type of an external tag follows from the PLC tag; the
/// scope of an external tag and the acquisition of an internal tag cannot be set).
/// </summary>
internal static class HmiTagGate
{
    /// <summary>The sentinel HmiReader uses for a tag with no PLC link.</summary>
    public const string InternalSentinel = "<Internal tag>";

    /// <summary>How many names a refusal may list before it caps.</summary>
    public const int NameCap = 15;

    public static string V16Refusal =>
        "HMI tag and HMI screen tools are not available on TIA Portal V16: V16 has no WinCC Unified. " +
        "Use TIA Portal V18 or V21 with a WinCC Unified panel.";

    public static bool IsInternal(string? connection) =>
        string.IsNullOrWhiteSpace(connection) || string.Equals(connection.Trim(), InternalSentinel, StringComparison.OrdinalIgnoreCase);

    /// <summary>The panel facts validation needs: names only, no Siemens types.</summary>
    public sealed class PanelContext
    {
        public List<string> Connections { get; set; } = new();
        public List<string> Tables { get; set; } = new();
        public List<string> TagNames { get; set; } = new();
    }

    /// <summary>An enum-name probe against a list of legal names (case-insensitive), Siemens-free.</summary>
    public static (bool ok, string legal) TryParseEnum(string value, IReadOnlyList<string> legal)
    {
        var match = legal.FirstOrDefault(n => string.Equals(n, value?.Trim(), StringComparison.OrdinalIgnoreCase));
        return (match is not null, match ?? "");
    }

    /// <summary>Access-mode names the tools accept (checked against the live enum in the worker).</summary>
    public static readonly string[] AccessModes = { "Low", "High", "ReadWrite", "Read", "Write" };

    /// <summary>Acquisition-mode names the tools accept.</summary>
    public static readonly string[] AcquisitionModes = { "Cyclic", "CyclicOnUse", "OnUsage", "Bipolar" };

    /// <summary>Internal-tag scope names the tools accept.</summary>
    public static readonly string[] TagScopes = { "Session", "System" };

    public static string CapList(IReadOnlyList<string> names)
    {
        var listed = names.Take(NameCap).ToList();
        var text = string.Join(", ", listed);
        return names.Count > NameCap ? text + $" (showing {NameCap} of {names.Count})" : text;
    }

    public static string ConnectionRefusal(string connection, IReadOnlyList<string> available) =>
        $"Unknown connection '{connection}'. Connections of the panel: " + CapList(available) + ".";

    public static string TagNotFoundMessage(string name, IReadOnlyList<string> available) =>
        $"HMI tag '{name}' not found on the panel. Tags: " +
        (available.Count == 0 ? "the panel has no tags." : CapList(available) + ".");

    public static string TagConflictMessage(string name, IReadOnlyList<string> available) =>
        $"An HMI tag named '{name}' already exists on the panel. " +
        (available.Count == 0 ? "" : "Existing tags: " + CapList(available) + ". ");

    /// <summary>Validate a create request against the panel. Null when acceptable.</summary>
    public static string? ValidateCreate(
        string? connection, string? plcTag, string? dataType, string? accessMode,
        string? scope, string? acquisitionMode, string? acquisitionCycle, PanelContext panel)
    {
        if (IsInternal(connection))
        {
            if (string.IsNullOrWhiteSpace(dataType))
                return "An internal HMI tag needs a dataType (it has no PLC tag to derive one from).";
            if (!string.IsNullOrWhiteSpace(plcTag) || !string.IsNullOrWhiteSpace(accessMode) ||
                !string.IsNullOrWhiteSpace(acquisitionCycle) || !string.IsNullOrWhiteSpace(acquisitionMode))
                return "An internal HMI tag cannot have a plcTag, an accessMode or an acquisition (it has no PLC link). " +
                       "For a PLC-linked tag pass connection + plcTag + accessMode.";
            if (!string.IsNullOrWhiteSpace(scope) && !TryParseEnum(scope, TagScopes).ok)
                return $"Unknown scope '{scope}'. Use one of: " + string.Join(", ", TagScopes) + ".";
            return null;
        }

        if (string.IsNullOrWhiteSpace(plcTag))
            return "An external HMI tag needs a plcTag (the PLC tag it reads/writes) and a connection.";
        if (string.IsNullOrWhiteSpace(accessMode))
            return "An external HMI tag needs an accessMode (e.g. Read, Write, ReadWrite).";
        if (!TryParseEnum(accessMode, AccessModes).ok)
            return $"Unknown accessMode '{accessMode}'. Use one of: " + string.Join(", ", AccessModes) + ".";
        if (!string.IsNullOrWhiteSpace(acquisitionMode) && !TryParseEnum(acquisitionMode, AcquisitionModes).ok)
            return $"Unknown acquisitionMode '{acquisitionMode}'. Use one of: " + string.Join(", ", AcquisitionModes) + ".";
        if (panel.Connections.Count > 0 && connection is not null &&
            !panel.Connections.Contains(connection.Trim(), StringComparer.OrdinalIgnoreCase))
            return ConnectionRefusal(connection.Trim(), panel.Connections);
        return null;
    }

    /// <summary>
    /// Validate an update request against the current tag: only passed attributes change, and the
    /// measured setability rules apply (external: dataType/scope not settable; internal:
    /// plcTag/accessMode/acquisition not settable; no switch between internal and external).
    /// </summary>
    public static string? ValidateUpdate(
        string? connection, string? plcTag, string? dataType, string? accessMode,
        string? scope, string? acquisitionMode, string? acquisitionCycle, PanelContext panel, bool currentInternal)
    {
        if (connection is not null && IsInternal(connection) != currentInternal)
            return "An HMI tag cannot switch between internal and external. Delete and recreate it instead.";
        if (!string.IsNullOrWhiteSpace(dataType) && !currentInternal)
            return "The dataType of an external tag follows from its PLC tag and cannot be set on its own (measured on TIA Portal V18).";
        if (!string.IsNullOrWhiteSpace(scope) && !currentInternal)
            return "The scope of an external tag cannot be set (measured on TIA Portal V18).";
        if (!string.IsNullOrWhiteSpace(acquisitionCycle) && currentInternal)
            return "The acquisition of an internal tag cannot be set (measured on TIA Portal V18).";
        if (!string.IsNullOrWhiteSpace(acquisitionMode) && currentInternal)
            return "The acquisition of an internal tag cannot be set (measured on TIA Portal V18).";
        if (!string.IsNullOrWhiteSpace(plcTag) && currentInternal)
            return "This tag is internal - it has no PLC link; pass dataType (and optional scope) instead of plcTag.";
        if (!string.IsNullOrWhiteSpace(accessMode) && currentInternal)
            return "An internal tag has no accessMode (it has no PLC link).";
        if (!currentInternal && !string.IsNullOrWhiteSpace(accessMode) && !TryParseEnum(accessMode, AccessModes).ok)
            return $"Unknown accessMode '{accessMode}'. Use one of: " + string.Join(", ", AccessModes) + ".";
        if (!currentInternal && !string.IsNullOrWhiteSpace(acquisitionMode) && !TryParseEnum(acquisitionMode, AcquisitionModes).ok)
            return $"Unknown acquisitionMode '{acquisitionMode}'. Use one of: " + string.Join(", ", AcquisitionModes) + ".";
        if (!currentInternal && !string.IsNullOrWhiteSpace(connection) && panel.Connections.Count > 0 &&
            !panel.Connections.Contains(connection.Trim(), StringComparer.OrdinalIgnoreCase))
            return ConnectionRefusal(connection.Trim(), panel.Connections);
        return null;
    }

    /// <summary>
    /// The wanted state for HmiWriter.MakeLike: the current tag with only the passed overrides
    /// applied, so MakeLike changes exactly what the caller named.
    /// </summary>
    public static HmiTagInfo BuildWanted(HmiTagInfo current, string? connection, string? plcTag, string? dataType,
        string? accessMode, string? scope, string? acquisitionMode, string? acquisitionCycle, string? comment)
    {
        var wanted = new HmiTagInfo
        {
            Name = current.Name,
            Table = current.Table,
            DataType = dataType is null ? current.DataType : dataType,
            AccessMode = accessMode is null ? current.AccessMode : accessMode,
            Connection = connection is null ? current.Connection : (IsInternal(connection) ? InternalSentinel : connection.Trim()),
            PlcTag = plcTag is null ? current.PlcTag : plcTag,
            Address = current.Address,
            Scope = scope is null ? current.Scope : scope,
            AcquisitionMode = acquisitionMode is null ? current.AcquisitionMode : acquisitionMode,
            AcquisitionCycle = acquisitionCycle is null ? current.AcquisitionCycle : acquisitionCycle,
            MaxLength = current.MaxLength,
            TagType = current.TagType,
        };
        if (comment is not null) wanted.Comment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["*"] = comment };
        return wanted;
    }

    /// <summary>
    /// Group a panel's flat tags by table, ordered by table name; optional table and name filters;
    /// capped at maxTags (default 200) with an honest truncated flag. A name filter serves as the
    /// existence probe: it answers just that tag, or a not-found message naming available tags.
    /// </summary>
    public static HmiTagsResultInfo BoundedTagTables(
        string deviceName, string softwareName, List<HmiConnectionEntryInfo> connections,
        List<HmiTagEntryInfo> tags, string? tableName, string? nameFilter, int? maxTags)
    {
        var result = new HmiTagsResultInfo
        {
            DeviceName = deviceName,
            SoftwareName = softwareName,
            Connections = connections,
        };
        var filtered = tags;
        if (!string.IsNullOrWhiteSpace(nameFilter))
        {
            var hit = tags.FirstOrDefault(t => string.Equals(t.Name, nameFilter, StringComparison.OrdinalIgnoreCase));
            if (hit is null)
            {
                result.NotFound = TagNotFoundMessage(nameFilter, tags.Select(t => t.Name).ToList());
                return result;
            }
            filtered = new List<HmiTagEntryInfo> { hit };
        }
        if (!string.IsNullOrWhiteSpace(tableName))
            filtered = filtered.Where(t => string.Equals(t.Table, tableName.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();

        var cap = maxTags is > 0 ? maxTags.Value : 200;
        result.TotalCount = filtered.Count;
        var taken = filtered
            .OrderBy(t => t.Table, StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .Take(cap)
            .ToList();
        if (filtered.Count > taken.Count) result.Truncated = true;
        foreach (var group in taken.GroupBy(t => t.Table, StringComparer.OrdinalIgnoreCase))
        {
            result.TagTables.Add(new HmiTagTableInfo
            {
                Name = group.Key,
                Tags = group.ToList(),
            });
        }
        return result;
    }
}
