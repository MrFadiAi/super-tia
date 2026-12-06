using System.Text.RegularExpressions;
using SuperTia.Merge.Model;

namespace SuperTia.Merge;

/// <summary>Finds the PLCs a user-typed name refers to.</summary>
public static class PlcNameResolver
{
    private static readonly Regex CellCodeQuery = new Regex(@"^0*(\d{1,4})\s*([A-Za-z])$", RegexOptions.Compiled);
    private static readonly Regex CellCodeInName = new Regex(@"(?<!\d)0*(\d{1,4})([A-Za-z])(?![A-Za-z])", RegexOptions.Compiled);

    /// <summary>
    /// Returns every PLC that the query matches. The query is the PLC software name (PLF-02A-PLC),
    /// the device name (PLF-01A-PLC_1) or a cell code (2A, 08b). More than one result means the
    /// name is ambiguous and the caller must ask for a family.
    /// </summary>
    public static IReadOnlyList<PlcInfo> Find(string query, IReadOnlyList<PlcInfo> plcs, string? family)
    {
        var candidates = plcs.Where(p => string.IsNullOrEmpty(family)
            || string.Equals(p.Family, family, StringComparison.OrdinalIgnoreCase)).ToList();
        var text = (query ?? "").Trim();
        if (text.Length == 0) return new List<PlcInfo>();

        var exact = candidates.Where(p => string.Equals(p.Plc, text, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count > 0) return exact;
        exact = candidates.Where(p => string.Equals(p.Device, text, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count > 0) return exact;

        var code = CellCodeQuery.Match(text);
        if (!code.Success) return new List<PlcInfo>();
        var wanted = int.Parse(code.Groups[1].Value) + code.Groups[2].Value.ToUpperInvariant();
        return candidates.Where(p => CellCodes(p.Plc).Contains(wanted)).ToList();
    }

    /// <summary>The first cell code in a PLC name as the name spells it, in capitals ("01A"); null when there is none.</summary>
    public static string? CellCodeIn(string? plcName)
    {
        var match = CellCodeInName.Match(plcName ?? "");
        return match.Success ? match.Value.ToUpperInvariant() : null;
    }

    /// <summary>
    /// Where a PLC belongs in a row of columns: by the number and then the letter of its first cell code (8A and 08A
    /// are one number), a PLC without a cell code after them by name.
    /// </summary>
    public static (int WithoutCode, int Number, string Letter, string Name) ColumnOrder(string? plcName)
    {
        var match = CellCodeInName.Match(plcName ?? "");
        return match.Success
            ? (0, int.Parse(match.Groups[1].Value), match.Groups[2].Value.ToUpperInvariant(), "")
            : (1, 0, "", plcName ?? "");
    }

    /// <summary>All cell codes in a PLC name, with leading zeros removed: PLF-02A-PLC has one code, 2A.</summary>
    public static IReadOnlyList<string> CellCodes(string plcName)
    {
        var codes = new List<string>();
        foreach (Match m in CellCodeInName.Matches(plcName ?? ""))
            codes.Add(int.Parse(m.Groups[1].Value) + m.Groups[2].Value.ToUpperInvariant());
        return codes;
    }

    /// <summary>A one-line explanation for error messages.</summary>
    public static string Describe(string query, IReadOnlyList<PlcInfo> plcs) =>
        "'" + query + "' matches " + string.Join(", ", plcs.Select(p => p.Plc + " (" + p.Family + ")"));
}
