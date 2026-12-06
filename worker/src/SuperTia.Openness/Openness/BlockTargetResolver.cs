using System;
using System.Collections.Generic;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.Units;
using SuperTia.Contracts;

namespace SuperTia.Openness.Openness;

internal static class BlockTargetResolver
{
    public static ResolvedBlockTarget ResolveForExport(Project project, BlockAddress address)
    {
        PlcSoftware plcSoftware = FindPlcSoftware(project, address.PlcName);

        if (address.IsDeterministic)
        {
            try
            {
                var group = ResolveDeterministicBlockGroup(plcSoftware, address);
                var block = group.Blocks.Find(address.BlockName)
                    ?? throw new InvalidOperationException($"Block '{address.BlockName}' was not found at '{address.ToDisplayPath()}'.");

                return new ResolvedBlockTarget(group, block, address.BlockName);
            }
            catch (InvalidOperationException ex) when (address.FolderPath.Count > 0 && ex.Message.Contains("not found", StringComparison.OrdinalIgnoreCase))
            {
                // A block NAME with a slash ("I/O_FLT1", standard OB82) or a folder whose name
                // carries '/' makes the deterministic path ambiguous — the parse splits raw names
                // at '/'. Retry with trailing parsed folder segments absorbed into the name until
                // a match is found (the whole-tail join stays the final candidate).
                var recovered = FindWithSlashTolerantNames(plcSoftware, address);
                if (recovered is not null) return recovered;
                throw;
            }
        }

        var matches = FindLegacyMatches(plcSoftware, address.BlockName);
        if (matches.Count == 0)
        {
            throw new InvalidOperationException($"Block '{address.BlockName}' not found.");
        }

        if (matches.Count > 1)
        {
            throw new InvalidOperationException(
                $"Block '{address.BlockName}' is ambiguous. Use the deterministic Path from browse_project_tree, for example 'PLC/Blocks/.../Block' or 'PLC/Units/Unit/Blocks/.../Block'.");
        }

        return matches[0];
    }

    public static ResolvedBlockTarget ResolveForImport(Project project, BlockAddress address)
    {
        PlcSoftware plcSoftware = FindPlcSoftware(project, address.PlcName);

        if (address.IsDeterministic)
        {
            try
            {
                var group = ResolveDeterministicBlockGroup(plcSoftware, address);
                var existing = group.Blocks.Find(address.BlockName);
                return new ResolvedBlockTarget(group, existing, address.BlockName);
            }
            catch (InvalidOperationException ex) when (address.FolderPath.Count > 0 && ex.Message.Contains("not found", StringComparison.OrdinalIgnoreCase))
            {
                var recovered = FindWithSlashTolerantNames(plcSoftware, address);
                if (recovered is not null) return recovered;
                throw;
            }
        }

        var matches = FindLegacyMatches(plcSoftware, address.BlockName);
        if (matches.Count > 1)
        {
            throw new InvalidOperationException(
                $"Block '{address.BlockName}' is ambiguous. Use the deterministic Path from browse_project_tree, for example 'PLC/Blocks/.../Block' or 'PLC/Units/Unit/Blocks/.../Block'.");
        }

        return matches.Count == 1
            ? matches[0]
            : new ResolvedBlockTarget(plcSoftware.BlockGroup, block: null, address.BlockName);
    }

    /// <summary>
    /// Resolve the PARENT group of a deterministic block address (the group its last segment
    /// lives in) for block-group management (create/delete_block_group). The target segment
    /// itself does not need to exist.
    /// </summary>
    internal static PlcBlockGroup ResolveParentGroup(Project project, BlockAddress address)
    {
        PlcSoftware plcSoftware = FindPlcSoftware(project, address.PlcName);
        PlcBlockGroup rootGroup = address.UsesSoftwareUnit
            ? FindSoftwareUnit(plcSoftware, address.UnitName!).BlockGroup
            : plcSoftware.BlockGroup;

        return FindBlockGroup(rootGroup, address.FolderPath);
    }

    private static PlcBlockGroup ResolveDeterministicBlockGroup(PlcSoftware plcSoftware, BlockAddress address)
    {
        PlcBlockGroup rootGroup = address.UsesSoftwareUnit
            ? FindSoftwareUnit(plcSoftware, address.UnitName!).BlockGroup
            : plcSoftware.BlockGroup;

        return FindBlockGroup(rootGroup, address.FolderPath);
    }

    private static PlcSoftware FindPlcSoftware(Project project, string? plcName)
        => PlcSoftwareFinder.ResolveUnique(project, plcName).Plc;

    private static PlcUnit FindSoftwareUnit(PlcSoftware plcSoftware, string unitName)
    {
        PlcUnitProvider? unitProvider = plcSoftware.GetService<PlcUnitProvider>();
        if (unitProvider is null)
        {
            throw new InvalidOperationException($"PLC software '{plcSoftware.Name}' does not expose software units.");
        }

        foreach (PlcUnit unit in unitProvider.UnitGroup.Units)
        {
            if (string.Equals(unit.Name, unitName, StringComparison.OrdinalIgnoreCase))
            {
                return unit;
            }
        }

        throw new InvalidOperationException($"Software Unit '{unitName}' not found in PLC software '{plcSoftware.Name}'.");
    }

    private static PlcBlockGroup FindBlockGroup(PlcBlockGroup rootGroup, IReadOnlyList<string> folderPath)
    {
        var found = FindGroupFrom(rootGroup, folderPath, index: 0);
        return found ?? throw new InvalidOperationException(
            $"Block folder '{string.Join("/", folderPath)}' not found.");
    }

    /// <summary>
    /// Walks the folder chain slash-tolerantly: at every level the longest joined run of the
    /// remaining segments is tried first, so a folder literally named "A/B" is found from the
    /// printed path "PLC/Blocks/A/B/X" before nested folders "A" &gt; "B" are considered. A
    /// group match consumes that many segments; the first full walk wins (deterministic).
    /// </summary>
    private static PlcBlockGroup? FindGroupFrom(PlcBlockGroup current, IReadOnlyList<string> folderPath, int index)
    {
        if (index >= folderPath.Count)
        {
            return current;
        }

        for (var take = folderPath.Count - index; take >= 1; take--)
        {
            var candidate = string.Join("/", folderPath.Skip(index).Take(take));
            foreach (PlcBlockGroup childGroup in current.Groups)
            {
                if (!string.Equals(childGroup.Name, candidate, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var deeper = FindGroupFrom(childGroup, folderPath, index + take);
                if (deeper is not null)
                {
                    return deeper;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Slash-tolerant retry for a failed deterministic resolution: real content carries '/' in
    /// block names ("I/O_FLT1", standard OB82), which the deterministic parse splits at '/',
    /// reading the name's head as a folder. Moves trailing parsed folder segments into the
    /// block name until a unique match is found; the whole-tail join (the old fallback shape)
    /// is the final candidate. Prefers the shallowest successful split, deterministic by
    /// candidate order.
    /// </summary>
    private static ResolvedBlockTarget? FindWithSlashTolerantNames(PlcSoftware plcSoftware, BlockAddress address)
    {
        var folders = address.FolderPath;
        var parsedName = address.BlockName;
        for (var absorb = 1; absorb <= folders.Count; absorb++)
        {
            var candidateName = string.Join("/", folders.Skip(folders.Count - absorb).Append(parsedName));
            var candidateFolders = folders.Take(folders.Count - absorb).ToList();
            foreach (var group in GroupCandidates(plcSoftware, address, candidateFolders))
            {
                var block = group.Blocks.Find(candidateName);
                if (block is not null)
                {
                    return new ResolvedBlockTarget(group, block, block.Name);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// The group chains a slash-tolerant search walks: the deterministic root (the software unit
    /// when the address names one, else the PLC's own block group) and — for root-level
    /// addresses — every software unit's block group, mirroring the legacy whole-project search.
    /// Chains whose folder path does not exist are skipped.
    /// </summary>
    private static IEnumerable<PlcBlockGroup> GroupCandidates(PlcSoftware plcSoftware, BlockAddress address, List<string> candidateFolders)
    {
        if (address.UsesSoftwareUnit)
        {
            var unit = TryFindBlockGroup(FindSoftwareUnit(plcSoftware, address.UnitName!).BlockGroup, candidateFolders);
            if (unit is not null)
            {
                yield return unit;
            }

            yield break;
        }

        var root = TryFindBlockGroup(plcSoftware.BlockGroup, candidateFolders);
        if (root is not null)
        {
            yield return root;
        }

        PlcUnitProvider? unitProvider = plcSoftware.GetService<PlcUnitProvider>();
        if (unitProvider is not null)
        {
            foreach (PlcUnit unit in unitProvider.UnitGroup.Units)
            {
                var unitGroup = TryFindBlockGroup(unit.BlockGroup, candidateFolders);
                if (unitGroup is not null)
                {
                    yield return unitGroup;
                }
            }
        }
    }

    /// <summary>FindBlockGroup without the throw: null when the folder chain does not exist.</summary>
    private static PlcBlockGroup? TryFindBlockGroup(PlcBlockGroup rootGroup, IReadOnlyList<string> folderPath)
        => folderPath.Count == 0 ? rootGroup : FindGroupFrom(rootGroup, folderPath, index: 0);

    private static List<ResolvedBlockTarget> FindLegacyMatches(PlcSoftware plcSoftware, string blockName)
    {
        var matches = new List<ResolvedBlockTarget>();
        CollectMatches(plcSoftware.BlockGroup, blockName, matches);

        PlcUnitProvider? unitProvider = plcSoftware.GetService<PlcUnitProvider>();
        if (unitProvider is not null)
        {
            foreach (PlcUnit unit in unitProvider.UnitGroup.Units)
            {
                CollectMatches(unit.BlockGroup, blockName, matches);
            }
        }

        return matches;
    }

    private static void CollectMatches(PlcBlockGroup group, string blockName, List<ResolvedBlockTarget> matches)
    {
        var block = group.Blocks.Find(blockName);
        if (block is not null)
        {
            matches.Add(new ResolvedBlockTarget(group, block, blockName));
        }

        foreach (PlcBlockGroup childGroup in group.Groups)
        {
            CollectMatches(childGroup, blockName, matches);
        }
    }
}

internal sealed class ResolvedBlockTarget
{
    public ResolvedBlockTarget(PlcBlockGroup group, PlcBlock? block, string documentName)
    {
        Group = group;
        Block = block;
        DocumentName = documentName;
    }

    public PlcBlockGroup Group { get; }

    public PlcBlock? Block { get; }

    public string DocumentName { get; }
}
