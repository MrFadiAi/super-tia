#if !LEGACY_TIA_V16
// TIA Portal V16 has no WinCC Unified: every body here refuses honestly on the V16 build
// (see HmiTagGate.V16Refusal); the real bodies compile for V18 and V21 only.
using System.Text.Json;
using System.Text.Json.Serialization;
using SuperTia.Contracts;
using SuperTia.Merge.Hmi;
using Siemens.Engineering.HmiUnified.HmiTags;
using SuperTia.Merge.Window;
using SuperTia.Openness.Openness;
using HmiInventory = SuperTia.Openness.Merge.HmiInventory;
using HmiPanel = SuperTia.Openness.Merge.HmiPanel;
using HmiReader = SuperTia.Openness.Merge.HmiReader;
using HmiSoftwareHandle = SuperTia.Openness.Merge.HmiSoftwareHandle;
using WorkerTiaPortalSession = SuperTia.Openness.Openness.TiaPortalSession;

namespace SuperTia.Openness;

/// <summary>
/// Worker bodies of the HMI tag tools (list_hmi_tags, create/update/delete_hmi_tag,
/// delete_hmi_screen): reuse the merge-proven read/write paths (HmiInventory/HmiReader/HmiWriter/
/// HmiPanel) instead of touching Siemens types directly, keep every crash rule the merge code paid
/// for (never a tag's attribute list, never a connection's driver properties), and answer through
/// the same WorkerResponse shapes as the sibling handlers in Program.cs.
/// </summary>
internal static class HmiTagOps
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static WorkerResponse Fail(string error) => new() { Success = false, Error = error };

    private static WorkerResponse Ok(object payload) =>
        new() { Success = true, Payload = JsonSerializer.Serialize(payload, JsonOptions) };

    private static WorkerResponse Session(WorkerRequest request, out HmiSoftwareHandle panel, out WorkerTiaPortalSession session)
    {
        panel = null!;
        session = null!;
        if (string.IsNullOrWhiteSpace(request.DeviceName))
            return Fail("deviceName is required. Specify the WinCC Unified HMI device to read.");

        session = new WorkerTiaPortalSession(request.AllowTiaConfirmations, request.TiaVersion);
        session.EnsureConnected();
        if (!string.IsNullOrEmpty(request.ProjectPath)) session.OpenProject(request.ProjectPath!);
        if (session.Project is null)
            return Fail("No project is open. Provide a projectPath argument or open a project in TIA Portal.");

        try
        {
            panel = HmiInventory.Find(session.Project!, request.DeviceName!);
            return null!;
        }
        catch (WindowException ex)
        {
            return Fail(ex.Message);
        }
    }

    /// <summary>list_hmi_tags: the panel's connections and tags, grouped by table, bounded.</summary>
    public static WorkerResponse List(WorkerRequest request)
    {
        var fail = Session(request, out var panel, out _);
        if (fail is not null) return fail;
        try
        {
            var hmi = HmiReader.Read(panel);
            return Ok(HmiTagGate.BoundedTagTables(
                panel.DeviceName,
                hmi.SoftwareName,
                hmi.Connections.Select(c => new HmiConnectionEntryInfo { Name = c.Name, Partner = c.Partner, Station = c.Station }).ToList(),
                hmi.Tags.Select(ToEntry).ToList(),
                request.TagTableName, request.Name, request.MaxTags));
        }
        catch (Exception ex)
        {
            return Fail(Translate(ex));
        }
    }

    /// <summary>Read one tag entry (a name filter through the gate answers just that tag or NotFound).</summary>
    public static WorkerResponse ReadTagEntry(WorkerRequest request, HmiSoftwareHandle panel, string name)
    {
        var hmi = HmiReader.Read(panel);
        return Ok(HmiTagGate.BoundedTagTables(
            panel.DeviceName, hmi.SoftwareName,
            hmi.Connections.Select(c => new HmiConnectionEntryInfo { Name = c.Name, Partner = c.Partner, Station = c.Station }).ToList(),
            hmi.Tags.Select(ToEntry).ToList(),
            null, name, null));
    }

    private static HmiTagEntryInfo ToEntry(HmiTagInfo t)
    {
        var entry = new HmiTagEntryInfo
        {
            Name = t.Name, Table = t.Table, DataType = t.DataType, AccessMode = t.AccessMode,
            Connection = t.Connection, PlcTag = t.PlcTag, Address = t.Address, Scope = t.Scope,
            AcquisitionMode = t.AcquisitionMode, AcquisitionCycle = t.AcquisitionCycle,
            MaxLength = t.MaxLength, TagType = t.TagType,
            Comment = new Dictionary<string, string>(t.Comment, StringComparer.OrdinalIgnoreCase),
            Internal = HmiTagGate.IsInternal(t.Connection),
        };
        return entry;
    }

    private static string Translate(Exception ex)
    {
        var inner = ex;
        while (inner.InnerException != null) inner = inner.InnerException;
        return inner.Message;
    }

    /// <summary>create_hmi_tag / update_hmi_tag / delete_hmi_tag (request.Method picks the op).</summary>
    public static WorkerResponse Mutate(WorkerRequest request)
    {
        if (!request.Confirm)
            return Fail("Operation not confirmed. Set confirm=true to proceed with the HMI tag operation.");

        var fail = Session(request, out var panel, out var session);
        if (fail is not null) return fail;
        if (string.IsNullOrWhiteSpace(request.Name))
            return Fail("name is required. Specify the HMI tag to operate on.");

        try
        {
            var hmi = HmiReader.Read(panel);
            var gate = new HmiTagGate.PanelContext
            {
                Connections = hmi.Connections.Select(c => c.Name).ToList(),
                Tables = hmi.Tags.Select(t => t.Table).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                TagNames = hmi.Tags.Select(t => t.Name).ToList(),
            };
            var software = panel.Software;
            var existing = HmiReader.FindTag(software, request.Name!);

            if (request.Method == "create_hmi_tag")
            {
                return CreateTag(request, panel, gate, existing);
            }
            if (existing is null)
                return Fail(HmiTagGate.TagNotFoundMessage(request.Name!, gate.TagNames));
            if (request.Method == "delete_hmi_tag")
                return DeleteTag(request, session, panel, existing);
            return UpdateTag(request, panel, gate, HmiReader.ReadTag(existing));
        }
        catch (Exception ex)
        {
            return Fail(Translate(ex));
        }
    }

    private static WorkerResponse CreateTag(WorkerRequest request, HmiSoftwareHandle panel, HmiTagGate.PanelContext gate, HmiTag? existing)
    {
        if (existing is not null)
            return Fail(HmiTagGate.TagConflictMessage(request.Name!, gate.TagNames));
        var table = string.IsNullOrWhiteSpace(request.TagTableName) ? "Default" : request.TagTableName!.Trim();
        var tableError = TableCheck(panel, gate, table);
        if (tableError is not null) return Fail(tableError);
        var validation = HmiTagGate.ValidateCreate(request.Connection, request.PlcTag, request.DataType, request.AccessMode,
            request.Scope, request.AcquisitionMode, request.AcquisitionCycle, gate);
        if (validation is not null) return Fail(validation);
        var hmi = HmiReader.Read(panel);
        var wanted = WantedForCreate(request, hmi);
        var mergePanel = new HmiPanel(panel.Software);
        mergePanel.CreateTag(request.Name!, table);
        mergePanel.MakeLike(request.Name!, wanted);
        return ReadBack(request, mergePanel, "created", wanted);
    }

    private static WorkerResponse UpdateTag(WorkerRequest request, HmiSoftwareHandle panel, HmiTagGate.PanelContext gate, HmiTagInfo current)
    {
        var currentInternal = HmiTagGate.IsInternal(current.Connection);
        var updateError = HmiTagGate.ValidateUpdate(request.Connection, request.PlcTag, request.DataType, request.AccessMode,
            request.Scope, request.AcquisitionMode, request.AcquisitionCycle, gate, currentInternal);
        if (updateError is not null) return Fail(updateError);
        var wanted = HmiTagGate.BuildWanted(current, request.Connection, request.PlcTag, request.DataType, request.AccessMode,
            request.Scope, request.AcquisitionMode, request.AcquisitionCycle, request.Comment);
        var mergePanel = new HmiPanel(panel.Software);
        mergePanel.MakeLike(request.Name!, wanted);
        return ReadBack(request, mergePanel, "updated", wanted);
    }

    /// <summary>
    /// Delete one tag: the screen usage scan is informational (direct bindings and animations only -
    /// script-driven use is invisible), so it never blocks; it names what the tag was bound to.
    /// </summary>
    private static WorkerResponse DeleteTag(WorkerRequest request, WorkerTiaPortalSession session, HmiSoftwareHandle panel, HmiTag existing)
    {
        var usage = ScreenUsage(session, request);
        var mergePanel = new HmiPanel(panel.Software);
        mergePanel.DeleteTag(request.Name!);
        if (HmiReader.FindTag(panel.Software, request.Name!) is not null)
            return Fail("The tag was not deleted (TIA Portal refused); read the panel again to see its state.");
        return Ok(new
        {
            deleted = request.Name,
            usage = usage,
            note = "The usage list is informational: direct bindings and animations only - script-driven use is invisible to this check.",
        });
    }

    private static WorkerResponse ReadBack(WorkerRequest request, HmiPanel mergePanel, string what, HmiTagInfo wanted)
    {
        // Through the adapter, not by name: the adapter made or touched this tag, so it is already in hand.
        var readBack = mergePanel.FindTag(request.Name!);
        if (readBack is null) return Fail("The tag is not on the panel any more after the write; read the panel again.");
        var remaining = SuperTia.Merge.Hmi.HmiTagCompare.Differences(readBack, wanted, wanted.Connection).ToList();
        return Ok(new
        {
            op = what,
            tag = ToEntry(readBack),
            remainingDifferences = remaining.Select(d => new { property = d.Property, wanted = d.New, readBack = d.Old }).ToList(),
            note = "remainingDifferences lists attributes TIA Portal did not take (e.g. a refused address clear); everything else matched.",
        });
    }

    /// <summary>The comment goes to every culture the panel already knows (taken from an existing tag).</summary>
    private static HmiTagInfo WantedForCreate(WorkerRequest request, HmiInfo hmi)
    {
        var cultures = hmi.Tags.SelectMany(t => t.Comment.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var wanted = new HmiTagInfo
        {
            Name = request.Name!,
            Table = string.IsNullOrWhiteSpace(request.TagTableName) ? "Default" : request.TagTableName!.Trim(),
            Connection = HmiTagGate.IsInternal(request.Connection) ? HmiTagGate.InternalSentinel : request.Connection!.Trim(),
            PlcTag = request.PlcTag ?? "",
            DataType = request.DataType ?? "",
            AccessMode = request.AccessMode ?? "",
            Scope = request.Scope ?? "",
            AcquisitionMode = request.AcquisitionMode ?? "",
            AcquisitionCycle = request.AcquisitionCycle ?? "",
        };
        if (!string.IsNullOrWhiteSpace(request.Comment))
            foreach (var culture in cultures) wanted.Comment[culture] = request.Comment;
        return wanted;
    }

    private static string? TableCheck(HmiSoftwareHandle panel, HmiTagGate.PanelContext gate, string table)
    {
        if (gate.Tables.Contains(table, StringComparer.OrdinalIgnoreCase)) return null;
        if (!panel.Software.TagTables.Any(t => string.Equals(t.Name, table, StringComparison.OrdinalIgnoreCase)))
            return "Unknown tag table '" + table + "'. Tables of the panel: " + HmiTagGate.CapList(gate.Tables) + ".";
        return null;
    }

    /// <summary>The screen usage of one tag: bounded trace over the panel's screens.</summary>
    private static object ScreenUsage(WorkerTiaPortalSession session, WorkerRequest request)
    {
        var trace = HmiTagTracer.Trace(session.Project, request.ProjectPath, request.DeviceName, null, null);
        var hits = trace.Traces
            .Where(t => string.Equals(t.Tag, request.Name, StringComparison.OrdinalIgnoreCase))
            .Select(t => new { screen = t.ScreenName, element = t.ElementName, elementType = t.ElementType, via = t.Source, property = t.PropertyName })
            .Take(HmiTagGate.NameCap)
            .ToList();
        var total = trace.Traces.Count(t => string.Equals(t.Tag, request.Name, StringComparison.OrdinalIgnoreCase));
        return new
        {
            screensScanned = trace.ScreenCount,
            usageCount = total,
            usage = hits,
        };
    }

    /// <summary>
    /// delete_hmi_screen: one screen of a Unified panel (typed HmiScreenBase.Delete on V18/V21).
    /// No usage check is possible via the Openness API - navigation links and faceplate references
    /// to a deleted screen are not enumerable; the preview states this, nothing can promise it.
    /// </summary>
    public static WorkerResponse DeleteScreen(WorkerRequest request)
    {
        if (!request.Confirm)
            return Fail("Operation not confirmed. Set confirm=true to proceed with the HMI screen deletion.");

        var fail = Session(request, out var panel, out _);
        if (fail is not null) return fail;
        if (string.IsNullOrWhiteSpace(request.ScreenName))
            return Fail("screenName is required. Specify the screen to delete.");

        try
        {
            var screens = panel.Software.Screens;
            var available = screens.Cast<Siemens.Engineering.HmiUnified.UI.Screens.HmiScreen>()
                .Select(s => s.Name ?? "").Where(n => n.Length > 0).ToList();
            var screen = screens.Cast<Siemens.Engineering.HmiUnified.UI.Screens.HmiScreen>()
                .FirstOrDefault(s => string.Equals(s.Name, request.ScreenName, StringComparison.OrdinalIgnoreCase));
            if (screen is null)
                return Fail(SuperTia.Openness.Openness.HmiScreenGate.BuildScreenNotFoundMessage(request.ScreenName!, request.DeviceName!, available));
            screen.Delete();
            var after = screens.Cast<Siemens.Engineering.HmiUnified.UI.Screens.HmiScreen>()
                .FirstOrDefault(s => string.Equals(s.Name, request.ScreenName, StringComparison.OrdinalIgnoreCase));
            if (after is not null)
                return Fail("The screen was not deleted (TIA Portal refused); read the panel again to see its state.");
            return Ok(new
            {
                deleted = request.ScreenName,
                device = request.DeviceName,
                note = "Screens that linked to this one (navigation, faceplates) are not enumerable via the Openness API - check them in TIA Portal.",
            });
        }
        catch (Exception ex)
        {
            return Fail(Translate(ex));
        }
    }
}
#endif

#if LEGACY_TIA_V16
// V16 stub: TIA Portal V16 has no WinCC Unified, so the HMI tag and screen tools refuse
// honestly without attaching to TIA Portal at all.
using SuperTia.Contracts;

namespace SuperTia.Openness;

internal static class HmiTagOps
{
    private static WorkerResponse Fail(string error) => new() { Success = false, Error = error };

    public static WorkerResponse List(WorkerRequest request) => Fail(SuperTia.Openness.Openness.HmiTagGate.V16Refusal);

    public static WorkerResponse Mutate(WorkerRequest request) => Fail(SuperTia.Openness.Openness.HmiTagGate.V16Refusal);

    public static WorkerResponse DeleteScreen(WorkerRequest request) => Fail(SuperTia.Openness.Openness.HmiTagGate.V16Refusal);
}
#endif
