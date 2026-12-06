using System;
using System.Linq;
using Siemens.Engineering;
using Siemens.Engineering.CrossReference;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.Tags;
using Siemens.Engineering.SW.Types;
using Siemens.Engineering.SW.Units;
using SuperTia.Contracts;

namespace SuperTia.Openness.Openness;

/// <summary>How much of a PLC the cross-reference walk covers: everything, or only the kinds
/// the caller needs (call_graph wants blocks, tag_xref wants tags and constants).</summary>
public enum XrefScope
{
    All,
    Blocks,
    Tags
}

public static class CrossReferenceReader
{
    public static CrossReferenceReport Read(
        Project project,
        string? plcName,
        string filterName,
        XrefScope scope = XrefScope.All,
        int? maxSources = null)
    {
        var filter = ToOpennessFilter(filterName);
        var report = new CrossReferenceReport
        {
            Filter = filterName
        };

        // Same tolerant resolution as every other PLC-targeting tool (PlcSoftwareFinder):
        // device name OR PLC-software name, case-insensitive.
        foreach (var (device, software) in PlcSoftwareFinder.Filter(project, plcName))
        {
            report.Plcs.Add(ReadPlc(device.Name, software, filter, scope, maxSources));
        }

        if (report.Plcs.Count == 0)
        {
            throw new InvalidOperationException(
                plcName is null
                    ? "No PLC software was found in the project."
                    : PlcNameMatcher.BuildNotFoundMessage(
                        plcName,
                        PlcSoftwareFinder.Enumerate(project)
                            .Select(p => (DeviceName: p.Device.Name, SoftwareName: p.Plc.Name))));
        }

        report.TotalSourceCount = report.Plcs.Sum(plc => plc.SourceCount);
        report.TotalReferenceCount = report.Plcs.Sum(plc => plc.ReferenceCount);
        report.TotalLocationCount = report.Plcs.Sum(plc => plc.LocationCount);

        // Top-of-payload notices: coverage/cap lines that used to sit at the payload bottom,
        // where client truncation cut them off.
        foreach (var plc in report.Plcs)
        {
            foreach (var message in plc.Messages)
            {
                report.Notices.Add(plc.PlcName + ": " + message);
            }
        }
        report.Truncated = report.Plcs.Any(plc => plc.Truncated);

        return report;
    }

    private static PlcCrossReferenceInfo ReadPlc(
        string deviceName,
        PlcSoftware plcSoftware,
        CrossReferenceFilter filter,
        XrefScope scope,
        int? maxSources)
    {
        var result = new PlcCrossReferenceInfo
        {
            PlcName = deviceName
        };

        var state = new WalkState(filter, result)
        {
            Scope = scope,
            MaxSources = maxSources,
            MaxLocations = (maxSources ?? 30) * 10
        };

        if (scope is not XrefScope.Tags)
        {
            TryRead(() => ReadBlocks(plcSoftware.BlockGroup, state), state);
        }

        if (scope is not XrefScope.Blocks)
        {
            TryRead(() => ReadTags(plcSoftware.TagTableGroup, state), state);
        }

        if (scope is XrefScope.All)
        {
            TryRead(() => ReadTypes(plcSoftware.TypeGroup, state), state);
        }

        TryRead(() =>
        {
            var provider = plcSoftware.GetService<PlcUnitProvider>();
            if (provider is null)
            {
                return; // Software units are optional — their absence is not a missing source-owner service.
            }

            Visit(() => provider.UnitGroup.Units, unit => ReadUnit(unit, state), state);
        }, state);

        if (state.Stopped)
        {
            result.Truncated = true;
            result.Messages.Add($"The answer stops at {state.StoppedBy ?? "the cap"}; the full PLC has more. Narrow with plcName or raise maxSources.");
        }

        var kinds = state.Scope switch
        {
            XrefScope.Blocks => "(blocks)",
            XrefScope.Tags => "(tags, constants)",
            _ => "(blocks, tags, types)"
        };

        if (state.Owners == 0)
        {
            result.Messages.Add($"No cross-reference source owners {kinds} were found under this PLC.");
        }
        else
        {
            result.Messages.Add($"Cross-references read from {state.Served} of {state.Owners} source owners {kinds}.");
        }

        if (state.NullServiceCount > 0 || state.Incomplete)
        {
            result.Messages.Add($"{state.NullServiceCount} of {state.Owners} source owners did not offer the cross-reference service; results are not a complete unused-object audit.");
        }

        state.Skip.Finish(result.Messages);

        result.SourceCount = CountSources(result.Sources);
        result.ReferenceCount = CountReferences(result.Sources);
        result.LocationCount = CountLocations(result.Sources);

        return result;
    }

    // One source owner: a block, a tag, a constant or a type — the objects that own their own
    // compiled reference data and provide the service for reading it.
    private static void QueryOwner(IEngineeringServiceProvider owner, WalkState state)
    {
        if (CapReached(state))
        {
            state.Stopped = true;
            return;
        }

        state.Owners++;
        TryRead(() =>
        {
            var service = owner.GetService<CrossReferenceService>();
            if (service is null)
            {
                state.NullServiceCount++;
                return;
            }
            var query = service.GetCrossReferences(state.Filter);
            state.Served++;
            foreach (SourceObject source in query.Sources)
            {
                state.Result.Sources.Add(ReadSource(source, state));
            }
        }, state);
    }
    // The maxSources cap applies only to the full dump (Scope All): once the answer holds
    // enough top-level sources, mark the walk stopped so the remaining kinds unwind fast.
    private static bool CapReached(WalkState state)
    {
        if (state.Scope != XrefScope.All || state.MaxSources is null)
        {
            return false;
        }

        if (state.Result.Sources.Count >= state.MaxSources.Value)
        {
            state.StoppedBy = "the source cap";
            return true;
        }

        if (state.Locations >= state.MaxLocations)
        {
            state.StoppedBy = "the locations budget (about 10 locations per source)";
            return true;
        }

        return false;
    }

    // Blocks and block groups: group compositions list blocks (owners) and child groups;
    // system groups hide under PlcBlockSystemGroup.SystemBlockGroups.
    private static void ReadBlocks(PlcBlockGroup group, WalkState state)
    {
        Visit(() => group.Blocks, block => QueryOwner(block, state), state);
        Visit(() => group.Groups, child => ReadBlocks(child, state), state);
        if (group is PlcBlockSystemGroup system)
        {
            Visit(() => system.SystemBlockGroups, child => ReadSystemBlocks(child, state), state);
        }
    }

    private static void ReadSystemBlocks(PlcSystemBlockGroup group, WalkState state)
    {
        Visit(() => group.Blocks, block => QueryOwner(block, state), state);
        Visit(() => group.Groups, child => ReadSystemBlocks(child, state), state);
    }

    // TIA can throw mid-walk or mid-query; a failed owner or projection degrades coverage
    // instead of failing the read.
    private static void TryRead(Action read, WalkState state)
    {
        try
        {
            read();
        }
        catch (Exception ex) when (ex is EngineeringException || ex.GetType() == typeof(InvalidOperationException))
        {
            state.Incomplete = true;
        }
    }

    // Tags: each table owns tags, system constants and user constants — all source owners.
    private static void ReadTags(PlcTagTableGroup group, WalkState state)
    {
        Visit(() => group.TagTables, table =>
        {
            Visit(() => table.Tags, tag => QueryOwner(tag, state), state);
            Visit(() => table.SystemConstants, constant => QueryOwner(constant, state), state);
            Visit(() => table.UserConstants, constant => QueryOwner(constant, state), state);
        }, state);
        Visit(() => group.Groups, child => ReadTags(child, state), state);
    }

    private static void ReadTypes(PlcTypeGroup group, WalkState state)
    {
        Visit(() => group.Types, type => QueryOwner(type, state), state);
        Visit(() => group.Groups, child => ReadTypes(child, state), state);
    }

    private static void ReadUnit(PlcUnit unit, WalkState state)
    {
        if (state.Scope is not XrefScope.Tags)
        {
            TryRead(() => ReadBlocks(unit.BlockGroup, state), state);
        }

        if (state.Scope is not XrefScope.Blocks)
        {
            TryRead(() => ReadTags(unit.TagTableGroup, state), state);
        }

        if (state.Scope is XrefScope.All)
        {
            TryRead(() => ReadTypes(unit.TypeGroup, state), state);
        }
    }

    // Visits a lazy composition safely: enumeration itself can throw through Openness COM.
    private static void Visit<T>(Func<IEnumerable<T>> items, Action<T> read, WalkState state)
    {
        TryRead(() =>
        {
            foreach (var item in items())
            {
                if (state.Stopped)
                {
                    break;
                }

                TryRead(() => read(item), state);
            }
        }, state);
    }

    // Per-PLC walk state: the filter, the result being filled, and the counters behind the
    // bounded end-of-read messages ("read from N of M owners", "K of M did not offer...").
    private sealed class WalkState
    {
        public WalkState(CrossReferenceFilter filter, PlcCrossReferenceInfo result)
        {
            Filter = filter;
            Result = result;
            Skip = new SkipTracker();
        }

        public CrossReferenceFilter Filter { get; }
        public PlcCrossReferenceInfo Result { get; }
        public SkipTracker Skip { get; }
        public int Owners;
        public int Served;
        public int NullServiceCount;
        public bool Incomplete;
        public XrefScope Scope { get; set; }
        public int? MaxSources { get; set; }
        public int Locations;
        public int MaxLocations;
        public bool Stopped;
        public string? StoppedBy;
    }

    // Caps the per-item skip notes so a big project cannot flood the answer: after the cap a
    // single "+N more suppressed" line closes the notes.
    private sealed class SkipTracker
    {
        private int _count;
        private int _suppressed;
        private const int Cap = 20;

        public void Add(List<string> messages, string text)
        {
            if (_count < Cap)
            {
                messages.Add(text);
                _count++;
            }
            else
            {
                _suppressed++;
            }
        }

        public void Finish(List<string> messages)
        {
            if (_suppressed > 0)
            {
                messages.Add($"+{_suppressed} more suppressed after the 20-skip cap.");
            }
        }
    }

    private static CrossReferenceSourceInfo ReadSource(SourceObject source, WalkState state)
    {
        var sourceInfo = new CrossReferenceSourceInfo
        {
            Name = SafeString(source.Name),
            TypeName = SafeString(source.TypeName),
            Path = SafeString(source.Path),
            Device = SafeString(source.Device),
            Address = SafeString(source.Address)
        };

        foreach (ReferenceObject reference in source.References)
        {
            if (CapReached(state))
            {
                state.Stopped = true;
                break;
            }

            try
            {
                sourceInfo.References.Add(ReadReference(reference, state));
            }
            catch (EngineeringException referenceEx)
            {
                state.Skip.Add(state.Result.Messages, $"Skipped a cross-reference target for source '{sourceInfo.Name}': {referenceEx.Message}");
            }
        }

        foreach (SourceObject child in source.Children)
        {
            if (CapReached(state))
            {
                state.Stopped = true;
                break;
            }

            try
            {
                sourceInfo.Children.Add(ReadSource(child, state));
            }
            catch (EngineeringException childEx)
            {
                state.Skip.Add(state.Result.Messages, $"Skipped a child cross-reference source for source '{sourceInfo.Name}': {childEx.Message}");
            }
        }

        return sourceInfo;
    }

    private static CrossReferenceTargetInfo ReadReference(ReferenceObject reference, WalkState state)
    {
        var referenceInfo = new CrossReferenceTargetInfo
        {
            Name = SafeString(reference.Name),
            TypeName = SafeString(reference.TypeName),
            Path = SafeString(reference.Path),
            Device = SafeString(reference.Device),
            Address = SafeString(reference.Address)
        };

        foreach (Location location in reference.Locations)
        {
            if (CapReached(state))
            {
                state.Stopped = true;
                break;
            }

            referenceInfo.Locations.Add(ReadLocation(location, state));
        }

        return referenceInfo;
    }

    private static CrossReferenceLocationInfo ReadLocation(Location location, WalkState state)
    {
        state.Locations++;
        return new CrossReferenceLocationInfo
        {
            Name = SafeString(location.Name),
            TypeName = SafeString(location.TypeName),
            Address = SafeString(location.Address),
            Access = location.Access.ToString(),
            ReferenceType = location.ReferenceType.ToString(),
            ReferenceLocation = SafeString(location.ReferenceLocation),
            ReferencedAs = SafeString(location.ReferencedAs),
            ReferencedAsName = SafeString(location.ReferencedAsName)
        };
    }

    private static CrossReferenceFilter ToOpennessFilter(string filterName)
    {
        return filterName switch
        {
            CrossReferenceFilterNames.AllObjects => CrossReferenceFilter.AllObjects,
            CrossReferenceFilterNames.ObjectsWithReferences => CrossReferenceFilter.ObjectsWithReferences,
            CrossReferenceFilterNames.ObjectsWithoutReferences => CrossReferenceFilter.ObjectsWithoutReferences,
            CrossReferenceFilterNames.UnusedObjects => CrossReferenceFilter.UnusedObjects,
            _ => throw new InvalidOperationException($"Unsupported normalized cross-reference filter '{filterName}'.")
        };
    }

    private static int CountSources(IEnumerable<CrossReferenceSourceInfo> sources)
    {
        return sources.Sum(source => 1 + CountSources(source.Children));
    }

    private static int CountReferences(IEnumerable<CrossReferenceSourceInfo> sources)
    {
        return sources.Sum(source => source.References.Count + CountReferences(source.Children));
    }

    private static int CountLocations(IEnumerable<CrossReferenceSourceInfo> sources)
    {
        return sources.Sum(source =>
            source.References.Sum(reference => reference.Locations.Count) + CountLocations(source.Children));
    }

    private static string SafeString(object? value)
    {
        return value?.ToString() ?? string.Empty;
    }
}
