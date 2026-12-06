using SuperTia.Merge.Model;

namespace SuperTia.Merge;

/// <summary>
/// The targets of a roll-out or of a pairwise diff: "all", or a list of PLC names, always within the family
/// of the source and never the source itself.
/// </summary>
public static class PlcTargets
{
    public static IReadOnlyList<PlcInfo> Resolve(string targets, Snapshot snapshot, string family, PlcInfo source)
    {
        var familyPlcs = snapshot.PlcsOfFamily(source.Family);
        if (string.Equals((targets ?? "").Trim(), "all", StringComparison.OrdinalIgnoreCase))
            return familyPlcs.Where(p => !string.Equals(p.Plc, source.Plc, StringComparison.OrdinalIgnoreCase)).ToList();

        var result = new List<PlcInfo>();
        foreach (var name in (targets ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var wanted = name.Trim();
            var inFamily = PlcNameResolver.Find(wanted, familyPlcs, family);
            if (inFamily.Count == 1)
            {
                if (!string.Equals(inFamily[0].Plc, source.Plc, StringComparison.OrdinalIgnoreCase) && !result.Contains(inFamily[0]))
                    result.Add(inFamily[0]);
                continue;
            }
            // Not found in the source's family: say whether it exists at all, instead of "no PLC matches".
            var anywhere = PlcNameResolver.Find(wanted, snapshot.Plcs, null);
            if (anywhere.Count > 0)
                throw new UsageException("The target '" + wanted + "' is " + string.Join(" / ", anywhere.Select(p => p.Plc + " (family " + p.Family + ")"))
                    + ", which does not belong to the family '" + family + "' of the source. Targets are taken within the source's family.");
            if (wanted.Length > 0)
                throw new UsageException("No PLC of the family '" + family + "' matches the target '" + wanted + "'.");
        }
        if (result.Count == 0)
            throw new UsageException("--targets names no PLC ('" + targets + "'). Use all, or PLC names separated by commas.");
        return result;
    }

    /// <summary>A one-line explanation for error messages about a PLC name that matches nothing or several PLCs.</summary>
    public static string NameMessage(string role, string query, IReadOnlyList<PlcInfo> found) =>
        found.Count == 0
            ? "No PLC matches the " + role + " '" + query + "'."
            : "The " + role + " '" + query + "' is ambiguous: " + string.Join(", ", found.Select(p => p.Plc + " (" + p.Family + ")"))
              + ". Use the full PLC name or add --family.";
}
