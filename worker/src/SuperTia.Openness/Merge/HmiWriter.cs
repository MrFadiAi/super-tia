#if !LEGACY_TIA_V16
// TIA Portal V16 has no WinCC Unified: this file is only compiled for V18 and V21 (see TiaHmiEngine.V16.cs).
using Siemens.Engineering;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.HmiUnified.HmiTags;
using SuperTia.Merge.Hmi;

namespace SuperTia.Openness.Merge;

/// <summary>
/// The tags of one Unified panel: writing them the way a plan says, checking a panel before the first write, and
/// putting a panel back. What happens is decided in <see cref="HmiPanelCopy"/>, which is tested without TIA
/// Portal; this class knows the calls of V18 and the order it needs.
/// </summary>
public static class HmiWriter
{
    /// <summary>
    /// Writes the journal of the panel, makes and changes its tags, and reads every touched tag back. When
    /// anything fails, the panel is put back as far as that went and an <see cref="HmiPanelFailedException"/>
    /// says why. When TIA Portal stops answering, an <see cref="HmiPanelException"/> goes out.
    /// </summary>
    public static void Apply(HmiSoftwareHandle hmi, HmiPlan plan, HmiPlanTarget target, HmiPlanStore store, Action<string> log, Action<HmiCopyPhase> phase) =>
        HmiPanelCopy.Apply(new HmiPanel(hmi.Software), plan, target, store, log, phase);

    /// <summary>
    /// Puts a panel back from the journal of its copy. The operations of the plan say what the tags were before
    /// the copy: after the undo every tag is read back and must be as it was.
    /// </summary>
    public static void Undo(HmiSoftwareHandle hmi, HmiPlanTarget target, HmiJournal journal, HmiPlanStore store, Action<string> log) =>
        HmiPanelCopy.Undo(new HmiPanel(hmi.Software), target, journal, store, log);

    /// <summary>
    /// What changed on the panel since the reading, where the copy touches it: its connections, and the tags the
    /// copy makes (they must not be there yet) or changes (they must be as before). Null when nothing did.
    /// The other tags of the panel are not read again: the copy does not write them, and reading a whole panel
    /// takes 20 seconds. The tags are taken from ONE enumeration of the panel's tags: a by-name find per
    /// operation cost a COM round trip each and made this check take 2.5 minutes over 23 panels
    /// (measured 2026-12-18); from one pass it costs seconds.
    /// </summary>
    public static string? WhatChangedSince(HmiSoftwareHandle hmi, HmiPlanTarget target)
    {
        var connections = new HmiInfo { Name = hmi.DeviceName };
        foreach (var connection in hmi.Software.Connections)
            connections.Connections.Add(new HmiConnectionInfo { Name = connection.Name ?? "", Partner = connection.Partner ?? "", Station = connection.Station ?? "" });
        if (HmiFingerprint.Connections(connections) != target.ConnectionsFingerprint)
            return "its connections are not those of the reading: " + string.Join(", ", connections.Connections.Select(c => c.Name + " (" + c.Partner + ")"));
        // One enumeration of the panel's tags instead of a COM find per operation. A tag is never looked
        // up by name again: created tags must be ABSENT (a membership check on the map) and changed tags
        // are read straight from the map.
        var tags = new Dictionary<string, HmiTag>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (HmiTag tag in hmi.Software.Tags)
            {
                var name = tag.Name ?? "";
                if (!tags.ContainsKey(name)) tags[name] = tag;
            }
        }
        catch (Exception ex) { throw HmiPanel.Translate(ex); }

        HmiTagInfo ReadNow(HmiTag tag)
        {
            try { return HmiReader.ReadTag(tag); }
            catch (Exception ex) { throw HmiPanel.Translate(ex); }
        }

        foreach (var operation in target.Operations)
        {
            if (operation.Create)
            {
                if (tags.ContainsKey(operation.Name)) return "the tag " + operation.Name + " is on the panel now";
                continue;
            }
            if (!tags.TryGetValue(operation.Name, out var tag)) return "the tag " + operation.Name + " is not on the panel any more";
            if (operation.Before == null) return "the tag " + operation.Name + " has no state of the reading";
            var differences = HmiTagCompare.Differences(operation.Before, ReadNow(tag), operation.Before.Connection);
            if (differences.Count > 0)
                return "the tag " + operation.Name + " is not as it was read: " + string.Join(", ", differences.Select(d =>
                    d.Property + " is '" + d.Old + "' instead of '" + d.New + "'"));
        }
        return null;
    }

    /// <summary>
    /// Makes a tag (new or existing) as wanted, setting only what differs. The order is the law of V18 (measured on
    /// the project copy, 2026-11-27): the connection first, then the access mode and the PLC tag; the data type
    /// follows from the PLC tag and cannot be set on its own. Public for the test host of the project copy.
    /// </summary>
    public static void MakeLike(HmiTag tag, HmiTagInfo wanted)
    {
        // The connection first: without one V18 does not let the access mode and the PLC tag be set.
        if (!Same(tag.Connection, wanted.Connection)) tag.Connection = wanted.Connection;
        if (wanted.IsInternal)
        {
            // An internal tag: its data type and its scope. Its acquisition cannot be set (measured: "not allowed for disabled fields").
            if (!Same(tag.DataType, wanted.DataType)) tag.DataType = wanted.DataType;
            if (!string.IsNullOrEmpty(wanted.Scope) && !Same(tag.Scope.ToString(), wanted.Scope)) tag.Scope = Parse<HmiTagScope>(wanted.Scope);
        }
        else
        {
            // An external tag: the access mode, then the PLC tag (the data type follows from it), then its acquisition.
            if (!string.IsNullOrEmpty(wanted.AccessMode) && !Same(tag.AccessMode.ToString(), wanted.AccessMode)) tag.AccessMode = Parse<HmiAccessMode>(wanted.AccessMode);
            if (!Same(tag.PlcTag, wanted.PlcTag)) tag.PlcTag = wanted.PlcTag;
            if (!string.IsNullOrEmpty(wanted.AcquisitionMode) && !Same(tag.AcquisitionMode.ToString(), wanted.AcquisitionMode)) tag.AcquisitionMode = Parse<HmiAcquisitionMode>(wanted.AcquisitionMode);
            if (!Same(tag.AcquisitionCycle, wanted.AcquisitionCycle)) tag.AcquisitionCycle = wanted.AcquisitionCycle;
        }
        // The address when it differs. An address that must go (the tag had none before the copy) is tried: when
        // V18 does not allow it on this tag, the address stays and the read-back says so.
        if (!Same(tag.Address, wanted.Address))
        {
            try
            {
                tag.Address = wanted.Address;
            }
            catch (EngineeringException) when (wanted.Address.Length == 0)
            {
                // Left as it is: the check after the copy, or the read-back after the undo, names it.
            }
        }
        // The scope of an external tag and the maximum length cannot be set.
        // The comment, in the languages the panel knows.
        foreach (MultilingualTextItem item in tag.Comment.Items)
        {
            wanted.Comment.TryGetValue(item.Language.Culture.Name, out var text);
            if (!Same(item.Text ?? "", text ?? "")) item.Text = text ?? "";
        }
    }

    private static TEnum Parse<TEnum>(string value) where TEnum : struct => (TEnum)Enum.Parse(typeof(TEnum), value, true);

    private static bool Same(string a, string b) => string.Equals(a ?? "", b ?? "", StringComparison.Ordinal);
}
#endif
